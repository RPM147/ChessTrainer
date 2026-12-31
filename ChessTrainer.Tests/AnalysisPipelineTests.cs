using ChessTrainer.Core.Analysis;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Config;
using ChessTrainer.Core.Engine;
using ChessTrainer.Core.Vision;
using OpenCvSharp;

namespace ChessTrainer.Tests;

public partial class AnalysisControllerTests
{
    private sealed class CountingVision : IVisionAnalyzer
    {
        public int? LastClassifiedSquares { get; private set; }

        public VisionResult ImageToResult(Mat image, char side)
        {
            LastClassifiedSquares = LastClassifiedSquares is null ? 64 : 0;
            return ConfidentResult(Start);
        }

        public void Dispose() { }
    }

    [Fact]
    public async Task Hint_latency_survives_quiet_ticks_and_updates_on_cache_hit()
    {
        var clock = new ManualTimeProvider();
        var overlay = new FakeOverlay { OnShow = () => clock.Advance(10) };
        var controller = new AnalysisController(TestConfig(), overlay,
            captureRegion: _ => TestFrame(), timeProvider: clock);
        var reports = new List<TickTelemetry>();
        controller.DebugUpdated += info => reports.Add(info.Telemetry!);
        var engine = new FakeEngine(_ => { clock.Advance(300); return ["e2e4"]; });
        var state = new GameState('w');
        using var vision = new CountingVision();
        await controller.TickAsync(vision, engine, state, default);
        await controller.TickAsync(vision, engine, state, default);
        await controller.TickAsync(vision, engine, new GameState('w'), default);
        Assert.Equal(64, reports[0].ClassifiedSquares);
        Assert.Equal(310, reports[0].AnalysisMs);
        Assert.False(reports[0].EngineCacheHit);
        Assert.Equal(0, reports[1].ClassifiedSquares);
        Assert.Equal(310, reports[1].AnalysisMs);
        Assert.True(reports[2].EngineCacheHit);
        Assert.Equal(0, reports[2].EngineMs);
        Assert.Equal(10, reports[2].AnalysisMs);
        Assert.True(reports[2].AppUsage?.WorkingSetMiB > 0);
        Assert.Null(reports[2].EngineUsage);
    }

    [StockfishFact]
    public async Task Live_stockfish_interrupts_old_search_and_reports_new_process_and_hint_latency()
    {
        using var thinking = new ManualResetEventSlim();
        int instances = 0;
        var overlay = new FakeOverlay();
        var ready = new TaskCompletionSource<TickTelemetry>(TaskCreationOptions.RunContinuationsAsynchronously);
        var controller = new AnalysisController(TestConfig() with { PlayerColor = PlayerColor.Black }, overlay,
            engineFactory: () =>
            {
                Interlocked.Increment(ref instances);
                return new StockfishEngine(null, new EngineOptions(Threads: 1, HashMb: 16),
                    TimeSpan.FromSeconds(10), command =>
                    {
                        if (command.StartsWith("go ", StringComparison.Ordinal))
                            thinking.Set();
                    });
            },
            visionFactory: () => new FakeVision(() => ConfidentResult(thinking.IsSet ? E4 : Start)),
            captureRegion: _ => TestFrame()) { EngineMoveTimeMs = 1500, PollInterval = TimeSpan.FromMilliseconds(50) };
        controller.DebugUpdated += report =>
        {
            if (report.Telemetry is { OverlayAction: "Ready" } telemetry)
                ready.TrySetResult(telemetry);
        };
        controller.Start();
        try
        {
            var result = await ready.Task.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.Equal(2, Volatile.Read(ref instances));
            Assert.Equal(1, overlay.DrawCount);
            Assert.StartsWith(E4 + " b ", overlay.LastAnalysis!.Fen);
            Assert.True(result.AnalysisMs >= result.EngineMs);
            Assert.True(result.EngineMs > 0);
            Assert.True(result.EngineUsage?.WorkingSetMiB > 0);
            Assert.InRange(result.EngineUsage!.CpuPercent!.Value, 0, 100);
            Assert.InRange(result.AppUsage!.CpuPercent!.Value, 0, 100);
        }
        finally
        {
            await controller.StopAsync();
        }
    }

    [Fact]
    public async Task Slow_cancel_keeps_capturing_and_skips_intermediate_search_and_stale_cache()
    {
        var clock = new ManualTimeProvider();
        var overlay = new FakeOverlay();
        using var release = new ManualResetEventSlim();
        using var started = new ManualResetEventSlim();
        CancellationToken active = default;
        var advanced = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var graded = new TaskCompletionSource<MoveReview>(TaskCreationOptions.RunContinuationsAsynchronously);
        double? latency = null;
        var first = new BlockingEngine(token =>
        {
            active = token;
            started.Set();
            release.Wait(TimeSpan.FromSeconds(5));
            return ["d2d4"]; // Deliberately answer after cancellation.
        });
        var latest = new ReviewEngine { Full = (_, _) => Scored("e2e4") };
        int frames = 0, instances = 0;
        var cancelled = new List<bool>();
        var controller = new AnalysisController(TestConfig() with { EngineLimitStrength = true }, overlay,
            engineFactory: () => Interlocked.Increment(ref instances) == 1 ? first : latest,
            visionFactory: () => new FakeVision(() =>
            {
                clock.Advance(100);
                if (!started.IsSet)
                    return ConfidentResult(Start);

                if (++frames <= 4)
                    cancelled.Add(active.IsCancellationRequested);
                if (frames == 7)
                    advanced.SetResult();
                return ConfidentResult(frames <= 3 ? E4 : MidGame);
            }), captureRegion: _ => TestFrame(), timeProvider: clock)
        { PollInterval = TimeSpan.FromMilliseconds(5) };
        controller.ReviewChanged += review => { if (review is not null) graded.TrySetResult(review); };
        controller.DebugUpdated += report =>
        {
            if (report.Telemetry is { OverlayAction: "Ready" } telemetry)
                latency = telemetry.AnalysisMs;
        };

        controller.Start();
        try
        {
            await advanced.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal([false, false, false, true], cancelled);
            Assert.Equal(1, Volatile.Read(ref instances));
            Assert.Equal(0, overlay.DrawCount);
            release.Set();
            Assert.Equal("e2e4", (await graded.Task.WaitAsync(TimeSpan.FromSeconds(3))).Move.Uci);
        }
        finally
        {
            release.Set();
            await controller.StopAsync();
        }

        Assert.True(first.Disposed);
        Assert.True(latency >= 100); // Includes the wait for the old client to unwind.
        Assert.Equal(2, instances);
        Assert.Equal(["normal", "full"], latest.Log);
        Assert.Equal(1, overlay.DrawCount);
        Assert.StartsWith(MidGame + " w ", overlay.LastAnalysis!.Fen);
        var probe = new FakeEngine(_ => ["e2e4"]);
        await Observe(controller, new GameState('w'), probe, Start);
        Assert.Equal(1, probe.Calls);
    }

    [Fact]
    public async Task Reply_during_review_prioritizes_new_hints_and_regrades_only_the_player()
    {
        var clock = new ManualTimeProvider();
        var overlay = new FakeOverlay();
        var reviewing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completed = new TaskCompletionSource<MoveReview>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = new ReviewEngine
        {
            Full = (_, token) =>
            {
                reviewing.SetResult();
                token.WaitHandle.WaitOne(TimeSpan.FromSeconds(4));
                token.ThrowIfCancellationRequested();
                return Scored("d2d4");
            }
        };
        int instances = 0;
        var next = new ReviewEngine { Full = (_, _) => Scored("e2e4") };
        var controller = new AnalysisController(TestConfig() with { EngineLimitStrength = true }, overlay,
            engineFactory: () => ++instances == 1 ? first : next,
            visionFactory: () => new FakeVision(() =>
            {
                clock.Advance(100);
                return ConfidentResult(reviewing.Task.IsCompleted ? MidGame : overlay.DrawCount == 0 ? Start : E4);
            }), captureRegion: _ => TestFrame(), timeProvider: clock)
        { PollInterval = TimeSpan.FromMilliseconds(5) };
        controller.ReviewChanged += review => { if (review is not null) completed.TrySetResult(review); };
        controller.Start();
        try
        {
            var review = await completed.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal("e2e4", review.Move.Uci);
            Assert.Equal("Best", review.Grade);
            Assert.StartsWith(MidGame + " w ", overlay.LastAnalysis!.Fen);
        }
        finally
        {
            await controller.StopAsync();
        }
        Assert.Single(first.Searches);
        Assert.Equal(["normal", "full"], next.Log);
        Assert.StartsWith(Start, next.Searches.Single().Fen);
    }

    [Fact]
    public async Task A_misread_during_search_recovers_without_replacing_the_engine()
    {
        using var searching = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var overlay = new FakeOverlay();
        int instances = 0, frames = 0;
        var controller = new AnalysisController(TestConfig(), overlay,
            engineFactory: () =>
            {
                instances++;
                return new BlockingEngine(token =>
                {
                    searching.Set();
                    release.Wait(TimeSpan.FromSeconds(1), token);
                    return ["e2e4"];
                });
            },
            visionFactory: () => new FakeVision(() => ConfidentResult(
                searching.IsSet && Interlocked.Increment(ref frames) == 1 ? Start.Replace("RNBQKBNR", "PNBQKBNR") : Start)),
            captureRegion: _ => TestFrame()) { PollInterval = TimeSpan.FromMilliseconds(5) };

        controller.Start();
        try
        {
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref frames) > 1, TimeSpan.FromSeconds(1)));
            Assert.Equal(0, overlay.DrawCount);
            release.Set();
            Assert.True(await overlay.WaitForDrawAsync());
            Assert.Equal(["e2e4"], overlay.LastDraw);
            Assert.Equal(1, instances);
        }
        finally
        {
            release.Set();
            await controller.StopAsync();
        }
    }

    [Fact]
    public async Task Sustained_capture_instability_invalidates_search_until_recovery()
    {
        var clock = new ManualTimeProvider();
        var overlay = new FakeOverlay();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var interrupted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow = new BlockingEngine(token =>
        {
            started.SetResult();
            if (token.WaitHandle.WaitOne(TimeSpan.FromSeconds(4)))
                interrupted.TrySetResult();
            token.ThrowIfCancellationRequested();
            return ["d2d4"];
        });
        int instances = 0;
        var controller = new AnalysisController(TestConfig(), overlay,
            engineFactory: () => ++instances == 1 ? slow : new FakeEngine(_ => ["e2e4"]),
            visionFactory: () => new FakeVision(() =>
            {
                clock.Advance(500);
                return started.Task.IsCompleted && !interrupted.Task.IsCompleted
                    ? LowConfidenceResult(Start) : ConfidentResult(Start);
            }), captureRegion: _ => TestFrame(), timeProvider: clock)
        { PollInterval = TimeSpan.FromMilliseconds(5) };
        controller.Start();
        try
        {
            Assert.True(await overlay.WaitForDrawAsync());
        }
        finally
        {
            await controller.StopAsync();
        }
        Assert.True(interrupted.Task.IsCompleted);
        Assert.Equal(1, overlay.DrawCount);
        Assert.Equal(["e2e4"], overlay.LastDraw);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Quiet_frames_do_not_reset_a_streak_of_engine_failures(bool failToLaunch, bool mixed)
    {
        int instances = 0;
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var controller = new AnalysisController(TestConfig(), new FakeOverlay(),
            engineFactory: () =>
            {
                instances++;
                if (instances > 1 && failToLaunch)
                    throw new InvalidOperationException("could not start process");
                if (mixed && instances % 2 == 1)
                    return new FakeEngine(_ => throw new InvalidOperationException("bad response"));
                return new FakeEngine(_ => throw new EngineUnresponsiveException("lost"));
            },
            visionFactory: () => new FakeVision(() => ConfidentResult(Start)),
            captureRegion: _ => TestFrame()) { PollInterval = TimeSpan.FromMilliseconds(5) };
        controller.StatusChanged += status => { if (status == "Stopped") stopped.SetResult(); };
        controller.Start();
        try
        {
            await stopped.Task.WaitAsync(TimeSpan.FromSeconds(3));
        }
        finally
        {
            await controller.StopAsync();
        }
        Assert.Equal(1 + AnalysisController.MaxConsecutiveEngineRestarts, instances);
    }
}
