namespace ChessTrainer.Core.Config;

public enum UiLanguage { English, Turkish }
public enum UiTheme { Light, Dark }

public enum BoardOrientation
{
    WhiteBottom,
    BlackBottom,
}

public enum HintMode
{
    StepByStep,
    Arrows,
}

public enum PlayerColor
{
    White,
    Black,
}

public sealed record BoardRegion(int Left, int Top, int Width, int Height);

public sealed record AppConfig
{
    public UiLanguage Language { get; set; } = DefaultLanguage;
    public UiTheme Theme { get; set; } = UiTheme.Light;
    public bool SetupDismissed { get; set; }
    public bool AutoSaveGames { get; set; } = true;
    public bool CompactMode { get; set; }
    public bool AlwaysOnTop { get; set; }

    public static UiLanguage DefaultLanguage =>
        System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr"
            ? UiLanguage.Turkish : UiLanguage.English;

    public const int DefaultEngineElo = 1800;
    public const int MinEngineElo = 1320;
    public const int MaxEngineElo = 3190;

    public const string DefaultHotkeyHint = "Ctrl+F7";
    public const string DefaultHotkeyHide = "Ctrl+F8";
    public const string DefaultHotkeyStartStop = "Ctrl+F9";
    public const string DefaultHotkeyBetterMove = "Ctrl+F6";

    public HintMode HintMode { get; set; } = HintMode.StepByStep;

    public string HotkeyHint { get; set; } = DefaultHotkeyHint;

    public string HotkeyHide { get; set; } = DefaultHotkeyHide;

    public string HotkeyStartStop { get; set; } = DefaultHotkeyStartStop;

    public string HotkeyBetterMove { get; set; } = DefaultHotkeyBetterMove;

    public BoardRegion BoardRegion { get; set; } = new(0, 0, 0, 0);

    public BoardOrientation BoardOrientation { get; set; } = BoardOrientation.WhiteBottom;

    public PlayerColor PlayerColor { get; set; } = PlayerColor.White;

    public PlayerColor InitialSideToMove { get; set; } = PlayerColor.White;

    public double VisionMinConfidence { get; set; } = 0.55;

    public int VisionMaxLowConfidenceSquares { get; set; } = 2;

    public bool DebugSaveFailedScreenshots { get; set; }

    public string PieceProfile { get; set; } = Vision.PieceProfiles.Default;

    public bool AutoSelectProfile { get; set; } = true;

    public bool AutoLocateBoard { get; set; }

    public bool AutoDetectSide { get; set; }

    public bool EngineLimitStrength { get; set; }

    public int EngineElo { get; set; } = DefaultEngineElo;

    public int EngineMoveTimeMs { get; set; } = 300;

    public int EngineThreads { get; set; }

    public int EngineHashMb { get; set; } = 128;
}
