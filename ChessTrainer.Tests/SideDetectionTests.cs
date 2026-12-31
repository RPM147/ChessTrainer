using ChessTrainer.Core.Analysis;
using ChessTrainer.Core.Calibration;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Config;
using ChessTrainer.Core.Vision;
using OpenCvSharp;

namespace ChessTrainer.Tests;

public partial class AnalysisControllerTests
{
    internal static AnalysisController SideController(AppConfig config, IMoveOverlay overlay, Mat board) =>
        new(config, overlay, engineFactory: () => new FakeEngine(_ => ["g1f3"]),
            visionFactory: () => new FakeVision(() => ConfidentResult(MidGame)),
            captureRegion: _ => board.Clone()) { PollInterval = TimeSpan.FromMilliseconds(10) };

    [Theory]
    [InlineData(true, false, 'b')]
    [InlineData(true, true, 'w')]
    [InlineData(false, false, 'w')]
    [InlineData(false, true, 'b')]
    public async Task Side_detection_waits_before_vision_and_only_overrides_the_start_turn_when_enabled(
        bool enabled, bool start, char expected)
    {
        using var black = BoardOrientationReaderTests.Board(BoardOrientation.BlackBottom);
        int frames = 0, firstObservation = 0;
        var overlay = new FakeOverlay();
        var sides = new List<BoardOrientation>();
        var config = TestConfig() with
        {
            AutoDetectSide = enabled,
            InitialSideToMove = !enabled && start ? PlayerColor.Black : PlayerColor.White
        };
        var controller = new AnalysisController(config, overlay,
            engineFactory: () => new FakeEngine(_ => ["e2e4"]),
            visionFactory: () => new FakeVision(() =>
            {
                if (firstObservation == 0)
                    firstObservation = frames;
                return ConfidentResult(start ? Start : MidGame);
            }),
            captureRegion: _ => { frames++; return black.Clone(); }) { PollInterval = TimeSpan.FromMilliseconds(5) };
        controller.SideChanged += sides.Add;
        controller.Start();
        try { Assert.True(await overlay.WaitForDrawAsync()); }
        finally { await controller.StopAsync(); }

        Assert.Equal(enabled ? 2 : 1, firstObservation);
        Assert.Equal(expected, overlay.LastAnalysis!.SideToMove);
        if (enabled)
            Assert.Equal(BoardOrientation.BlackBottom, Assert.Single(sides));
        else
            Assert.Empty(sides);
        Assert.Equal(BoardOrientation.WhiteBottom, config.BoardOrientation);
    }

    [Fact]
    public async Task Side_detection_skips_a_glitch_then_discards_a_late_reply_without_replacing_the_engine()
    {
        using var white = BoardOrientationReaderTests.Board(BoardOrientation.WhiteBottom);
        using var black = BoardOrientationReaderTests.Board(BoardOrientation.BlackBottom);
        using var thinking = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var overlay = new FakeOverlay();
        int calls = 0, factories = 0, frames = 0;
        var observations = new List<int>();
        var sides = new List<BoardOrientation>();
        var engine = new BlockingEngine(_ =>
        {
            if (++calls > 1)
                return ["b8c6"];
            thinking.Set();
            release.Wait(TimeSpan.FromSeconds(5));
            return ["g1f3"];
        });
        var controller = new AnalysisController(TestConfig() with { AutoDetectSide = true }, overlay,
            engineFactory: () => { factories++; return engine; },
            visionFactory: () => new FakeVision(() =>
            {
                observations.Add(frames);
                return ConfidentResult(MidGame);
            }),
            captureRegion: _ => !thinking.IsSet || ++frames == 2 ? white.Clone() : black.Clone())
        { PollInterval = TimeSpan.FromMilliseconds(5) };
        controller.SideChanged += side =>
        {
            sides.Add(side);
            release.Set();
        };
        controller.Start();
        try { Assert.True(await overlay.WaitForDrawAsync()); }
        finally
        {
            release.Set();
            await controller.StopAsync();
        }

        Assert.Equal(1, factories);
        Assert.Equal(2, calls);
        Assert.Equal(1, overlay.DrawCount);
        Assert.Equal(["b8c6"], overlay.LastDraw);
        Assert.Equal('b', overlay.LastAnalysis!.SideToMove);
        Assert.Equal(BoardOrientation.BlackBottom, Assert.Single(sides));
        Assert.Equal([0, 2, 4], observations.Distinct().Take(3));
        Assert.Equal(2, controller.RecordedGames.Count);
        Assert.All(controller.RecordedGames, game => Assert.Empty(game.Moves));
    }

    [Fact]
    public async Task Manual_side_switch_stays_until_the_coordinates_change()
    {
        using var white = BoardOrientationReaderTests.Board(BoardOrientation.WhiteBottom);
        using var black = BoardOrientationReaderTests.Board(BoardOrientation.BlackBottom);
        var overlay = new FakeOverlay();
        var sides = new List<BoardOrientation>();
        int afterSwitch = 0;
        using var turnBoard = new ManualResetEventSlim();
        var controller = new AnalysisController(TestConfig() with { AutoDetectSide = true }, overlay,
            engineFactory: () => new FakeEngine(_ => ["g1f3"]),
            visionFactory: () => new FakeVision(() => ConfidentResult(MidGame)),
            captureRegion: _ => turnBoard.IsSet && ++afterSwitch is 6 or 7 ? black.Clone() : white.Clone())
        { PollInterval = TimeSpan.FromMilliseconds(5) };
        controller.SideChanged += sides.Add;
        controller.Start();
        try
        {
            Assert.True(await overlay.WaitForDrawAsync());
            controller.SwitchSide();
            Assert.True(await overlay.WaitForDrawAsync());
            Assert.Equal('b', overlay.LastAnalysis!.SideToMove);
            turnBoard.Set();
            Assert.True(await overlay.WaitForDrawAsync());
        }
        finally { await controller.StopAsync(); }
        Assert.True(afterSwitch >= 9);
        Assert.Equal([BoardOrientation.BlackBottom, BoardOrientation.WhiteBottom], sides);
        Assert.Equal('w', overlay.LastAnalysis!.SideToMove);
    }

    [Fact]
    public async Task Side_detection_warns_once_after_three_seconds_and_keeps_tracking()
    {
        var time = new ManualTimeProvider();
        var statuses = new List<string>();
        var enough = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int frames = 0;
        var overlay = new FakeOverlay();
        var controller = new AnalysisController(TestConfig() with { AutoDetectSide = true }, overlay,
            engineFactory: () => new FakeEngine(_ => ["g1f3"]),
            visionFactory: () => new FakeVision(() =>
            {
                if (++frames == 7)
                    enough.TrySetResult();
                return ConfidentResult(MidGame);
            }),
            captureRegion: _ => { time.Advance(1000); return TestFrame(); }, timeProvider: time)
        { PollInterval = TimeSpan.FromMilliseconds(5) };
        controller.StatusChanged += status =>
        {
            if (status.StartsWith("Board coordinates"))
                statuses.Add($"{frames}: {status}");
        };
        controller.Start();
        try
        {
            await enough.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.True(await overlay.WaitForDrawAsync());
        }
        finally { await controller.StopAsync(); }
        Assert.True(controller.SideUnreadable);
        Assert.Equal("2: Board coordinates are not readable. Keeping Player, Board and Turn.", Assert.Single(statuses));
        Assert.Equal('w', overlay.LastAnalysis!.SideToMove);
    }

    [Theory]
    [InlineData("start")]
    [InlineData("reverse")]
    public void Pieces_without_ranks_never_determine_the_side(string name)
    {
        using var board = BrowserBoard(name);
        Assert.Null(BoardOrientationReader.Read(board));
    }

    private const string ReversedPosition = "r3k2r/ppp2ppp/2npbn2/4p3/4P3/2NPBN2/PPP2PPP/R3K2R";

    private static void AddBlackRanks(Mat board)
    {
        using var labels = BoardOrientationReaderTests.Board(BoardOrientation.BlackBottom, board.Width, em: 12);
        using var bgr = new Mat();
        Cv2.CvtColor(labels, bgr, ColorConversionCodes.BGRA2BGR);
        for (int i = 0; i < 8; i++)
        {
            var rect = new Rect(board.Width - 13, i * board.Height / 8, 13, 16);
            using var from = new Mat(bgr, rect);
            using var to = new Mat(board, rect);
            from.CopyTo(to);
        }
    }

    [Fact]
    public void Live_relocation_checks_the_tracked_position_in_the_new_orientation()
    {
        using var start = BrowserBoard("start");
        using var board = BrowserBoard("reverse");
        AddBlackRanks(board);
        using var screen = Desktop(board);
        var root = Directory.CreateTempSubdirectory("ChessTrainer-Turn-");
        try
        {
            Calibration.ExtractTemplates(start, BoardOrientation.WhiteBottom, root.FullName);
            var config = TestConfig() with { AutoDetectSide = true, AutoLocateBoard = true };
            using var vision = new Vision(config, root.FullName);
            var state = new GameState('w');
            state.Observe(ReversedPosition);
            Assert.NotEqual(ReversedPosition, vision.ImageToResult(board, 'w').Placement);
            var candidate = BoardRelocator.Find(config, vision, 'w', () => (screen.Clone(), 0, 0), state);
            Assert.NotNull(candidate);
            var confirmed = BoardRelocator.Confirm(candidate, config, vision, 'w', r => Crop(screen, r, 0, 0));
            Assert.Equal(ReversedPosition, confirmed?.Reading.Placement);
            Assert.Equal(BoardOrientation.BlackBottom, confirmed?.DetectedOrientation);
        }
        finally { root.Delete(true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Snapshot_detects_the_side_on_the_actual_board_even_after_relocation(bool moved)
    {
        using var start = BrowserBoard("start");
        using var board = BrowserBoard("reverse");
        AddBlackRanks(board);
        using var screen = Desktop(board);
        var root = Directory.CreateTempSubdirectory("ChessTrainer-Side-");
        try
        {
            Calibration.ExtractTemplates(start, BoardOrientation.WhiteBottom, root.FullName);
            var config = TestConfig() with { AutoDetectSide = true, AutoLocateBoard = moved };
            var engine = new FakeEngine(_ => ["a8b8"]);
            var analyzer = new BoardSnapshotAnalyzer(config, () => new Vision(config, root.FullName), () => engine,
                region => !moved ? board.Clone() : region == config.BoardRegion ? TestFrame() : Crop(screen, region, 0, 0),
                () => (screen.Clone(), 0, 0));
            var result = analyzer.Analyze(PlayerColor.White);
            Assert.True(result.Ok, result.Message);
            Assert.Equal(moved, result.RelocatedRegion is not null);
            Assert.Equal(BoardOrientation.BlackBottom, result.DetectedOrientation);
            Assert.Equal(ReversedPosition + " b - - 0 1", engine.LastFen);
        }
        finally { root.Delete(true); }
    }
}
