using ChessTrainer.Core.Capture;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Config;
using VisionEngine = ChessTrainer.Core.Vision.Vision;
using CalibrationService = ChessTrainer.Core.Calibration.Calibration;

namespace ChessTrainer.Core.Debug;

public sealed record BoardAccuracy(string File, bool Accepted, IReadOnlyList<string> Errors)
{
    public bool Exact => Accepted && Errors.Count == 0;
}

public static class VisionBenchmark
{
    // Each directory holds one piece set. None of the scored boards are used for calibration.
    public static IReadOnlyList<BoardAccuracy> Evaluate(string directory)
    {
        string root = Path.GetFullPath(directory);
        using var start = ImageIo.Read(Path.Combine(root, "start.png"))
            ?? throw new InvalidDataException("Missing or unreadable start.png");
        var temp = Directory.CreateTempSubdirectory("ChessTrainer-Benchmark-");
        try
        {
            CalibrationService.ExtractTemplates(start, BoardOrientation.WhiteBottom, temp.FullName);
            var quality = CalibrationService.ValidateStagedCalibration(start, new AppConfig(), temp.FullName);
            if (!quality.Ok)
                throw new InvalidDataException(quality.Message);

            var scores = new List<BoardAccuracy>();
            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "start.png" };
            foreach (string line in File.ReadLines(Path.Combine(root, "positions.tsv")))
            {
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#'))
                    continue;
                string[] fields = line.Split('\t');
                if (fields.Length != 3 || fields[0] != Path.GetFileName(fields[0])
                    || !fields[0].EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                    || !files.Add(fields[0])
                    || !Enum.TryParse<BoardOrientation>(fields[1], out var orientation)
                    || !Enum.IsDefined(orientation) || !VisionEngine.PlacementIsPlausible(fields[2]))
                    throw new InvalidDataException($"Invalid or duplicate benchmark row: {line}");

                var expected = GameLogic.PlacementToSquares(fields[2]);
                using var image = ImageIo.Read(Path.Combine(root, fields[0]))
                    ?? throw new InvalidDataException($"Cannot read {fields[0]}");
                var defaults = new AppConfig();
                var observed = VisionEvaluator.EvaluateImage(image, temp.FullName, orientation,
                    defaults.VisionMinConfidence, defaults.VisionMaxLowConfidenceSquares);
                var actual = GameLogic.PlacementToSquares(observed.Placement);
                var errors = expected.Where(pair => actual[pair.Key] != pair.Value)
                    .Select(pair => $"{pair.Key} {pair.Value ?? '.'}->{actual[pair.Key] ?? '.'}").ToArray();
                scores.Add(new BoardAccuracy(fields[0], observed.PassesGate, errors));
            }

            return scores.Count > 0 ? scores : throw new InvalidDataException("No labeled boards.");
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }
}
