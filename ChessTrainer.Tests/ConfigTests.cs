using ChessTrainer.Core.Config;

namespace ChessTrainer.Tests;

public class ConfigTests
{
    [Fact]
    public void Appearance_and_advanced_settings_round_trip_and_legacy_profiles_load()
    {
        string path = NewConfigPath();
        File.WriteAllText(path, "{}");
        var legacy = ConfigStore.Load(path);
        Assert.Equal(AppConfig.DefaultLanguage, legacy.Language);
        Assert.Equal(UiTheme.Light, legacy.Theme);
        Assert.False(legacy.CompactMode);
        Assert.False(legacy.AlwaysOnTop);
        Assert.False(legacy.AutoDetectSide);
        var customized = legacy with
        {
            AutoDetectSide = true, Theme = UiTheme.Dark, Language = UiLanguage.Turkish, CompactMode = true, AlwaysOnTop = true,
            EngineThreads = 1, EngineHashMb = 256, HotkeyHint = "Shift+F2",
            HotkeyHide = "", VisionMinConfidence = 0.65, VisionMaxLowConfidenceSquares = 1
        };
        ConfigStore.Save(customized, path);
        Assert.Equal(customized, ConfigStore.Load(path));
        Assert.Equal(legacy, ConfigStore.Normalize(legacy with { Theme = (UiTheme)99, Language = (UiLanguage)99 }));
    }

    [Theory]
    [InlineData("Ctrl+F1", "ctrl+f1", false)]
    [InlineData("Alt+Ctrl+A", "CTRL+ALT+a", false)]
    [InlineData("F25", "", false)]
    [InlineData("F1", "Shift+F1", true)]
    [InlineData("", " ", true)]
    public void Settings_reject_invalid_or_duplicate_shortcuts(string a, string b, bool valid) =>
        Assert.Equal(valid, Hotkey.ValidSet(a, b));

    [Fact]
    public void Normalize_applies_defaults_when_fields_are_missing()
    {
        string path = NewConfigPath();
        File.WriteAllText(path, "{}");

        var config = ConfigStore.Load(path);

        Assert.Equal(new BoardRegion(0, 0, 0, 0), config.BoardRegion);
        Assert.Equal(BoardOrientation.WhiteBottom, config.BoardOrientation);
        Assert.Equal(PlayerColor.White, config.PlayerColor);
        Assert.Equal(PlayerColor.White, config.InitialSideToMove);
        Assert.Equal(HintMode.StepByStep, config.HintMode);
        Assert.Equal("Ctrl+F6", config.HotkeyBetterMove);
        Assert.Equal(("Ctrl+F7", "Ctrl+F8", "Ctrl+F9"), (config.HotkeyHint, config.HotkeyHide, config.HotkeyStartStop));
        Assert.Equal(0.55, config.VisionMinConfidence);
        Assert.Equal(2, config.VisionMaxLowConfidenceSquares);
        Assert.False(config.DebugSaveFailedScreenshots);
        Assert.False(config.EngineLimitStrength);
        Assert.Equal(AppConfig.DefaultEngineElo, config.EngineElo);
    }

    [Fact]
    public void Training_settings_round_trip_and_normalize_invalid_values()
    {
        string path = NewConfigPath();
        var config = new AppConfig
        {
            HintMode = HintMode.Arrows, HotkeyHint = "F5", HotkeyHide = "", HotkeyStartStop = "Shift+X",
            HotkeyBetterMove = "Shift+Z",
        };
        ConfigStore.Save(config, path);
        Assert.Contains("\"HintMode\": \"Arrows\"", File.ReadAllText(path));
        Assert.Equal(config, ConfigStore.Load(path));

        var normalized = ConfigStore.Normalize(config with { HintMode = (HintMode)42, HotkeyHint = "Esc" });
        Assert.Equal(HintMode.StepByStep, normalized.HintMode);
        Assert.Equal("Ctrl+F7", normalized.HotkeyHint);
    }

    [Fact]
    public void Save_load_preserves_player_color_and_orientation_independently()
    {
        string path = NewConfigPath();
        var config = new AppConfig
        {
            BoardRegion = new BoardRegion(10, 20, 640, 640),
            BoardOrientation = BoardOrientation.WhiteBottom,
            PlayerColor = PlayerColor.Black,
            InitialSideToMove = PlayerColor.Black,
            VisionMinConfidence = 0.72,
            VisionMaxLowConfidenceSquares = 4,
            DebugSaveFailedScreenshots = true,
            EngineLimitStrength = true,
            EngineElo = 1800,
        };

        ConfigStore.Save(config, path);
        var loaded = ConfigStore.Load(path);

        Assert.Equal(config.BoardRegion, loaded.BoardRegion);
        Assert.Equal(BoardOrientation.WhiteBottom, loaded.BoardOrientation);
        Assert.Equal(PlayerColor.Black, loaded.PlayerColor);
        Assert.Equal(PlayerColor.Black, loaded.InitialSideToMove);
        Assert.Equal(0.72, loaded.VisionMinConfidence);
        Assert.Equal(4, loaded.VisionMaxLowConfidenceSquares);
        Assert.True(loaded.DebugSaveFailedScreenshots);
        Assert.True(loaded.EngineLimitStrength);
        Assert.Equal(1800, loaded.EngineElo);
    }

    [Fact]
    public void Load_maps_legacy_is_white_bottom_when_orientation_is_missing()
    {
        string path = NewConfigPath();
        File.WriteAllText(path, """
        {
          "IsWhiteBottom": false,
          "PlayerColor": "White"
        }
        """);

        var config = ConfigStore.Load(path);

        Assert.Equal(BoardOrientation.BlackBottom, config.BoardOrientation);
        Assert.Equal(PlayerColor.White, config.PlayerColor);
    }

    [Fact]
    public void Normalize_clamps_thresholds_to_sane_ranges()
    {
        var config = ConfigStore.Normalize(new AppConfig
        {
            BoardRegion = new BoardRegion(-100, -50, -1, -2),
            VisionMinConfidence = 1.5,
            VisionMaxLowConfidenceSquares = 100,
            EngineElo = 4000,
        });

        Assert.Equal(new BoardRegion(-100, -50, 0, 0), config.BoardRegion);
        Assert.Equal(1.0, config.VisionMinConfidence);
        Assert.Equal(64, config.VisionMaxLowConfidenceSquares);
        Assert.Equal(AppConfig.MaxEngineElo, config.EngineElo);
    }

    [Fact]
    public void Normalize_clamps_engine_elo_to_stockfish_supported_range()
    {
        var low = ConfigStore.Normalize(new AppConfig { EngineElo = 1 });
        var high = ConfigStore.Normalize(new AppConfig { EngineElo = 9999 });

        Assert.Equal(AppConfig.MinEngineElo, low.EngineElo);
        Assert.Equal(AppConfig.MaxEngineElo, high.EngineElo);
    }

    [Fact]
    public void Helpers_return_orientation_and_side_values()
    {
        var config = new AppConfig
        {
            BoardOrientation = BoardOrientation.WhiteBottom,
        };

        Assert.True(ConfigHelpers.OrientationIsWhiteBottom(config));
        Assert.Equal('w', ConfigHelpers.ColorToSide(PlayerColor.White));
        Assert.Equal('b', ConfigHelpers.ColorToSide(PlayerColor.Black));
    }

    [Fact]
    public void Load_falls_back_to_defaults_and_quarantines_corrupt_json()
    {
        string path = NewConfigPath();
        File.WriteAllText(path, "{ this is not valid json");

        var config = ConfigStore.Load(path);

        Assert.Equal(BoardOrientation.WhiteBottom, config.BoardOrientation);
        Assert.Equal(PlayerColor.White, config.PlayerColor);
        Assert.False(File.Exists(path));
        Assert.True(File.Exists(path + ".bak"));
        Assert.Equal("{ this is not valid json", File.ReadAllText(path + ".bak"));
    }

    [Fact]
    public void Null_document_is_quarantined_instead_of_crashing_startup()
    {
        string path = NewConfigPath();
        File.WriteAllText(path, "null");

        Assert.Equal(new AppConfig(), ConfigStore.Load(path));
        Assert.Equal("null", File.ReadAllText(path + ".bak"));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Blocked_replacement_leaves_config_intact_and_cleans_up_temp_file()
    {
        string path = NewConfigPath();
        File.WriteAllText(path, "{}");
        // Allow writes to the file, but deny renaming over it on Windows.
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            var error = Record.Exception(() => ConfigStore.Save(new AppConfig { EngineMoveTimeMs = 925 }, path));
            Assert.True(error is IOException or UnauthorizedAccessException);
        }
        Assert.Equal("{}", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
        ConfigStore.Save(new AppConfig { EngineMoveTimeMs = 925 }, path);
        Assert.Equal(925, ConfigStore.Load(path).EngineMoveTimeMs);
    }

    [Fact]
    public void Load_falls_back_to_defaults_when_json_has_wrong_value_types()
    {
        string path = NewConfigPath();
        File.WriteAllText(path, """
        {
          "EngineElo": "not-a-number"
        }
        """);

        var config = ConfigStore.Load(path);

        Assert.Equal(AppConfig.DefaultEngineElo, config.EngineElo);
        Assert.True(File.Exists(path + ".bak"));
    }

    [Fact]
    public void Old_config_gets_engine_defaults_and_new_settings_round_trip()
    {
        string path = NewConfigPath();
        File.WriteAllText(path, """{"EngineElo": 1500}""");
        var config = ConfigStore.Load(path);
        Assert.Equal(1500, config.EngineElo);
        Assert.Equal(300, config.EngineMoveTimeMs);
        Assert.Equal(0, config.EngineThreads);
        Assert.Equal(128, config.EngineHashMb);
        var options = Core.Engine.EngineOptions.FromConfig(config);
        Assert.Equal(Math.Clamp(Environment.ProcessorCount / 4, 1, 4), options.Threads);

        var custom = config with { EngineMoveTimeMs = 540, EngineThreads = 1, EngineHashMb = 512 };
        ConfigStore.Save(custom, path);
        Assert.Equal(custom, ConfigStore.Load(path));
        Assert.Equal(1, Core.Engine.EngineOptions.FromConfig(custom).Threads);
        Assert.Equal(512, Core.Engine.EngineOptions.FromConfig(custom).HashMb);
    }

    [Fact]
    public void Normalize_clamps_engine_resources_and_think_time()
    {
        static AppConfig Clamp(int value) => ConfigStore.Normalize(new AppConfig
        {
            EngineMoveTimeMs = value, EngineThreads = value, EngineHashMb = value,
        });
        var low = Clamp(-1);
        var high = Clamp(int.MaxValue);
        Assert.Equal((50, 0, 16), (low.EngineMoveTimeMs, low.EngineThreads, low.EngineHashMb));
        Assert.Equal((60000, Environment.ProcessorCount, 4096),
            (high.EngineMoveTimeMs, high.EngineThreads, high.EngineHashMb));
    }

    private static string NewConfigPath()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ChessTrainer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "config.json");
    }
}
