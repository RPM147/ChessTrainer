using System.IO.Compression;
using ChessTrainer.Core.Capture;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Config;
using ChessTrainer.Core.Vision;
using OpenCvSharp;
using VisionEngine = ChessTrainer.Core.Vision.Vision;

namespace ChessTrainer.Core.Calibration;

public sealed record CalibrationQualityResult(
    bool Ok,
    string Message,
    double Confidence,
    IReadOnlyList<string> LowConfidenceSquares,
    IReadOnlyList<string> Issues);

public sealed record CalibrationResult(
    string Status,
    AppConfig? Config,
    CalibrationQualityResult Quality,
    string Message);

/// <summary>
/// Manual calibration: extract piece templates from a captured start-position
/// board, then save config + templates only after a quality gate passes, rolling
/// back on failure so a bad calibration never corrupts a working setup
/// (GUIDE Phase 10, Lesson 8).
/// </summary>
public static class Calibration
{
    // Must match Vision.CropCell so templates align with how Vision reads cells.
    private const double CenterCropRatio = 0.15;

    public static void ExtractTemplates(Mat boardImage, BoardOrientation orientation, string templatesDir)
    {
        ArgumentNullException.ThrowIfNull(boardImage);
        if (boardImage.Empty())
            throw new ArgumentException("Board image is empty.", nameof(boardImage));
        ArgumentException.ThrowIfNullOrWhiteSpace(templatesDir);

        Directory.CreateDirectory(templatesDir);
        DeleteExistingTemplateFiles(templatesDir);

        var writtenCounts = new Dictionary<char, int>();
        var startSquares = GameLogic.PlacementToSquares(GameLogic.StartPlacement);
        for (int standardRow = 0; standardRow < 8; standardRow++)
        {
            for (int standardCol = 0; standardCol < 8; standardCol++)
            {
                string square = $"{(char)('a' + standardCol)}{8 - standardRow}";
                char? piece = startSquares[square];
                if (piece is null)
                    continue;

                int physicalRow = orientation == BoardOrientation.WhiteBottom ? standardRow : 7 - standardRow;
                int physicalCol = orientation == BoardOrientation.WhiteBottom ? standardCol : 7 - standardCol;
                int count = writtenCounts.GetValueOrDefault(piece.Value);
                writtenCounts[piece.Value] = count + 1;

                using Mat cell = CropCell(boardImage, physicalRow, physicalCol);
                string templateName = VisionEngine.PIECES[piece.Value];
                string fileName = count == 0
                    ? templateName + ".png"
                    : $"{templateName}_{count + 1:00}.png";
                ImageIo.Write(Path.Combine(templatesDir, fileName), cell);
            }
        }
    }

    public static CalibrationQualityResult ValidateStagedCalibration(
        Mat boardImage,
        AppConfig config,
        string templatesDir)
    {
        ArgumentNullException.ThrowIfNull(boardImage);
        ArgumentNullException.ThrowIfNull(config);

        VisionResult result;
        try
        {
            using var vision = new VisionEngine(config, templatesDir);
            result = vision.ImageToResult(boardImage, 'w');
        }
        catch (Exception ex)
        {
            return new CalibrationQualityResult(
                false,
                $"Vision validation failed: {ex.Message}",
                0.0,
                [],
                [ex.Message]);
        }

        var issues = new List<string>();
        if (!VisionEngine.ResultIsConfident(result, config.VisionMinConfidence, config.VisionMaxLowConfidenceSquares))
        {
            issues.Add(
                $"low confidence ({result.Confidence:0.00}, low squares={result.LowConfidenceSquares.Count})");
        }

        issues.AddRange(StartingPositionIssues(result.BoardArray));

        if (issues.Count > 0)
        {
            return new CalibrationQualityResult(
                false,
                "Calibration quality check failed: " + string.Join("; ", issues),
                result.Confidence,
                result.LowConfidenceSquares,
                issues);
        }

        return new CalibrationQualityResult(
            true,
            $"Calibration quality check passed ({result.Confidence:0.00}).",
            result.Confidence,
            result.LowConfidenceSquares,
            []);
    }

    public static AppConfig BuildCalibrationConfig(
        BoardRegion region,
        BoardOrientation orientation,
        PlayerColor player,
        AppConfig? settings = null)
    {
        ArgumentNullException.ThrowIfNull(region);

        AppConfig existing = settings ?? ConfigStore.Load();

        return ConfigStore.Normalize(existing with
        {
            BoardRegion = region,
            BoardOrientation = orientation,
            PlayerColor = player,
        });
    }

    public static CalibrationResult SaveValidatedCalibration(
        Mat boardImage,
        BoardRegion region,
        BoardOrientation orientation,
        PlayerColor player,
        string? targetTemplatesDir = null,
        string? configPath = null,
        AppConfig? settings = null)
    {
        ArgumentNullException.ThrowIfNull(boardImage);
        ArgumentNullException.ThrowIfNull(region);

        string targetConfig = configPath ?? ConfigStore.ConfigPath;
        AppConfig config = BuildCalibrationConfig(region, orientation, player, settings ?? ConfigStore.Load(targetConfig));
        string targetTemplates = targetTemplatesDir ?? PieceProfiles.Templates(config.PieceProfile,
            Path.GetDirectoryName(Path.GetFullPath(targetConfig)));
        targetTemplates = Path.TrimEndingDirectorySeparator(Path.GetFullPath(targetTemplates));

        // Keep staging on the destination volume so directory renames never cross drives.
        string parent = Path.GetDirectoryName(targetTemplates)!;
        string staging = Path.Combine(parent, $".calibration-new-{Guid.NewGuid():N}");
        try
        {
            string stagedTemplates = Path.Combine(staging, "templates");
            ExtractTemplates(boardImage, orientation, stagedTemplates);

            CalibrationQualityResult quality = ValidateStagedCalibration(boardImage, config, stagedTemplates);
            if (!quality.Ok)
                return new CalibrationResult("quality_failed", null, quality, quality.Message);

            CommitStaged(config, stagedTemplates, targetTemplates, targetConfig);
            return new CalibrationResult("saved", config, quality, quality.Message);
        }
        finally
        {
            TryDeleteDirectory(staging);
        }
    }

    private static void CommitStaged(
        AppConfig config,
        string stagedTemplates,
        string targetTemplates,
        string targetConfig)
    {
        string parent = Path.GetDirectoryName(targetTemplates)!;
        string previous = Path.Combine(parent, $".templates-backup-{Guid.NewGuid():N}");
        bool hadTemplates = Directory.Exists(targetTemplates);
        if (hadTemplates)
        {
            // Finish the backup before touching the working set. A failed backup
            // must leave both the active directory and the previous archive alone.
            string archive = Path.Combine(Path.GetDirectoryName(stagedTemplates)!, "calibration-backup.zip");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            {
                if (File.Exists(targetConfig))
                    zip.CreateEntryFromFile(targetConfig, "config.json");
                foreach (string file in Directory.EnumerateFiles(targetTemplates))
                    zip.CreateEntryFromFile(file, "templates/" + Path.GetFileName(file));
            }
            File.Move(archive, Path.Combine(parent, "calibration-backup.zip"), overwrite: true);
            Directory.Move(targetTemplates, previous);
        }

        bool installed = false;
        try
        {
            Directory.Move(stagedTemplates, targetTemplates);
            installed = true;
            ConfigStore.Save(config, targetConfig);
        }
        catch
        {
            // Save replaces config atomically. Roll back only renames we completed.
            // If rollback itself fails, leave the previous directory for recovery.
            if (installed)
                Directory.Move(targetTemplates, stagedTemplates);
            if (hadTemplates)
                Directory.Move(previous, targetTemplates);
            throw;
        }

        if (hadTemplates)
            TryDeleteDirectory(previous);
    }

    private static IReadOnlyList<string> StartingPositionIssues(char?[][] board)
    {
        var flat = board
            .SelectMany(row => row)
            .Where(piece => piece is not null)
            .Select(piece => piece!.Value)
            .ToList();

        var issues = new List<string>();
        if (!flat.Contains('K'))
            issues.Add("white king not detected");
        if (!flat.Contains('k'))
            issues.Add("black king not detected");
        if (flat.Count < 28)
            issues.Add($"too few pieces detected ({flat.Count}/32)");

        int backRank8 = CountPieces(board[0]);
        int backRank1 = CountPieces(board[7]);
        int pawnRank7 = CountPieces(board[1]);
        int pawnRank2 = CountPieces(board[6]);

        if (Math.Min(backRank8, backRank1) < 6)
            issues.Add($"back-rank density too low ({backRank8},{backRank1})");
        if (Math.Min(pawnRank7, pawnRank2) < 6)
            issues.Add($"pawn-rank density too low ({pawnRank7},{pawnRank2})");

        return issues;
    }

    private static int CountPieces(char?[] row) => row.Count(piece => piece is not null);

    private static Mat CropCell(Mat boardImage, int row, int col)
    {
        int x0 = (int)Math.Round(col * boardImage.Width / 8.0);
        int x1 = (int)Math.Round((col + 1) * boardImage.Width / 8.0);
        int y0 = (int)Math.Round(row * boardImage.Height / 8.0);
        int y1 = (int)Math.Round((row + 1) * boardImage.Height / 8.0);

        int width = Math.Max(1, x1 - x0);
        int height = Math.Max(1, y1 - y0);
        int marginX = Math.Max(0, Math.Min(width / 2 - 1, (int)Math.Round(width * CenterCropRatio)));
        int marginY = Math.Max(0, Math.Min(height / 2 - 1, (int)Math.Round(height * CenterCropRatio)));

        var rect = new Rect(x0 + marginX, y0 + marginY, width - marginX * 2, height - marginY * 2);
        return new Mat(boardImage, rect).Clone();
    }

    private static void DeleteExistingTemplateFiles(string templatesDir)
    {
        foreach (string name in VisionEngine.PIECES.Values)
        {
            foreach (string extension in new[] { ".png", ".jpg", ".jpeg", ".bmp" })
            {
                foreach (string path in Directory.EnumerateFiles(templatesDir, name + "*" + extension))
                    File.Delete(path);
            }
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Best-effort cleanup of temp staging/backup folders.
        }
    }
}
