using ChessTrainer.Core.Calibration;
using ChessTrainer.Core.Capture;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Config;
using ChessTrainer.Core.Engine;
using ChessTrainer.Core.Vision;
using OpenCvSharp;
using VisionEngine = ChessTrainer.Core.Vision.Vision;

namespace ChessTrainer.Core.Analysis;

public sealed record BoardSnapshotAnalysis(
    bool Ok,
    string Message,
    string? Fen,
    VisionResult? Vision,
    IReadOnlyList<EngineLine> Moves)
{
    public BoardRegion? RelocatedRegion { get; init; }
    public BoardOrientation? DetectedOrientation { get; init; }
}

/// <summary>
/// One-shot board analysis for static puzzle positions. Unlike AnalysisController,
/// this uses the detected puzzle side or the caller's selected turn.
/// </summary>
public sealed class BoardSnapshotAnalyzer
{
    private readonly AppConfig _config;
    private readonly Func<IVisionAnalyzer> _visionFactory;
    private readonly Func<IEngineClient> _engineFactory;
    private readonly Func<BoardRegion, Mat> _captureRegion;
    private readonly Func<(Mat Image, int Left, int Top)> _captureScreen;

    public BoardSnapshotAnalyzer(
        AppConfig config,
        Func<IVisionAnalyzer>? visionFactory = null,
        Func<IEngineClient>? engineFactory = null,
        Func<BoardRegion, Mat>? captureRegion = null,
        Func<(Mat Image, int Left, int Top)>? captureScreen = null)
    {
        ArgumentNullException.ThrowIfNull(config);

        _config = ConfigStore.Normalize(config);
        _visionFactory = visionFactory ?? (() => new ProfileVision(_config));
        _engineFactory = engineFactory ?? (() => new StockfishEngine(options: EngineOptions.FromConfig(_config)));
        _captureRegion = captureRegion ?? ScreenCapture.CaptureRegion;
        _captureScreen = captureScreen ?? ScreenCapture.CaptureFullScreen;
    }

    public BoardSnapshotAnalysis Analyze(
        PlayerColor sideToMove,
        int moveTimeMs = AnalysisController.DefaultEngineMoveTimeMs,
        int multiPv = AnalysisController.DefaultMultiPv)
    {
        if (_config.BoardRegion.Width <= 0 || _config.BoardRegion.Height <= 0)
        {
            return new BoardSnapshotAnalysis(
                false,
                "Board region must be positive before analyzing the current board.",
                null,
                null,
                []);
        }

        char side = ConfigHelpers.ColorToSide(sideToMove);
        using Mat? boardImage = BoardRelocator.Capture(_config, _captureRegion);
        using var vision = _visionFactory();
        var board = boardImage is null ? null : BoardRelocator.Read(boardImage, _config.BoardRegion, _config, vision, side);
        BoardRegion? relocated = null;
        bool Confident(VisionResult reading) => VisionEngine.ResultIsConfident(
            reading, _config.VisionMinConfidence, _config.VisionMaxLowConfidenceSquares);
        if (_config.AutoLocateBoard && (board is null || !Confident(board.Reading))
            && BoardRelocator.Find(_config, vision, side, _captureScreen) is { } candidate
            && BoardRelocator.Confirm(candidate, _config, vision, side, _captureRegion) is { } confirmed)
        {
            board = confirmed;
            relocated = candidate.Region;
        }

        if (board is null)
            return new BoardSnapshotAnalysis(false, "Cannot capture the board. Use Locate Board.", null, null, []);
        var result = board.Reading;
        if (!Confident(result))
        {
            return new BoardSnapshotAnalysis(
                false,
                VisionEngine.ResultSuggestsOtherPieceSet(result)
                    ? VisionEngine.OtherPieceSetMessage
                    : $"Board analysis rejected: confidence={result.Confidence:0.00}, low squares={result.LowConfidenceSquares.Count}.",
                result.Fen,
                result,
                []) { DetectedOrientation = board.DetectedOrientation };
        }

        string fen = BuildStaticBoardFen(result.Placement, board.Side);
        var status = GameLogic.GetPositionStatus(fen);
        if (status != PositionStatus.Playable)
        {
            var (terminal, message) = AnalysisText.EmptyResult(status);
            return new BoardSnapshotAnalysis(terminal, message, fen, result, [])
                { RelocatedRegion = relocated, DetectedOrientation = board.DetectedOrientation };
        }

        using var engine = _engineFactory();
        var moves = engine.GetRecommendedMoves(
                fen,
                Math.Max(1, moveTimeMs),
                Math.Clamp(multiPv, 1, 256))
            .ToArray();

        return new BoardSnapshotAnalysis(
            moves.Length > 0,
            moves.Length > 0 ? "Board analysis finished." : "Analysis unavailable",
            fen,
            result,
            moves)
            { RelocatedRegion = relocated, DetectedOrientation = board.DetectedOrientation };
    }

    private static string BuildStaticBoardFen(string placement, char sideToMove)
    {
        // Static puzzle screenshots do not encode move history. Claiming
        // castling or en-passant rights from pixels can create illegal puzzle
        // suggestions, so the one-shot analyzer uses conservative fields.
        return GameLogic.BuildFen(
            placement,
            sideToMove,
            castling: "-",
            enPassant: "-",
            halfmoveClock: 0,
            fullmoveNumber: 1);
    }
}
