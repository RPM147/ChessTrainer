using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ChessTrainer.Core.Capture;
using ChessTrainer.Core.Config;
using ChessTrainer.Core.Vision;
using OpenCvSharp;

namespace ChessTrainer.Core.Debug;

public sealed record DebugSampleMetadata(
    IReadOnlyList<string>? ChangedSquares = null,
    char? SideToMove = null,
    string? StateStatus = null,
    bool? Synced = null,
    string? Reason = null,
    IReadOnlyDictionary<string, string?>? Extras = null);

public sealed record DebugSampleReport(
    string Status,
    DateTimeOffset TimestampUtc,
    string Fen,
    string Placement,
    double Confidence,
    IReadOnlyList<string> LowConfidenceSquares,
    IReadOnlyList<string> ChangedSquares,
    char? SideToMove,
    string? StateStatus,
    bool? Synced,
    string? Reason,
    BoardOrientation BoardOrientation,
    PlayerColor PlayerColor,
    BoardRegion BoardRegion,
    double VisionMinConfidence,
    int VisionMaxLowConfidenceSquares,
    IReadOnlyDictionary<string, string?> Extras);

public static class DebugSampleWriter
{
    /// <summary>
    /// Upper bound on sample directories kept under the debug root. Oldest
    /// samples are deleted first once the cap is exceeded (FIX Phase 3.2).
    /// </summary>
    internal const int MaxSampleDirectories = 300;

    internal static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    public static string Save(
        Mat boardImage,
        VisionResult result,
        AppConfig config,
        string status,
        DebugSampleMetadata? metadata = null,
        string? debugRoot = null)
    {
        ArgumentNullException.ThrowIfNull(boardImage);
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        if (boardImage.Empty())
            throw new ArgumentException("Board image is empty.", nameof(boardImage));

        metadata ??= new DebugSampleMetadata();
        var normalized = ConfigStore.Normalize(config);
        string safeStatus = SanitizeStatus(status);
        string root = string.IsNullOrWhiteSpace(debugRoot)
            ? ConfigStore.DebugDir
            : Path.GetFullPath(debugRoot);
        string uniqueSuffix = Guid.NewGuid().ToString("N")[..8];
        string sampleDir = Path.Combine(
            root,
            $"{safeStatus}-{DateTimeOffset.Now:yyyyMMdd-HHmmss-fff}-{uniqueSuffix}");

        Directory.CreateDirectory(sampleDir);

        ImageIo.Write(Path.Combine(sampleDir, "board.png"), boardImage);

        var report = new DebugSampleReport(
            status,
            DateTimeOffset.UtcNow,
            result.Fen,
            result.Placement,
            result.Confidence,
            result.LowConfidenceSquares.ToArray(),
            (metadata.ChangedSquares ?? []).ToArray(),
            metadata.SideToMove,
            metadata.StateStatus,
            metadata.Synced,
            metadata.Reason,
            normalized.BoardOrientation,
            normalized.PlayerColor,
            normalized.BoardRegion,
            normalized.VisionMinConfidence,
            normalized.VisionMaxLowConfidenceSquares,
            metadata.Extras is null
                ? new Dictionary<string, string?>()
                : new Dictionary<string, string?>(metadata.Extras));

        File.WriteAllText(
            Path.Combine(sampleDir, "report.json"),
            JsonSerializer.Serialize(report, JsonOptions));

        EnforceSampleQuota(root);
        return sampleDir;
    }

    private static void EnforceSampleQuota(string root)
    {
        // With debug saves enabled, failed frames would otherwise accumulate
        // forever (hundreds of MB per session); keep only the newest samples.
        try
        {
            var candidates = new DirectoryInfo(root)
                .EnumerateDirectories()
                .Where(directory => !directory.Attributes.HasFlag(FileAttributes.ReparsePoint)
                    && Regex.IsMatch(directory.Name, @"^[-\p{L}\p{Nd}]+-\d{8}-\d{6}-\d{3}-[0-9a-f]{8}$"))
                .OrderBy(directory => directory.CreationTimeUtc)
                .ThenBy(directory => directory.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (candidates.Length <= MaxSampleDirectories)
                return;

            var directories = candidates.Where(directory =>
                File.Exists(Path.Combine(directory.FullName, "report.json")) &&
                File.Exists(Path.Combine(directory.FullName, "board.png"))).ToArray();

            for (int index = 0; index < directories.Length - MaxSampleDirectories; index++)
            {
                try
                {
                    var directory = directories[index];
                    // A sample may have acquired user notes or subdirectories.
                    // Never recursively delete arbitrary content from the debug root.
                    File.Delete(Path.Combine(directory.FullName, "board.png"));
                    File.Delete(Path.Combine(directory.FullName, "report.json"));
                    directory.Delete();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // A locked sample stays for now; the next save retries.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Quota enforcement must never break sample writing.
        }
    }

    internal static DebugSampleReport? TryReadReport(string reportPath)
    {
        if (!File.Exists(reportPath))
            return null;

        string json = File.ReadAllText(reportPath);
        if (string.IsNullOrWhiteSpace(json))
            return null;

        return JsonSerializer.Deserialize<DebugSampleReport>(json, JsonOptions);
    }

    private static string SanitizeStatus(string status)
    {
        string safe = string.Concat(status.Select(ch => char.IsLetterOrDigit(ch) || ch == '-' ? ch : '-'));
        return string.IsNullOrWhiteSpace(safe) ? "sample" : safe;
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            WriteIndented = true,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
