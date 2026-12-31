using System.Globalization;
using ChessTrainer.Core.Config;

namespace ChessTrainer.Core.Chess;

public sealed record GameArchive(IReadOnlyList<GameRecord> Games, int Unreadable)
{
    internal static string Folder => Path.Combine(ConfigStore.DataDir, "games");

    public static GameArchive Load(IEnumerable<GameRecord> session, CancellationToken token = default) =>
        Load(Folder, session, token);

    internal static GameArchive Load(string folder, IEnumerable<GameRecord> session, CancellationToken token = default)
    {
        if (!Directory.Exists(folder))
            return new([], 0);

        var known = session.Select(game => game.FilePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var games = new List<GameRecord>();
        int unreadable = 0;
        var files = new DirectoryInfo(folder).EnumerateFiles("*.pgn")
            .OrderByDescending(file => file.LastWriteTimeUtc).ThenByDescending(file => file.Name, StringComparer.Ordinal)
            .Take(200).Reverse();
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            if (known.Contains(file.FullName))
                continue;
            try
            {
                games.Add(Pgn.Load(file.FullName, token) with { FilePath = file.FullName });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                unreadable++;
            }
        }
        return new(games, unreadable);
    }
}

// One writer drains immutable snapshots. Only the latest waiting state of each game matters.
internal sealed class GameWriter(string folder, Action<string> report)
{
    private readonly Dictionary<string, GameRecord> _pending = [];
    private readonly Queue<string> _order = [];
    private Task? _worker;
    private bool _reported;

    internal Func<Action, Task> RunWorker { get; init; } = Task.Run;

    internal GameRecord Update(GameRecord game, DateTime started)
    {
        if (game.FilePath is null)
        {
            if (game.Moves.Count < (game.StartFen == GameRecord.StandardStart ? 2 : 10))
                return game;
            string stamp = started.ToString("yyyy-MM-dd_HH-mm-ss-fff", CultureInfo.InvariantCulture);
            game = game with
            {
                FilePath = Path.Combine(folder, $"{stamp}_{Guid.NewGuid():N}.pgn"),
                Tags = game.Tags.SetItem("Date", started.ToString("yyyy.MM.dd", CultureInfo.InvariantCulture))
            };
        }
        lock (_pending)
        {
            if (!_pending.ContainsKey(game.FilePath))
                _order.Enqueue(game.FilePath);
            _pending[game.FilePath] = game;
            _worker ??= RunWorker(Drain);
        }
        return game.Moves.Count == 0 ? game with { FilePath = null } : game;
    }

    internal Task FlushAsync()
    {
        lock (_pending)
            return _worker ?? Task.CompletedTask;
    }

    private void Drain()
    {
        while (true)
        {
            GameRecord game;
            string path;
            lock (_pending)
            {
                if (_pending.Count == 0)
                {
                    _worker = null;
                    return;
                }
                path = _order.Dequeue();
                game = _pending[path];
                _pending.Remove(path);
            }
            try
            {
                if (game.Moves.Count == 0)
                {
                    if (File.Exists(path))
                        File.Delete(path);
                }
                else
                {
                    Directory.CreateDirectory(folder);
                    Pgn.Save(game, path, overwrite: true);
                }
            }
            catch (Exception ex)
            {
                if (!_reported)
                {
                    _reported = true;
                    report(ex.Message);
                }
            }
        }
    }
}
