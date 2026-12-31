using ChessTrainer.Core.Analysis;
using ChessTrainer.Core.Calibration;
using ChessTrainer.Core.Capture;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Config;
using ChessTrainer.Core.Vision;
using OpenCvSharp;

namespace ChessTrainer.Tests;

public partial class AnalysisControllerTests
{
    private static Mat BrowserBoard(string name) =>
        ImageIo.Read(Path.Combine(AppContext.BaseDirectory, "Boards", "Chessground", name + ".png"))!;

    private static Mat Desktop(Mat board, bool two = false)
    {
        var image = new Mat(920, two ? 1850 : 1280, board.Type(), new Scalar(33, 33, 33, 255));
        using var target = new Mat(image, new Rect(240, 80, board.Width, board.Height));
        board.CopyTo(target);
        if (two)
        {
            using var right = new Mat(image, new Rect(1060, 80, board.Width, board.Height));
            board.CopyTo(right);
        }
        return image;
    }

    private static Mat Crop(Mat screen, BoardRegion region, int offsetX, int offsetY)
    {
        using var crop = new Mat(screen, new Rect(region.Left - offsetX, region.Top - offsetY,
            region.Width, region.Height));
        return crop.Clone();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Relocation_waits_for_persistent_loss_rechecks_and_keeps_the_tracked_position(bool disconnected)
    {
        using var start = BrowserBoard("start");
        using var board = BrowserBoard("middle");
        using var initial = new Mat();
        Cv2.Resize(board, initial, new Size(640, 640), interpolation: InterpolationFlags.Area);
        using var screen = Desktop(board);
        var root = Directory.CreateTempSubdirectory("ChessTrainer-Relocate-");
        try
        {
            Calibration.ExtractTemplates(start, BoardOrientation.WhiteBottom, root.FullName);
            var config = TestConfig() with { AutoLocateBoard = true, BoardRegion = new(0, 0, 640, 640) };
            using var vision = new Vision(config, root.FullName);
            var overlay = new FakeOverlay();
            var engine = new FakeEngine(_ => ["e1g1"]);
            var time = new ManualTimeProvider();
            bool moved = false;
            int scans = 0;
            var controller = new AnalysisController(config, overlay,
                captureRegion: region => !moved ? initial.Clone() : region != config.BoardRegion
                    ? Crop(screen, region, -1280, -100)
                    : disconnected ? throw new System.ComponentModel.Win32Exception(87) : TestFrame(),
                timeProvider: time, captureScreen: () => { scans++; return (screen.Clone(), -1280, -100); });
            var state = new GameState('w', trustAdoptedSide: true);
            var regions = new List<BoardRegion>();
            controller.BoardRelocated += regions.Add;
            Task Tick() => controller.TickAsync(vision, engine, state, default);
            await Tick();
            string? fen = state.CurrentFen;
            Assert.NotNull(fen);
            Assert.Equal(1, engine.Calls);
            moved = true;
            await Tick();
            time.Advance(1999);
            await Tick();
            Assert.Equal(0, scans);
            time.Advance(1);
            await Tick();
            Assert.Equal(1, scans);
            Assert.Empty(regions);
            time.Advance(200);
            await Tick();
            var located = Assert.Single(regions);
            Assert.InRange(located.Left, -1042, -1038);
            Assert.InRange(located.Top, -22, -18);
            Assert.Equal(board.Width, located.Width);
            await Tick();
            Assert.Equal(2, overlay.DrawCount);
            Assert.Equal(1, engine.Calls);
            Assert.Equal(fen, state.CurrentFen);
            Assert.Equal(1, scans);
            Assert.Equal(640, config.BoardRegion.Width);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task A_full_file_shift_is_detected_before_a_confident_wrong_position_can_resync()
    {
        using var start = BrowserBoard("start");
        using var board = BrowserBoard("middle");
        using var screen = Desktop(board);
        var root = Directory.CreateTempSubdirectory("ChessTrainer-Relocate-");
        try
        {
            Calibration.ExtractTemplates(start, BoardOrientation.WhiteBottom, root.FullName);
            var config = TestConfig() with { AutoLocateBoard = true, BoardRegion = new(150, 80, 720, 720) };
            using var vision = new Vision(config, root.FullName);
            using var shifted = Crop(screen, config.BoardRegion, 0, 0);
            var wrong = vision.ImageToResult(shifted, 'w');
            Assert.True(Vision.ResultIsConfident(wrong, 0.55, 2));
            var clock = new ManualTimeProvider();
            var state = new GameState('w', trustAdoptedSide: true, minResyncDuration: TimeSpan.FromMilliseconds(1500),
                timeProvider: clock);
            var controller = new AnalysisController(config, new FakeOverlay(), captureRegion: r => Crop(screen, r, 0, 0),
                timeProvider: clock, captureScreen: () => (screen.Clone(), 0, 0));
            var engine = new FakeEngine(_ => ["e1g1"]);
            var regions = new List<BoardRegion>();
            controller.BoardRelocated += regions.Add;
            string placement = vision.ImageToResult(board, 'w').Placement;
            Assert.NotEqual(placement, wrong.Placement);
            state.Observe(placement);
            foreach (int delay in new[] { 0, 500, 200, 1000 })
            {
                clock.Advance(delay);
                await controller.TickAsync(vision, engine, state, default);
            }
            Assert.Single(regions);
            Assert.Equal(placement, state.LastPlacement);
            Assert.Equal(state.CurrentFen, engine.LastFen);
        }
        finally { root.Delete(true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Live_scan_is_throttled_and_refuses_unrelated_boards(bool enabled)
    {
        using var start = BrowserBoard("start");
        using var unrelated = BrowserBoard("middle");
        using var screen = Desktop(unrelated);
        var root = Directory.CreateTempSubdirectory("ChessTrainer-Relocate-");
        try
        {
            Calibration.ExtractTemplates(start, BoardOrientation.WhiteBottom, root.FullName);
            var config = TestConfig() with { AutoLocateBoard = enabled };
            using var vision = new Vision(config, root.FullName);
            var clock = new ManualTimeProvider();
            int scans = 0;
            var controller = new AnalysisController(config, new FakeOverlay(), captureRegion: _ => TestFrame(),
                timeProvider: clock, captureScreen: () => { scans++; return (screen.Clone(), 0, 0); });
            var state = new GameState('w');
            state.Observe(Start);
            var engine = new FakeEngine(_ => []);
            var regions = new List<BoardRegion>();
            controller.BoardRelocated += regions.Add;
            foreach (int delay in new[] { 0, 2000, 200, 1000, 1800 })
            {
                clock.Advance(delay);
                await controller.TickAsync(vision, engine, state, default);
            }
            Assert.Equal(enabled ? 2 : 0, scans);
            Assert.Empty(regions);
            Assert.Equal(0, engine.Calls);
            Assert.Equal(Start, state.LastPlacement);
        }
        finally { root.Delete(true); }
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, false, false)]
    public void Snapshot_relocates_only_one_confirmed_board_when_enabled(bool enabled, bool two, bool vanished)
    {
        using var start = BrowserBoard("start");
        using var board = BrowserBoard("opening");
        using var screen = Desktop(board, two);
        var root = Directory.CreateTempSubdirectory("ChessTrainer-Relocate-");
        try
        {
            Calibration.ExtractTemplates(start, BoardOrientation.WhiteBottom, root.FullName);
            var config = TestConfig() with { AutoLocateBoard = enabled };
            var engine = new FakeEngine(_ => ["b8c6"]);
            int scans = 0;
            var analyzer = new BoardSnapshotAnalyzer(config, () => new Vision(config, root.FullName), () => engine,
                region => region == config.BoardRegion || vanished ? TestFrame() : Crop(screen, region, 0, 0),
                () => { scans++; return (screen.Clone(), 0, 0); });
            var result = analyzer.Analyze(PlayerColor.Black);
            bool success = enabled && !two && !vanished;
            Assert.Equal(enabled ? 1 : 0, scans);
            Assert.Equal(success, result.Ok);
            Assert.Equal(success, result.RelocatedRegion is not null);
            Assert.Equal(success ? 1 : 0, engine.Calls);
            if (success)
                Assert.Contains("5N2/PPPP1PPP/RNBQKB1R b - - 0 1", result.Fen);
        }
        finally { root.Delete(true); }
    }
}
