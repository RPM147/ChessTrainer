using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Config;
using ChessTrainer.Core.Vision;
using OpenCvSharp;
using VisionEngine = ChessTrainer.Core.Vision.Vision;

namespace ChessTrainer.Core.Calibration;

internal sealed record LocatedBoard(BoardRegion Region, VisionResult Reading, BoardOrientation? DetectedOrientation, char Side);

internal static class BoardRelocator
{
    public static Mat? Capture(AppConfig config, Func<BoardRegion, Mat> captureRegion)
    {
        try { return captureRegion(config.BoardRegion); }
        catch (System.ComponentModel.Win32Exception) when (config.AutoLocateBoard)
        {
            // A display change can make the old screen coordinates unreadable.
            return null;
        }
    }

    public static LocatedBoard Read(Mat crop, BoardRegion region, AppConfig config, IVisionAnalyzer vision, char side)
    {
        var detected = config.AutoDetectSide ? BoardOrientationReader.Read(crop) : null;
        if (detected is { } orientation)
            side = ConfigHelpers.ColorToSide(orientation.BottomColor());
        var reading = vision.ImageToResult(crop, side, detected ?? config.BoardOrientation);
        return new LocatedBoard(region, reading, detected, side);
    }

    // A desktop scan is only a proposal. The caller must confirm it with a fresh region capture.
    public static LocatedBoard? Find(AppConfig config, IVisionAnalyzer vision, char side,
        Func<(Mat Image, int Left, int Top)> captureScreen, GameState? state = null,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var (image, left, top) = captureScreen();
        using var screen = image;
        LocatedBoard? found = null;
        foreach (var candidate in BoardDetector.DetectCandidates(screen, nestedContours: true))
        {
            token.ThrowIfCancellationRequested();
            if (candidate.Confidence < BoardDetector.DefaultMinConfidence)
                break;
            var region = new BoardRegion(left + candidate.Left, top + candidate.Top, candidate.Width, candidate.Height);
            if (region == config.BoardRegion)
                continue;

            using var crop = BoardDetector.CropCandidate(screen, candidate);
            var board = Read(crop, region, config, vision, side);
            var reading = board.Reading;
            if (!Reliable(config, reading))
                continue;

            if (state?.LastPlacement is { } previous)
            {
                if (reading.Placement != previous &&
                    GameLogic.InferSideToMove(previous, reading.Placement, state.EnPassant, state.CastlingRights)
                        != (side == 'w' ? 'b' : 'w'))
                    continue;
            }
            else if (!GameLogic.IsValidPosition(GameLogic.BuildFen(reading.Placement, board.Side, "-")))
                continue;

            if (found is not null)
                return null; // Two plausible boards. Let the user select one.
            found = board;
        }
        return found;
    }

    public static LocatedBoard? Confirm(LocatedBoard candidate, AppConfig config, IVisionAnalyzer vision,
        char side, Func<BoardRegion, Mat> captureRegion)
    {
        using var crop = captureRegion(candidate.Region);
        var board = Read(crop, candidate.Region, config, vision, side);
        return Reliable(config, board.Reading) && board.Reading.Placement == candidate.Reading.Placement
            && board.Reading.ProfileName == candidate.Reading.ProfileName ? board : null;
    }

    private static bool Reliable(AppConfig config, VisionResult reading) =>
        VisionEngine.ResultIsConfident(reading, config.VisionMinConfidence, 0);
}
