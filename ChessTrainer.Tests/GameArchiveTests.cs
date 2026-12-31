using ChessTrainer.Core.Analysis;
using ChessTrainer.Core.Chess;

namespace ChessTrainer.Tests;

public sealed class GameArchiveTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory().FullName;
    private readonly DateTime _start = new(2026, 12, 31, 22, 33, 44);
    private readonly List<string> _errors = [];

    [Fact]
    public async Task Save_rules_order_unique_names_and_takebacks()
    {
        var writer = new GameWriter(_folder, _errors.Add);
        var game = Pgn.Parse("1. e4 e5 2. Nf3 Nc6 3. Bb5 a6 4. Ba4 Nf6 5. O-O Be7");
        GameRecord At(GameRecord record, int count) =>
            writer.Update(record with { Moves = game.Moves.GetRange(0, count) }, _start);
        Assert.Null(At(game, 1).FilePath);
        var segment = Pgn.Parse($"[FEN \"{game.FenAt(1)}\"]\n1... e5 2. Nf3 Nc6 3. Bb5 a6 4. Ba4 Nf6 5. O-O Be7 6. Re1");
        Assert.Null(writer.Update(segment with { Moves = segment.Moves.RemoveAt(9) }, _start).FilePath);
        await writer.FlushAsync();
        Assert.Empty(Directory.GetFiles(_folder));
        Assert.NotNull(writer.Update(segment, _start).FilePath);
        var saved = At(game, 2);
        var second = At(game, 2);
        Assert.NotEqual(saved.FilePath, second.FilePath);
        for (int i = 0; i < 100; i++)
            At(saved, 2 + i % 8);
        At(saved, 1);
        await writer.FlushAsync();
        Assert.Empty(_errors);
        Assert.Equal(3, Directory.GetFiles(_folder).Length);
        Assert.StartsWith("2026-12-31_22-33-44", Path.GetFileName(saved.FilePath));
        var latest = Pgn.Load(saved.FilePath!);
        Assert.Equal("2026.12.31", latest.Tags["Date"]);
        Assert.Single(latest.Moves);
        At(saved, 0);
        await writer.FlushAsync();
        Assert.False(File.Exists(saved.FilePath));
        Assert.True(File.Exists(second.FilePath));
    }

    [Fact]
    public async Task Full_takeback_before_first_write_needs_no_folder_and_preserves_error_reporting()
    {
        string folder = Path.Combine(_folder, "games");
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writer = new GameWriter(folder, _errors.Add)
        {
            RunWorker = drain => ready.Task.ContinueWith(_ => drain(), TaskScheduler.Default)
        };
        var game = writer.Update(Pgn.Parse("1. e4 e5"), _start);
        Assert.NotNull(game.FilePath);
        writer.Update(game with { Moves = [] }, _start);
        ready.SetResult();
        await writer.FlushAsync();
        Assert.False(Directory.Exists(folder));
        Assert.Empty(_errors);

        File.WriteAllText(folder, "");
        writer.Update(game, _start);
        await writer.FlushAsync();
        Assert.Single(_errors);
    }

    [Fact]
    public async Task Failure_is_reported_once_and_later_snapshots_retry()
    {
        string path = Path.Combine(_folder, "blocked");
        File.WriteAllText(path, "");
        var writer = new GameWriter(path, _errors.Add);
        var game = writer.Update(Pgn.Parse("1. e4 e5"), _start);
        await writer.FlushAsync();
        writer.Update(game, _start);
        await writer.FlushAsync();
        Assert.Single(_errors);
        File.Delete(path);
        writer.Update(game, _start);
        await writer.FlushAsync();
        Assert.True(File.Exists(game.FilePath));
    }

    [Fact]
    public void Lists_latest_200_oldest_first_without_session_duplicates_and_counts_bad_files()
    {
        for (int i = 0; i <= 200; i++)
        {
            string path = Path.Combine(_folder, $"{i}.pgn");
            File.WriteAllText(path, i == 42 ? "bad" : "1. e4 e5 *");
            File.SetLastWriteTimeUtc(path, _start.AddMinutes(i));
        }
        var session = new GameRecord(GameRecord.StandardStart) { FilePath = Path.Combine(_folder, "199.pgn") };
        var result = GameArchive.Load(_folder, [session]);
        Assert.Equal(1, result.Unreadable);
        Assert.Equal(198, result.Games.Count);
        Assert.Equal("1.pgn", Path.GetFileName(result.Games[0].FilePath));
        Assert.Equal("200.pgn", Path.GetFileName(result.Games[^1].FilePath));
        Assert.DoesNotContain(result.Games, g => g.FilePath == session.FilePath);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}

public partial class AnalysisControllerTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Live_loop_finishes_queued_writes_before_stop_or_shutdown(bool shutdown)
    {
        int frames = 0;
        var recorded = new TaskCompletionSource<GameRecord>(TaskCreationOptions.RunContinuationsAsynchronously);
        var controller = new AnalysisController(TestConfig(), new FakeOverlay(), engineFactory: () => new ReviewEngine(),
            visionFactory: () => new FakeVision(() => ConfidentResult(frames++ == 0 ? Start : MidGame)),
            captureRegion: _ => TestFrame()) { PollInterval = TimeSpan.FromMilliseconds(25) };
        controller.GameChanged += game =>
        {
            if (game.Moves.Count == 2)
                recorded.TrySetResult(game);
        };
        controller.Start();
        try
        {
            var game = await recorded.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (shutdown)
                controller.Shutdown();
            else
                await controller.StopAsync();
            Assert.Equal(Pgn.Write(game), File.ReadAllText(game.FilePath!));
        }
        finally { await controller.StopAsync(); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stop_flushes_last_recording_only_when_enabled(bool enabled)
    {
        var controller = new AnalysisController(TestConfig() with { AutoSaveGames = enabled },
            new FakeOverlay(), captureRegion: _ => TestFrame());
        var state = new GameState('w', confirmFrames: 1);
        var engine = new ReviewEngine();
        foreach (var placement in new[] { Start, E4, MidGame, E4 })
            await Observe(controller, state, engine, placement);
        await controller.StopAsync();
        var record = Assert.Single(controller.RecordedGames);
        Assert.Single(record.Moves);
        if (enabled)
        {
            Assert.Single(Pgn.Load(record.FilePath!).Moves);
            await Observe(controller, state, engine, Start);
            controller.Shutdown();
            Assert.Empty(controller.RecordedGames.Single().Moves);
            Assert.False(File.Exists(record.FilePath));
        }
        else
            Assert.Null(record.FilePath);
    }
}
