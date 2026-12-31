using ChessTrainer.Core.Analysis;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Config;
using ChessTrainer.Core.Engine;
using ChessTrainer.Core.Vision;
using OpenCvSharp;

namespace ChessTrainer.Tests;

public class BoardSnapshotAnalyzerTests
{
    private const string MidGame = "rnbqkbnr/pppp1ppp/8/4p3/4P3/8/PPPP1PPP/RNBQKBNR";

    [Fact]
    public void Static_board_analysis_uses_selected_side_and_conservative_fen_fields()
    {
        var engine = new FakeEngine(_ => ["g1f3"]);
        var analyzer = new BoardSnapshotAnalyzer(
            TestConfig(),
            visionFactory: () => new FakeVision(ConfidentResult(MidGame, 'w')),
            engineFactory: () => engine,
            captureRegion: _ => TestFrame());

        var result = analyzer.Analyze(PlayerColor.White);

        Assert.True(result.Ok);
        Assert.Equal($"{MidGame} w - - 0 1", result.Fen);
        Assert.Equal(result.Fen, engine.LastFen);
        Assert.Equal("g1f3", Assert.Single(result.Moves).Move);
        Assert.True(engine.Disposed);
    }

    [Theory]
    [InlineData("7k/6Q1/6K1/8/8/8/8/8", "Checkmate")]
    [InlineData("7k/5Q2/5K2/8/8/8/8/8", "Stalemate")]
    public void Terminal_board_is_a_successful_analysis_without_hints(string placement, string message)
    {
        var analyzer = new BoardSnapshotAnalyzer(
            TestConfig(),
            visionFactory: () => new FakeVision(ConfidentResult(placement, 'b')),
            engineFactory: () => throw new InvalidOperationException("engine should not run"),
            captureRegion: _ => TestFrame());

        var result = analyzer.Analyze(PlayerColor.Black);

        Assert.True(result.Ok);
        Assert.Empty(result.Moves);
        Assert.Equal(message, result.Message);
        Assert.Equal($"{placement} b - - 0 1", result.Fen);
    }

    [Fact]
    public void Static_board_analysis_rejects_low_confidence_before_engine_call()
    {
        var engine = new FakeEngine(_ => ["g1f3"]);
        var analyzer = new BoardSnapshotAnalyzer(
            TestConfig(),
            visionFactory: () => new FakeVision(BuildResult(MidGame, 'w', confidence: 0.10)),
            engineFactory: () => engine,
            captureRegion: _ => TestFrame());

        var result = analyzer.Analyze(PlayerColor.White);

        Assert.False(result.Ok);
        Assert.Contains("confidence", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, engine.Calls);
        Assert.False(engine.Disposed);
    }

    [Fact]
    public void Static_board_analysis_rejects_empty_region_before_capture()
    {
        var analyzer = new BoardSnapshotAnalyzer(
            new AppConfig { BoardRegion = new BoardRegion(0, 0, 0, 0) },
            visionFactory: () => throw new InvalidOperationException("vision should not run"),
            engineFactory: () => throw new InvalidOperationException("engine should not run"),
            captureRegion: _ => throw new InvalidOperationException("capture should not run"));

        var result = analyzer.Analyze(PlayerColor.White);

        Assert.False(result.Ok);
        Assert.Contains("Board region", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static AppConfig TestConfig() => new()
    {
        BoardRegion = new BoardRegion(0, 0, 64, 64),
        BoardOrientation = BoardOrientation.WhiteBottom,
        PlayerColor = PlayerColor.White,
        InitialSideToMove = PlayerColor.White,
    };

    private static Mat TestFrame() => new(8, 8, MatType.CV_8UC3, Scalar.All(0));

    private static VisionResult ConfidentResult(string placement, char side) =>
        BuildResult(placement, side, confidence: 0.99);

    private static VisionResult BuildResult(string placement, char side, double confidence) =>
        new(
            GameLogic.BuildFen(placement, side, "KQkq"),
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

    private sealed class FakeVision(VisionResult result) : IVisionAnalyzer
    {
        public VisionResult ImageToResult(Mat boardImage, char activeColor) => result;

        public void Dispose()
        {
        }
    }

    private sealed class FakeEngine(Func<string, IReadOnlyList<string>> moves) : IEngineClient
    {
        public int Calls { get; private set; }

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
            return moves(fen).Select(m => new EngineLine(m, 32, null, 10, [m])).ToArray();
        }

        public void Dispose() => Disposed = true;
    }
}
