using ChessTrainer.Core.Analysis;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Config;
using ChessTrainer.Core.Engine;
using ChessTrainer.Core.Vision;
using OpenCvSharp;

namespace ChessTrainer.Tests;

public partial class AnalysisControllerTests
{
    private const string MidGame = "rnbqkbnr/pppp1ppp/8/4p3/4P3/8/PPPP1PPP/RNBQKBNR";
    private const string MidGameAfterNf3 = "rnbqkbnr/pppp1ppp/8/4p3/4P3/5N2/PPPP1PPP/RNBQKB1R";
    private const string MidGameAfterNf3Nc6 = "r1bqkbnr/pppp1ppp/2n5/4p3/4P3/5N2/PPPP1PPP/RNBQKB1R";

    [Fact]
    public async Task Player_turn_draws_engine_moves_with_tracked_fen()
    {
        var overlay = new FakeOverlay();
        var engine = new FakeEngine(_ => ["e2e4", "d2d4"]);
        var vision = new FakeVision(() => ConfidentResult(GameLogic.StartPlacement));
        var controller = NewController(overlay);
        var state = new GameState(
            'w',
            confirmFrames: 1,
            initialSideToMove: 'w',
            trustAdoptedSide: true);

        await controller.TickAsync(vision, engine, state, CancellationToken.None);

        Assert.Equal(1, engine.Calls);
        Assert.Equal($"{GameLogic.StartPlacement} w KQkq - 0 1", engine.LastFen);
        Assert.Equal(["e2e4", "d2d4"], overlay.LastDraw);
        Assert.Equal(engine.LastFen, overlay.LastAnalysis!.Fen);
        Assert.Equal('w', overlay.LastAnalysis.SideToMove);
        Assert.Equal(32, overlay.LastAnalysis.Lines[0].ScoreCp);

        // An unchanged frame must not requery the engine.
        await controller.TickAsync(vision, engine, state, CancellationToken.None);
        Assert.Equal(1, engine.Calls);
        Assert.Equal(1, overlay.DrawCount);
    }

    [Fact]
    public async Task Debug_fen_tracks_turn_and_clocks_even_while_a_new_frame_is_pending()
    {
        var controller = NewController(new FakeOverlay());
        var reports = new List<DebugInfo>();
        controller.DebugUpdated += reports.Add;
        var state = new GameState('w', confirmFrames: 2, initialSideToMove: 'b', trustAdoptedSide: true);
        var engine = new FakeEngine(_ => ["b8c6"]);
        const string afterNc6 = "r1bqkbnr/pppp1ppp/2n5/4p3/4P3/8/PPPP1PPP/RNBQKBNR";

        await Observe(controller, state, engine, MidGame);
        Assert.Equal($"{MidGame} b KQkq - 0 1", reports[^1].Fen);
        await Observe(controller, state, engine, afterNc6);
        Assert.Equal("Pending", reports[^1].Status);
        Assert.Equal(engine.LastFen, reports[^1].Fen);
        Assert.Equal(afterNc6, reports[^1].Placement);
        await Observe(controller, state, engine, afterNc6);
        Assert.Equal($"{afterNc6} w KQkq - 1 2", reports[^1].Fen);
        Assert.Equal(engine.LastFen, reports[^1].Fen);
        await controller.TickAsync(new FakeVision(() => LowConfidenceResult(Start)), engine, state, default);
        Assert.Equal(engine.LastFen, reports[^1].Fen);
        Assert.Equal('w', reports[^1].SideToMove);
        Assert.False(reports[^1].Synced);
    }

    [Fact]
    public async Task Same_position_reobserved_is_served_from_move_cache()
    {
        var overlay = new FakeOverlay();
        var engine = new FakeEngine(_ => ["e2e4"]);
        var vision = new FakeVision(() => ConfidentResult(GameLogic.StartPlacement));
        var controller = NewController(overlay);

        await controller.TickAsync(vision, engine, new GameState('w', confirmFrames: 1), CancellationToken.None);
        await controller.TickAsync(vision, engine, new GameState('w', confirmFrames: 1), CancellationToken.None);

        Assert.Equal(1, engine.Calls);
        Assert.Equal(2, overlay.DrawCount);
    }

    [Fact]
    public async Task Low_confidence_frames_hold_overlay_then_clear_after_budget()
    {
        var overlay = new FakeOverlay();
        var engine = new FakeEngine(_ => ["e2e4"]);
        VisionResult next = ConfidentResult(GameLogic.StartPlacement);
        var vision = new FakeVision(() => next);
        var clock = new ManualTimeProvider();
        var controller = new AnalysisController(TestConfig(), overlay,
            captureRegion: _ => TestFrame(), timeProvider: clock);
        var state = new GameState('w', confirmFrames: 1);

        await controller.TickAsync(vision, engine, state, CancellationToken.None);
        Assert.Equal(1, overlay.DrawCount);
        int clearsAfterDraw = overlay.ClearCount;

        next = LowConfidenceResult(GameLogic.StartPlacement);
        await controller.TickAsync(vision, engine, state, CancellationToken.None);
        clock.Advance(1999);
        await controller.TickAsync(vision, engine, state, CancellationToken.None);
        Assert.Equal(clearsAfterDraw, overlay.ClearCount);

        clock.Advance(1);
        await controller.TickAsync(vision, engine, state, CancellationToken.None);
        Assert.True(overlay.ClearCount > clearsAfterDraw);

        next = ConfidentResult(GameLogic.StartPlacement);
        await controller.TickAsync(vision, engine, state, CancellationToken.None);
        Assert.Equal(2, overlay.DrawCount);
        Assert.Equal(1, engine.Calls);
        Assert.Equal(engine.LastFen, overlay.LastAnalysis!.Fen);
        Assert.Equal(32, Assert.Single(overlay.LastAnalysis.Lines).ScoreCp);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Impossible_material_is_a_misread_frame_that_keeps_hints_and_tracking(bool firstFrame)
    {
        var overlay = new FakeOverlay();
        var controller = NewController(overlay);
        var engine = new FakeEngine(_ => ["e2e4"]);
        var state = new GameState('w', confirmFrames: 1, trustAdoptedSide: true);
        if (!firstFrame)
            await Observe(controller, state, engine, Start);
        int draws = overlay.DrawCount, clears = overlay.ClearCount;

        await Observe(controller, state, engine, Start.Replace("RNBQKBNR", "PNBQKBNR"));
        Assert.Equal((draws, clears), (overlay.DrawCount, overlay.ClearCount));
        Assert.Equal(firstFrame ? null : Start, state.LastPlacement);
        await Observe(controller, state, engine, Start);
        Assert.Equal(["e2e4"], overlay.LastDraw);
        Assert.Equal(1, overlay.DrawCount);
        Assert.Equal(1, engine.Calls);
    }

    [Fact]
    public async Task Invalid_turn_does_not_search_or_report_game_over_and_can_recover()
    {
        const string checkedKing = "4k3/8/8/8/8/8/4R3/4K3";
        var overlay = new FakeOverlay();
        var controller = NewController(overlay);
        var engine = new FakeEngine(_ => ["e2e3"]);
        var state = new GameState('w', confirmFrames: 1, trustAdoptedSide: true);
        await Observe(controller, state, engine, checkedKing);
        Assert.Equal(0, engine.Calls);
        Assert.StartsWith("Invalid position", AnalysisText.Study(overlay.LastAnalysis!));

        await Observe(controller, state, engine, "3k4/8/8/8/8/8/4R3/4K3");
        Assert.Equal(1, engine.Calls);
        Assert.Equal(["e2e3"], overlay.LastDraw);
    }

    [Fact]
    public async Task Uncertain_squares_update_even_on_rejected_and_unchanged_frames()
    {
        var overlay = new FakeOverlay();
        var controller = NewController(overlay);
        var state = new GameState('w');
        var engine = new FakeEngine(_ => ["e2e4"]);
        await Observe(controller, state, engine, Start);
        var unknown = LowConfidenceResult(Start) with
        {
            Squares = [new SquareObservation(6, 4, "e2", null, 0.1, 0.2, 0.1, 'P', true)]
        };
        await controller.TickAsync(new FakeVision(() => unknown), engine, state, default);
        Assert.Equal(["e2"], overlay.Markers);
        Assert.Equal(1, engine.Calls);
        await Observe(controller, state, engine, Start);
        Assert.Empty(overlay.Markers);
        Assert.Equal(1, engine.Calls);
    }

    [Fact]
    public async Task Empty_engine_result_is_published_for_the_presenter()
    {
        var overlay = new FakeOverlay();
        var controller = NewController(overlay);
        var vision = new FakeVision(() => ConfidentResult(GameLogic.StartPlacement));

        await controller.TickAsync(vision, new FakeEngine(_ => []),
            new GameState('w', confirmFrames: 1), CancellationToken.None);

        Assert.NotNull(overlay.LastAnalysis);
        Assert.Empty(overlay.LastAnalysis.Lines);
    }

    [Fact]
    public async Task Trusted_midgame_start_draws_immediately()
    {
        var overlay = new FakeOverlay();
        var engine = new FakeEngine(_ => ["g1f3"]);
        VisionResult next = ConfidentResult(MidGame);
        var vision = new FakeVision(() => next);
        var controller = NewController(overlay);
        var state = new GameState(
            'w',
            confirmFrames: 1,
            initialSideToMove: 'w',
            trustAdoptedSide: true);

        // Trusted live start: analyze the current board immediately.
        await controller.TickAsync(vision, engine, state, CancellationToken.None);
        Assert.Equal(1, engine.Calls);
        Assert.Equal(1, overlay.DrawCount);
        Assert.Equal($"{MidGame} w KQkq - 0 1", engine.LastFen);

        // Confirmed white move: side to move becomes black and redraws.
        next = ConfidentResult(MidGameAfterNf3);
        await controller.TickAsync(vision, engine, state, CancellationToken.None);
        Assert.Equal(2, engine.Calls);
        Assert.Equal(2, overlay.DrawCount);
        Assert.Contains(" b ", engine.LastFen);

        // Black replies: white (the player) to move, certain → arrows.
        next = ConfidentResult(MidGameAfterNf3Nc6);
        await controller.TickAsync(vision, engine, state, CancellationToken.None);
        Assert.Equal(3, engine.Calls);
        Assert.Equal(3, overlay.DrawCount);
        Assert.Contains(" w ", engine.LastFen);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Failed_engine_is_restarted_and_position_redrawn(bool timeout)
    {
        var overlay = new FakeOverlay();
        var engines = new List<FakeEngine>();
        var controller = new AnalysisController(
            TestConfig(),
            overlay,
            engineFactory: () =>
            {
                var engine = engines.Count == 0
                    ? new FakeEngine(_ => throw (timeout
                        ? new EngineUnresponsiveException("fake hang") : new InvalidOperationException("bad response")))
                    : new FakeEngine(_ => ["e2e4"]);
                engines.Add(engine);
                return engine;
            },
            visionFactory: () => new FakeVision(() => ConfidentResult(GameLogic.StartPlacement)),
            captureRegion: _ => TestFrame())
        {
            PollInterval = TimeSpan.FromMilliseconds(10),
        };

        controller.Start();
        bool drew = await overlay.WaitForDrawAsync();
        await controller.StopAsync();

        Assert.True(drew);
        Assert.Equal(2, engines.Count);
        Assert.True(engines[0].Disposed);
        Assert.True(engines[1].Disposed);
        Assert.False(controller.IsRunning);
    }

    [Fact]
    public async Task Stop_then_immediate_start_runs_again()
    {
        var overlay = new FakeOverlay();
        var controller = new AnalysisController(
            TestConfig(),
            overlay,
            engineFactory: () => new FakeEngine(_ => ["e2e4"]),
            visionFactory: () => new FakeVision(() => ConfidentResult(GameLogic.StartPlacement)),
            captureRegion: _ => TestFrame())
        {
            PollInterval = TimeSpan.FromMilliseconds(10),
        };

        controller.Start();
        Assert.True(overlay.WaitForDraw(TimeSpan.FromSeconds(10)));

        // FIX Phase 4.2: after the await the loop is fully gone, so an
        // immediate Start must succeed instead of reporting "already running".
        await controller.StopAsync();
        Assert.False(controller.IsRunning);

        controller.Start();
        Assert.True(controller.IsRunning);
        Assert.True(overlay.WaitForDraw(TimeSpan.FromSeconds(10)));
        await controller.StopAsync();
    }

    [Fact]
    public async Task Status_is_deduplicated_and_quiet_ticks_share_a_debug_interval()
    {
        var clock = new ManualTimeProvider();
        var controller = new AnalysisController(TestConfig() with { EngineMoveTimeMs = 455 },
            new FakeOverlay(), captureRegion: _ => TestFrame(), timeProvider: clock);
        var statuses = new List<string>();
        var debug = new List<string>();
        controller.StatusChanged += statuses.Add;
        controller.DebugUpdated += info => debug.Add(info.Status);
        var engine = new FakeEngine(_ => ["g1f3"]);
        var state = new GameState('w', confirmFrames: 3, trustAdoptedSide: true);
        var next = ConfidentResult(MidGame);
        var vision = new FakeVision(() => next);
        Task Tick() => controller.TickAsync(vision, engine, state, CancellationToken.None);

        await Tick();
        Assert.Equal(455, engine.MoveTimeMs);
        await Tick();
        await Tick();
        clock.Advance(499);
        next = ConfidentResult(MidGameAfterNf3);
        await Tick();
        Assert.Equal(["Initialized", "Unchanged"], debug);
        clock.Advance(1);
        await Tick();
        await Tick();
        Assert.Equal(["Initialized", "Unchanged", "Pending", "Changed"], debug);
        Assert.Equal(["Initial placement adopted.", "Placement unchanged.",
            "Legal transition pending confirmation.", "Legal transition confirmed."], statuses);
    }

    [Fact]
    public async Task Failed_frames_report_immediately_but_disk_samples_are_rate_limited()
    {
        var clock = new ManualTimeProvider();
        var controller = new AnalysisController(TestConfig() with { DebugSaveFailedScreenshots = true },
            new FakeOverlay(), captureRegion: _ => TestFrame(), timeProvider: clock);
        var reports = new List<DebugInfo>();
        controller.DebugUpdated += reports.Add;
        var vision = new FakeVision(() => LowConfidenceResult(MidGame));
        var engine = new FakeEngine(_ => []);
        var state = new GameState('w');
        Task Tick() => controller.TickAsync(vision, engine, state, CancellationToken.None);
        try
        {
            await Tick();
            clock.Advance(499);
            await Tick();
            clock.Advance(1);
            await Tick();
            Assert.Equal(3, reports.Count);
            Assert.All(reports, report => Assert.Equal("LowConfidence", report.Status));
            Assert.True(Directory.Exists(reports[0].SamplePath));
            Assert.Null(reports[1].SamplePath);
            Assert.True(Directory.Exists(reports[2].SamplePath));
        }
        finally
        {
            foreach (var report in reports)
                if (report.SamplePath is { } path && Directory.Exists(path))
                    Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public async Task Restart_statuses_stay_ordered_and_quiet_updates_reset_on_start()
    {
        var statuses = new List<string>();
        var quiet = new SemaphoreSlim(0);
        int starts = 0;
        var controller = new AnalysisController(
            TestConfig(), new FakeOverlay(),
            engineFactory: () => ++starts == 1
                ? new FakeEngine(_ => throw new EngineUnresponsiveException("test"))
                : new FakeEngine(_ => ["e2e4"]),
            visionFactory: () => new FakeVision(() => ConfidentResult(GameLogic.StartPlacement)),
            captureRegion: _ => TestFrame(), timeProvider: new ManualTimeProvider())
        {
            PollInterval = TimeSpan.FromMilliseconds(5),
        };
        controller.StatusChanged += statuses.Add;
        controller.DebugUpdated += report =>
        {
            if (report.Telemetry?.OverlayAction == "NoChange")
                quiet.Release();
        };

        for (int run = 0; run < 2; run++)
        {
            controller.Start();
            bool updated = await quiet.WaitAsync(TimeSpan.FromSeconds(1));
            await controller.StopAsync();
            Assert.True(updated);
        }

        Assert.Equal(["Starting", "Running", "Engine unresponsive; restarting (1/3): test",
            "Engine restarted", "Placement unchanged.", "Stopping", "Stopped"], statuses.Take(7));
        Assert.Equal("Starting", statuses[7]);
        Assert.Equal("Stopped", statuses[^1]);
    }

    [Fact]
    public async Task Status_handlers_can_query_the_controller_on_another_thread()
    {
        var overlay = new FakeOverlay();
        var statuses = new List<string>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var initialized = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool launchedEarly = false;
        bool starting = false;
        bool blocked = false;
        var controller = new AnalysisController(TestConfig(), overlay,
            visionFactory: () =>
            {
                launchedEarly = !started.Task.IsCompleted;
                return new FakeVision(() => ConfidentResult(GameLogic.StartPlacement));
            },
            engineFactory: () => new FakeEngine(_ => ["e2e4"]),
            captureRegion: _ => TestFrame())
        {
            PollInterval = TimeSpan.FromMinutes(1),
        };
        controller.StatusChanged += status =>
        {
            statuses.Add(status);
            if (!CanReadRunningOnAnotherThread(controller))
                blocked = true;
            if (status == "Starting")
            {
                starting = controller.IsStarting;
                started.SetResult();
            }
            if (status == "Initial placement adopted.")
                initialized.SetResult();
        };

        controller.Start();
        await initialized.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.False(controller.IsStarting);
        await controller.StopAsync().WaitAsync(TimeSpan.FromSeconds(4));

        Assert.False(blocked);
        Assert.False(launchedEarly);
        Assert.True(starting);
        Assert.False(controller.IsStarting);
        Assert.Equal(["Starting", "Running", "Initial placement adopted.", "Stopping", "Stopped"], statuses);
    }

    // The subscriber deliberately waits synchronously. Bound the wait so a lock
    // regression fails the test instead of hanging the entire test process.
    private static bool CanReadRunningOnAnotherThread(AnalysisController controller) =>
        Task.Run(() => controller.IsRunning).Wait(TimeSpan.FromSeconds(1));

    [Fact]
    public async Task Idle_shutdown_only_clears_and_cannot_detach_a_concurrent_start()
    {
        var overlay = new FakeOverlay();
        var controller = NewController(overlay);
        var statuses = new List<string>();
        controller.StatusChanged += statuses.Add;

        controller.Shutdown();
        Assert.Empty(statuses);
        Assert.Equal(1, overlay.ClearCount);

        // Start while the idle shutdown is still inside its final overlay call.
        overlay.OnClear = () =>
        {
            overlay.OnClear = null;
            controller.Start();
        };
        controller.Shutdown();
        Assert.True(controller.IsRunning);
        await controller.StopAsync();
        Assert.False(controller.IsRunning);
        Assert.Equal("Starting", statuses[0]);
        Assert.Equal(["Stopping", "Stopped"], statuses.TakeLast(2));
    }

    [Fact]
    public async Task Concurrent_stop_and_shutdown_share_the_same_session_cleanup()
    {
        var overlay = new FakeOverlay();
        var controller = new AnalysisController(TestConfig(), overlay,
            engineFactory: () => new FakeEngine(_ => ["e2e4"]),
            visionFactory: () => new FakeVision(() => ConfidentResult(GameLogic.StartPlacement)),
            captureRegion: _ => TestFrame());
        var statuses = new List<string>();
        controller.StatusChanged += statuses.Add;
        for (int iteration = 0; iteration < 40; iteration++)
        {
            statuses.Clear();
            controller.Start();
            Assert.True(await overlay.WaitForDrawAsync());
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var stop = Task.Run(async () => { await start.Task; await controller.StopAsync(); });
            var shutdown = Task.Run(async () => { await start.Task; controller.Shutdown(); });
            start.SetResult();
            await Task.WhenAll(stop, shutdown).WaitAsync(TimeSpan.FromSeconds(3));
            Assert.False(controller.IsRunning);
            Assert.Equal(["Stopping", "Stopped"], statuses.TakeLast(2));
            Assert.Single(statuses, status => status == "Stopped");
        }
    }

    [Fact]
    public async Task Shutdown_timeout_leaves_the_session_attached_until_the_worker_exits()
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var engine = new BlockingEngine(token =>
        {
            entered.SetResult(token);
            release.Wait(TimeSpan.FromSeconds(2));
            return ["e2e4"];
        });
        var overlay = new FakeOverlay();
        var controller = new AnalysisController(TestConfig(), overlay,
            engineFactory: () => engine,
            visionFactory: () => new FakeVision(() => ConfidentResult(GameLogic.StartPlacement)),
            captureRegion: _ => TestFrame());

        controller.Start();
        var token = await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        controller.Shutdown(TimeSpan.Zero);
        var stop = controller.StopAsync();
        try
        {
            Assert.True(controller.IsRunning);
            Assert.True(token.WaitHandle.WaitOne(0));
            Assert.False(stop.IsCompleted);
            Assert.False(engine.Disposed);
            Assert.Throws<InvalidOperationException>(() => controller.ReloadConfig(TestConfig()));
        }
        finally
        {
            release.Set();
            await stop.WaitAsync(TimeSpan.FromSeconds(2));
        }

        Assert.True(engine.Disposed);
        Assert.Throws<ObjectDisposedException>(() => token.WaitHandle);
        Assert.False(controller.IsRunning);
        Assert.Equal(0, overlay.DrawCount);
    }

    [Fact]
    public async Task Fatal_vision_factory_failure_detaches_and_allows_restart()
    {
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var overlay = new FakeOverlay();
        int attempts = 0;
        var controller = new AnalysisController(TestConfig(), overlay,
            engineFactory: () => new FakeEngine(_ => ["e2e4"]),
            visionFactory: () => ++attempts == 1
                ? throw new InvalidOperationException("vision failed")
                : new FakeVision(() => ConfidentResult(GameLogic.StartPlacement)),
            captureRegion: _ => TestFrame());
        var statuses = new List<string>();
        controller.StatusChanged += status =>
        {
            statuses.Add(status);
            if (status == "Stopped")
                stopped.TrySetResult();
        };

        controller.Start();
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(controller.IsRunning);
        Assert.False(controller.IsStarting);
        Assert.Equal(["Starting", "Stopped: vision failed", "Stopped"], statuses);
        controller.Start();
        Assert.True(await overlay.WaitForDrawAsync());
        await controller.StopAsync();
        Assert.Equal(2, attempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Throwing_stop_handler_cannot_skip_cancellation_cleanup_or_wait(bool failAfterCancellation)
    {
        var overlay = new FakeOverlay();
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int factories = 0;
        var engine = new BlockingEngine(token =>
        {
            entered.SetResult();
            if (!token.WaitHandle.WaitOne(TimeSpan.FromSeconds(2)) || !release.Wait(TimeSpan.FromSeconds(2)))
                throw new TimeoutException();

            if (failAfterCancellation)
                throw new EngineUnresponsiveException("cancelled read");
            return ["e2e4"];
        });
        var controller = new AnalysisController(TestConfig(), overlay,
            engineFactory: () => { factories++; return engine; },
            visionFactory: () => new FakeVision(() => ConfidentResult(GameLogic.StartPlacement)),
            captureRegion: _ => TestFrame());
        var statuses = new List<string>();
        var reports = new List<DebugInfo>();
        controller.DebugUpdated += reports.Add;
        controller.StatusChanged += status =>
        {
            statuses.Add(status);
            if (status == "Stopping")
                throw new InvalidOperationException("subscriber failed");
        };

        controller.Start();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Task stop = controller.StopAsync();
        try
        {
            Assert.False(stop.IsCompleted);
            Assert.True(overlay.ClearCount > 0);
            controller.Start();
            Assert.True(controller.IsRunning);
        }
        finally
        {
            release.Set();
            await stop.WaitAsync(TimeSpan.FromSeconds(2));
        }

        Assert.True(engine.Disposed);
        Assert.False(controller.IsRunning);
        Assert.Equal(1, factories);
        Assert.Equal(0, overlay.DrawCount);
        Assert.Empty(reports);
        Assert.Equal(["Starting", "Running", "Stopping", "Stopped"], statuses);

        // A late answer must not have filled the cache for this FEN.
        var fresh = new FakeEngine(_ => ["d2d4"]);
        await controller.TickAsync(new FakeVision(() => ConfidentResult(GameLogic.StartPlacement)),
            fresh, new GameState('w'), CancellationToken.None);
        Assert.Equal(1, fresh.Calls);
    }

    private static AnalysisController NewController(FakeOverlay overlay) =>
        new(
            TestConfig(),
            overlay,
            engineFactory: () => new FakeEngine(_ => []),
            visionFactory: () => new FakeVision(() => ConfidentResult(GameLogic.StartPlacement)),
            captureRegion: _ => TestFrame());

    private static AppConfig TestConfig() => new()
    {
        PlayerColor = PlayerColor.White,
        InitialSideToMove = PlayerColor.White,
        BoardOrientation = BoardOrientation.WhiteBottom,
        BoardRegion = new BoardRegion(0, 0, 64, 64),
        DebugSaveFailedScreenshots = false,
    };

    private static Mat TestFrame() => new(8, 8, MatType.CV_8UC3, Scalar.All(0));

    private static VisionResult ConfidentResult(string placement) =>
        BuildResult(placement, confidence: 0.99);

    private static VisionResult LowConfidenceResult(string placement) =>
        BuildResult(placement, confidence: 0.10);

    private static VisionResult BuildResult(string placement, double confidence) =>
        new(
            GameLogic.BuildFen(placement, 'w', "KQkq"),
            placement,
            confidence,
            BoardArrayFrom(placement),
            Squares: []);

    private static char?[][] BoardArrayFrom(string placement)
    {
        var squares = GameLogic.PlacementToSquares(placement);
        var board = new char?[8][];
        for (int row = 0; row < 8; row++)
        {
            board[row] = new char?[8];
            for (int col = 0; col < 8; col++)
                board[row][col] = squares[$"{(char)('a' + col)}{8 - row}"];
        }

        return board;
    }

    private sealed class FakeOverlay : IMoveOverlay
    {
        public IReadOnlyList<string> Markers { get; private set; } = [];
        public void MarkUncertain(IReadOnlyList<string> squares) => Markers = squares;
        private readonly object _sync = new();
        private readonly List<string[]> _draws = [];
        private readonly SemaphoreSlim _drawSignal = new(0);
        private int _clears;

        public int DrawCount
        {
            get
            {
                lock (_sync)
                    return _draws.Count;
            }
        }

        public string[]? LastDraw
        {
            get
            {
                lock (_sync)
                    return _draws.Count == 0 ? null : _draws[^1];
            }
        }

        public int ClearCount
        {
            get
            {
                lock (_sync)
                    return _clears;
            }
        }

        public Action? OnShow { get; set; }

        public void ShowAnalysis(PositionAnalysis analysis)
        {
            OnShow?.Invoke();
            lock (_sync)
            {
                LastAnalysis = analysis;
                _draws.Add(analysis.Lines.Select(line => line.Move).ToArray());
            }
            _drawSignal.Release();
        }

        public PositionAnalysis? LastAnalysis { get; private set; }

        public Action? OnClear { get; set; }

        public void Clear()
        {
            OnClear?.Invoke();
            lock (_sync)
                _clears++;
        }

        public Task<bool> WaitForDrawAsync() => _drawSignal.WaitAsync(TimeSpan.FromSeconds(2));

        public bool WaitForDraw(TimeSpan timeout) => _drawSignal.Wait(timeout);
    }

    private sealed class FakeVision(Func<VisionResult> next) : IVisionAnalyzer
    {
        public VisionResult ImageToResult(Mat boardImage, char activeColor) => next();

        public void Dispose()
        {
        }
    }

    private sealed class BlockingEngine(Func<CancellationToken, IReadOnlyList<string>> search) : IEngineClient
    {
        public bool Disposed { get; private set; }

        public IReadOnlyList<EngineLine> AnalyzeFullStrength(
            string fen, int moveTimeMs, int n, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Unexpected review search.");

        public IReadOnlyList<EngineLine> GetRecommendedMoves(
            string fen, int moveTimeMs, int n, CancellationToken cancellationToken = default) =>
            search(cancellationToken).Select(m => new EngineLine(m, 32, null, 10, [m])).ToArray();

        public void Dispose() => Disposed = true;
    }

    private sealed class FakeEngine(Func<string, IReadOnlyList<string>> moves) : IEngineClient
    {
        public int Calls { get; private set; }

        public int MoveTimeMs { get; private set; }

        public string? LastFen { get; private set; }

        public bool Disposed { get; private set; }

        public IReadOnlyList<EngineLine> AnalyzeFullStrength(
            string fen, int moveTimeMs, int n, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Unexpected review search.");

        public IReadOnlyList<EngineLine> GetRecommendedMoves(
            string fen, int moveTimeMs = 1000, int n = 3, CancellationToken cancellationToken = default)
        {
            Calls++;
            LastFen = fen;
            MoveTimeMs = moveTimeMs;
            return moves(fen).Select(m => new EngineLine(m, 32, null, 10, [m])).ToArray();
        }

        public void Dispose() => Disposed = true;
    }
}
