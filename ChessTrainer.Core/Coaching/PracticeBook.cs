using System.Text.Json;
using ChessTrainer.Core.Chess;

namespace ChessTrainer.Core.Coaching;

public sealed record PracticeCard(PracticePuzzle Puzzle, int Attempts = 0, int Correct = 0,
    int Streak = 0, DateTimeOffset Due = default)
{
    private static readonly int[] Days = [1, 3, 7, 14, 30];

    internal PracticeCard Mark(bool solved, DateTimeOffset now)
    {
        // Extra practice cannot fast-forward a spaced review. A miss always
        // brings the position back for another attempt.
        int streak = solved ? Streak + (Due <= now ? 1 : 0) : 0;
        var due = !solved ? now.AddMinutes(10) : Due > now ? Due
            : now.AddDays(Days[Math.Min(streak, Days.Length) - 1]);
        return this with { Attempts = Attempts + 1, Correct = Correct + (solved ? 1 : 0), Streak = streak, Due = due };
    }
}

public sealed record TopicScore(string Topic, long Correct, long Attempts)
{
    // One notional success and failure prevent a single attempt dominating.
    internal double Weakness => (Attempts - Correct + 1.0) / (Attempts + 2.0);
}

/// <summary>Session progress is in memory. Only explicitly saved puzzles and their results go to disk.</summary>
public sealed class PracticeBook
{
    private const int MaxCards = 2000;
    private const int MaxBytes = 8 * 1024 * 1024;
    private readonly Dictionary<string, PracticeCard> _cards = new();
    private readonly HashSet<string> _saved = [];
    private readonly string? _path;
    private sealed record Library(int Version, PracticeCard[] Cards);

    public PracticeBook(string? path = null)
    {
        if (path is null)
            return;
        _path = Path.GetFullPath(path);
        if (!File.Exists(_path))
            return;

        using var data = File.OpenRead(_path);
        if (data.Length > MaxBytes)
            throw new InvalidDataException("Practice file is too large.");
        var library = JsonSerializer.Deserialize<Library>(data);
        if (library is not { Version: 1, Cards.Length: <= MaxCards })
            throw new InvalidDataException("Unknown or invalid practice file.");

        foreach (var card in library.Cards)
        {
            if (!Valid(card) || !_saved.Add(card.Puzzle.Key))
                throw new InvalidDataException("Invalid or duplicate saved puzzle.");
            _cards.Add(card.Puzzle.Key, card);
        }
    }

    private static bool Valid(PracticeCard? card)
    {
        if (card?.Puzzle is not { } p || card.Attempts is < 0 or > 10_000_000 ||
            card.Correct < 0 || card.Correct > card.Attempts || card.Streak < 0 || card.Streak > card.Correct ||
            p.Fen is not { Length: > 0 and <= 128 } || p.Solution is not { Length: 4 or 5 } ||
            p.San is null || p.Line is null || p.Topic is null || p.Explanation is null ||
            p.Loss is < 0 or > 100 || !GameLogic.ValidSetup(p.Fen))
            return false;
        var board = global::Chess.ChessBoard.LoadFromFen(p.Fen);
        return board.Moves(allowAmbiguousCastle: false, generateSan: true)
            .Any(m => GameLogic.Uci(m) == p.Solution && GameLogic.StandardSan(m.San) == p.San);
    }

    public bool CanSave => _path is not null;
    public IReadOnlyList<PracticePuzzle> Saved => _saved.Select(key => _cards[key].Puzzle).ToArray();
    public bool IsSaved(PracticePuzzle puzzle) => _saved.Contains(puzzle.Key);

    public IReadOnlyList<TopicScore> Topics() => _cards.Values
        .Where(c => c.Attempts > 0)
        .GroupBy(c => c.Puzzle.Topic)
        .Select(g => new TopicScore(g.Key, g.Sum(c => (long)c.Correct), g.Sum(c => (long)c.Attempts)))
        .OrderByDescending(s => s.Weakness).ThenBy(s => s.Topic, StringComparer.Ordinal).ToArray();

    public IReadOnlyList<PracticeCard> Queue(IEnumerable<PracticePuzzle> puzzles, DateTimeOffset now)
    {
        var scores = Topics().ToDictionary(t => t.Topic, t => t.Weakness);
        return puzzles.DistinctBy(p => p.Key)
            .Select(p => _cards.TryGetValue(p.Key, out var card) ? card with { Puzzle = p } : new PracticeCard(p))
            .OrderBy(c => c.Due > now)
            .ThenBy(c => c.Due > now ? c.Due : DateTimeOffset.MinValue)
            .ThenByDescending(c => scores.GetValueOrDefault(c.Puzzle.Topic, 0.5))
            .ThenByDescending(c => c.Puzzle.Loss)
            .ToArray();
    }

    public PracticeCard Record(PracticePuzzle puzzle, bool solved, DateTimeOffset now)
    {
        var current = _cards.GetValueOrDefault(puzzle.Key) ?? new PracticeCard(puzzle);
        var result = current.Mark(solved, now);
        _cards[puzzle.Key] = result;
        if (IsSaved(puzzle))
            Write(_saved);
        return result;
    }

    public void SavePuzzles(IEnumerable<PracticePuzzle> puzzles)
    {
        var keys = new HashSet<string>(_saved);
        foreach (var puzzle in puzzles)
        {
            keys.Add(puzzle.Key);
            _cards.TryAdd(puzzle.Key, new PracticeCard(puzzle));
        }
        if (keys.Count > MaxCards)
            throw new InvalidOperationException($"The practice library holds up to {MaxCards} puzzles.");
        Write(keys);
        _saved.UnionWith(keys);
    }

    private void Write(HashSet<string> keys)
    {
        if (_path is null)
            throw new InvalidOperationException("Practice storage is unavailable.");
        string directory = Path.GetDirectoryName(_path)!;
        Directory.CreateDirectory(directory);
        string temp = Path.Combine(directory, $".practice-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, new Library(1, keys.Select(k => _cards[k]).ToArray()));
                if (stream.Length > MaxBytes)
                    throw new InvalidOperationException("Practice file is too large.");
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, _path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }
}
