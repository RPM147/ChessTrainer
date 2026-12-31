using ChessTrainer.Core.Capture;
using ChessTrainer.Core.Config;
using ChessTrainer.Core.Vision;
using OpenCvSharp;
using VisionEngine = ChessTrainer.Core.Vision.Vision;

namespace ChessTrainer.Core.Debug;

public sealed record SampleEvaluation(
    string? SamplePath,
    double Confidence,
    IReadOnlyList<string> LowConfidenceSquares,
    int LowSquareCount,
    bool PassesGate,
    string Placement,
    string Fen);

public sealed record ThresholdSweepResult(
    double MinConfidence,
    int MaxLowConfidenceSquares,
    int PassCount,
    int TotalCount);

public static class VisionEvaluator
{
    public static SampleEvaluation EvaluateImage(
        Mat boardImage,
        string templatesDir,
        BoardOrientation orientation,
        double minConfidence,
        int maxLowConfidenceSquares)
    {
        ArgumentNullException.ThrowIfNull(boardImage);
        ArgumentException.ThrowIfNullOrWhiteSpace(templatesDir);
        if (boardImage.Empty())
            throw new ArgumentException("Board image is empty.", nameof(boardImage));

        var config = ConfigStore.Normalize(new AppConfig
        {
            BoardOrientation = orientation,
            VisionMinConfidence = minConfidence,
            VisionMaxLowConfidenceSquares = maxLowConfidenceSquares,
        });

        using var vision = new VisionEngine(config, templatesDir);
        VisionResult result = vision.ImageToResult(boardImage, activeColor: 'w');
        return ToEvaluation(
            samplePath: null,
            result,
            config.VisionMinConfidence,
            config.VisionMaxLowConfidenceSquares);
    }

    public static IReadOnlyList<SampleEvaluation> EvaluateDirectory(
        string debugDir,
        string templatesDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(debugDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(templatesDir);

        if (!Directory.Exists(debugDir))
            return [];

        var evaluations = new List<SampleEvaluation>();
        foreach (string boardPath in Directory.EnumerateFiles(debugDir, "board.png", SearchOption.AllDirectories).Order())
        {
            string sampleDir = Path.GetDirectoryName(boardPath) ?? debugDir;
            string reportPath = Path.Combine(sampleDir, "report.json");
            DebugSampleReport? report = DebugSampleWriter.TryReadReport(reportPath);
            AppConfig defaults = ConfigStore.Normalize(new AppConfig());

            using Mat? board = ImageIo.Read(boardPath);
            if (board is null)
                throw new InvalidDataException($"Debug sample board image could not be decoded: {boardPath}");

            var evaluation = EvaluateImage(
                board,
                templatesDir,
                report?.BoardOrientation ?? defaults.BoardOrientation,
                report?.VisionMinConfidence ?? defaults.VisionMinConfidence,
                report?.VisionMaxLowConfidenceSquares ?? defaults.VisionMaxLowConfidenceSquares);

            evaluations.Add(evaluation with { SamplePath = sampleDir });
        }

        return evaluations;
    }

    public static IReadOnlyList<ThresholdSweepResult> SweepThresholds(
        IReadOnlyList<SampleEvaluation> evaluations,
        IEnumerable<double> confidenceValues,
        IEnumerable<int> maxLowValues)
    {
        ArgumentNullException.ThrowIfNull(evaluations);
        ArgumentNullException.ThrowIfNull(confidenceValues);
        ArgumentNullException.ThrowIfNull(maxLowValues);

        var confidenceList = confidenceValues.Select(NormalizeConfidence).Distinct().Order().ToArray();
        var maxLowList = maxLowValues.Select(value => Math.Clamp(value, 0, 64)).Distinct().Order().ToArray();
        var results = new List<ThresholdSweepResult>(confidenceList.Length * maxLowList.Length);
        var plausible = evaluations.Where(e => VisionEngine.PlacementIsPlausible(e.Placement)).ToArray();

        foreach (double minConfidence in confidenceList)
        {
            foreach (int maxLow in maxLowList)
            {
                int passCount = plausible.Count(evaluation =>
                    evaluation.Confidence >= minConfidence
                    && evaluation.LowSquareCount <= maxLow);
                results.Add(new ThresholdSweepResult(minConfidence, maxLow, passCount, evaluations.Count));
            }
        }

        return results;
    }

    private static SampleEvaluation ToEvaluation(
        string? samplePath,
        VisionResult result,
        double minConfidence,
        int maxLowConfidenceSquares)
    {
        var lowSquares = result.LowConfidenceSquares.ToArray();
        return new SampleEvaluation(
            samplePath,
            result.Confidence,
            lowSquares,
            lowSquares.Length,
            VisionEngine.ResultIsConfident(result, minConfidence, maxLowConfidenceSquares),
            result.Placement,
            result.Fen);
    }

    private static double NormalizeConfidence(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            return 0.0;

        return Math.Clamp(value, 0.0, 1.0);
    }
}
