using ChessTrainer.Core.Config;
using OpenCvSharp;

namespace ChessTrainer.Core.Vision;

/// <summary>
/// The vision surface the analysis loop depends on. Extracted so the loop can be
/// unit-tested with scripted results instead of template matching
/// (FIX Phase 4.1).
/// </summary>
public interface IVisionAnalyzer : IDisposable
{
    // Includes all profiles tried on the most recent frame.
    int? LastClassifiedSquares => null;

    VisionResult ImageToResult(Mat boardImage, char activeColor);

    VisionResult ImageToResult(Mat boardImage, char activeColor, BoardOrientation orientation) =>
        ImageToResult(boardImage, activeColor);
}
