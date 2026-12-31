using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChessTrainer.Core.Config;

public static class ConfigStore
{
    private const double DefaultVisionMinConfidence = 0.55;
    private const int DefaultVisionMaxLowConfidenceSquares = 2;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        WriteIndented = true,
    };

    static ConfigStore()
    {
        JsonOptions.Converters.Add(new JsonStringEnumConverter());
    }

    public static string AppDir { get; } = Path.GetFullPath(AppContext.BaseDirectory);

    public static string ConfigPath { get; } = Path.Combine(AppDir, "config.json");

    public static string TemplatesDir { get; } = Path.Combine(AppDir, "templates");

    public static string DebugDir { get; } = Path.Combine(AppDir, "debug");

    public static AppConfig Load(string? path = null)
    {
        string target = ResolveConfigPath(path);
        if (!File.Exists(target))
            return Normalize(new AppConfig());

        try
        {
            string json = File.ReadAllText(target);
            if (string.IsNullOrWhiteSpace(json))
                return Normalize(new AppConfig());

            var config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions)
                ?? throw new JsonException("Expected a configuration object.");
            ApplyLegacyOrientation(json, config);
            return Normalize(config);
        }
        catch (JsonException)
        {
            // FIX Phase 1.2: a corrupt config must never block startup. Keep
            // the broken file for inspection and fall back to defaults.
            TryQuarantineCorruptConfig(target);
            return Normalize(new AppConfig());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Normalize(new AppConfig());
        }
    }

    private static void TryQuarantineCorruptConfig(string target)
    {
        try
        {
            File.Move(target, target + ".bak", overwrite: true);
        }
        catch
        {
            // If the corrupt file cannot be moved, defaults still apply.
        }
    }

    public static void Save(AppConfig config, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(config);

        string target = ResolveConfigPath(path);
        string directory = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(directory);
        string temp = Path.Combine(directory, $".config-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, Normalize(config), JsonOptions);
                stream.Flush(flushToDisk: true);
            }

            // Same-directory rename is the commit point. Nothing may throw after it.
            File.Move(temp, target, overwrite: true);
        }
        catch
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    public static AppConfig Normalize(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        return config with
        {
            PieceProfile = NormalizeProfile(config.PieceProfile),
            Theme = Enum.IsDefined(config.Theme) ? config.Theme : UiTheme.Light,
            Language = Enum.IsDefined(config.Language) ? config.Language : AppConfig.DefaultLanguage,
            HintMode = Enum.IsDefined(config.HintMode) ? config.HintMode : HintMode.StepByStep,
            HotkeyHint = Hotkey.Normalize(config.HotkeyHint, AppConfig.DefaultHotkeyHint),
            HotkeyHide = Hotkey.Normalize(config.HotkeyHide, AppConfig.DefaultHotkeyHide),
            HotkeyStartStop = Hotkey.Normalize(config.HotkeyStartStop, AppConfig.DefaultHotkeyStartStop),
            HotkeyBetterMove = Hotkey.Normalize(config.HotkeyBetterMove, AppConfig.DefaultHotkeyBetterMove),
            BoardRegion = NormalizeRegion(config.BoardRegion),
            BoardOrientation = Enum.IsDefined(config.BoardOrientation)
                ? config.BoardOrientation
                : BoardOrientation.WhiteBottom,
            PlayerColor = Enum.IsDefined(config.PlayerColor)
                ? config.PlayerColor
                : PlayerColor.White,
            InitialSideToMove = Enum.IsDefined(config.InitialSideToMove)
                ? config.InitialSideToMove
                : PlayerColor.White,
            VisionMinConfidence = NormalizeConfidence(config.VisionMinConfidence),
            VisionMaxLowConfidenceSquares = Math.Clamp(
                config.VisionMaxLowConfidenceSquares,
                0,
                64),
            EngineMoveTimeMs = Math.Clamp(config.EngineMoveTimeMs, 50, 60_000),
            EngineThreads = Math.Clamp(config.EngineThreads, 0, Environment.ProcessorCount),
            EngineHashMb = Math.Clamp(config.EngineHashMb, 16, 4096),
            EngineElo = Math.Clamp(config.EngineElo, AppConfig.MinEngineElo, AppConfig.MaxEngineElo),
        };
    }

    private static string NormalizeProfile(string name)
    {
        try { return Vision.PieceProfiles.Validate(name); }
        catch (ArgumentException) { return Vision.PieceProfiles.Default; }
    }

    private static string ResolveConfigPath(string? path) =>
        string.IsNullOrWhiteSpace(path)
            ? ConfigPath
            : Path.GetFullPath(path);

    private static BoardRegion NormalizeRegion(BoardRegion? region)
    {
        region ??= new BoardRegion(0, 0, 0, 0);
        return region with
        {
            Width = Math.Max(0, region.Width),
            Height = Math.Max(0, region.Height),
        };
    }

    private static double NormalizeConfidence(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            return DefaultVisionMinConfidence;

        return Math.Clamp(value, 0.0, 1.0);
    }

    private static void ApplyLegacyOrientation(string json, AppConfig config)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
        });

        var root = document.RootElement;
        if (HasProperty(root, nameof(AppConfig.BoardOrientation)))
            return;

        if (TryGetProperty(root, "IsWhiteBottom", out var legacy)
            && (legacy.ValueKind == JsonValueKind.True || legacy.ValueKind == JsonValueKind.False))
        {
            config.BoardOrientation = legacy.GetBoolean()
                ? BoardOrientation.WhiteBottom
                : BoardOrientation.BlackBottom;
        }
    }

    private static bool HasProperty(JsonElement element, string name) =>
        TryGetProperty(element, name, out _);

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }
}
