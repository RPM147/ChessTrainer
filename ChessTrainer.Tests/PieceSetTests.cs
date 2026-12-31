using ChessTrainer.Core.Analysis;
using ChessTrainer.Core.Capture;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Config;
using ChessTrainer.Core.Vision;
using OpenCvSharp;
using CalibrationService = ChessTrainer.Core.Calibration.Calibration;

namespace ChessTrainer.Tests;

/// <summary>
/// Pieces drawn the way chess sites draw them: a dark outline that is the same
/// for both colors around a light or dark body, on light and dark squares.
/// </summary>
public sealed class PieceSetTests : IDisposable
{
    private const string MidGame = "r1bq1rk1/pp2bppp/2n1pn2/2pp4/3P1B2/2PBPN2/PP1N1PPP/R2QK2R";
    private readonly string _templates = Path.Combine(
        Path.GetTempPath(), "ChessTrainer.Tests", "piece-sets", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_templates))
            Directory.Delete(_templates, recursive: true);
    }

    [Theory]
    [InlineData(744, 736)]
    [InlineData(744, 672)]
    [InlineData(744, 560)]
    [InlineData(584, 672)]
    [InlineData(584, 900)]
    [InlineData(672, 672)]
    public void Templates_work_on_boards_of_another_size(int calibratedSize, int boardSize)
    {
        Calibrate(calibratedSize);
        using var board = DrawBoard(MidGame, boardSize);
        using var vision = new Vision(new AppConfig(), _templates);

        var result = vision.ImageToResult(board, 'w');

        Assert.Equal(MidGame, result.Placement);
        Assert.True(Vision.ResultIsConfident(result, 0.55, 2), $"confidence {result.Confidence:0.00}");
    }

    [Fact]
    public void Named_calibration_preserves_legacy_set_and_auto_selection_switches_both_ways()
    {
        using var start = DrawBoard(GameLogic.StartPlacement, 640);
        using var mid = DrawBoard(MidGame, 640);
        string templates = Path.Combine(_templates, "templates");
        CalibrationService.ExtractTemplates(start, BoardOrientation.WhiteBottom, templates);
        var original = File.ReadAllBytes(Path.Combine(templates, "white_k.png"));
        string fixtures = Path.Combine(AppContext.BaseDirectory, "Boards", "Chessground");
        using var browser = ImageIo.Read(Path.Combine(fixtures, "start.png"))!;
        using var opening = ImageIo.Read(Path.Combine(fixtures, "opening.png"))!;
        string path = Path.Combine(_templates, "config.json");
        var config = new AppConfig { PieceProfile = "Tarayıcı 1", AutoSelectProfile = false };
        var saved = CalibrationService.SaveValidatedCalibration(browser, new(0, 0, 640, 640),
            BoardOrientation.WhiteBottom, PlayerColor.White, configPath: path, settings: config);
        Assert.Equal("saved", saved.Status);
        Assert.Equal(["Default", "Tarayıcı 1"], PieceProfiles.Names(_templates));
        Assert.Equal(original, File.ReadAllBytes(Path.Combine(templates, "white_k.png")));
        Assert.Equal(saved.Config, ConfigStore.Load(path));
        using var pinned = new ProfileVision(ConfigStore.Load(path), _templates);
        var miss = pinned.ImageToResult(mid, 'w');
        Assert.Equal("Tarayıcı 1", miss.ProfileName);
        Assert.False(Vision.ResultIsConfident(miss, 0.55, 2));

        using var auto = new ProfileVision(new AppConfig(), _templates);
        var first = auto.ImageToResult(opening, 'b');
        Assert.Equal("Tarayıcı 1", first.ProfileName);
        Assert.Equal(File.ReadLines(Path.Combine(fixtures, "positions.tsv")).First().Split('\t')[2], first.Placement);
        Assert.Same(first, auto.ImageToResult(opening, 'b'));
        var second = auto.ImageToResult(mid, 'w');
        Assert.Equal("Default", second.ProfileName);
        Assert.Equal(MidGame, second.Placement);
        Assert.Equal("Tarayıcı 1", auto.ImageToResult(opening, 'b').ProfileName);
        Assert.Equal(saved.Config, ConfigStore.Load(path));
    }

    [Fact]
    public void Missing_preference_and_damaged_alternate_do_not_hide_a_good_profile()
    {
        using var start = DrawBoard(GameLogic.StartPlacement, 640);
        CalibrationService.ExtractTemplates(start, BoardOrientation.WhiteBottom, PieceProfiles.Templates("Good", _templates));
        Directory.CreateDirectory(PieceProfiles.Templates("Empty", _templates));
        var config = new AppConfig { PieceProfile = "Missing" };
        using var auto = new ProfileVision(config, _templates);
        Assert.Equal("Good", auto.ImageToResult(start, 'w').ProfileName);
        Assert.ThrowsAny<IOException>(() => new ProfileVision(config with { AutoSelectProfile = false }, _templates));
    }

    [Theory]
    [InlineData("../templates")]
    [InlineData("..")]
    [InlineData("CON")]
    [InlineData("a:b")]
    [InlineData(" ")]
    [InlineData("a\\b")]
    public void Profile_names_cannot_escape_the_store(string name)
    {
        Assert.Throws<ArgumentException>(() => PieceProfiles.Templates(name, _templates));
        Assert.Equal("Default", ConfigStore.Normalize(new AppConfig { PieceProfile = name }).PieceProfile);
    }

    [Fact]
    public void Color_comes_from_the_body_when_both_outlines_are_identical()
    {
        const string swapped = "RNBQKBNR/PPPPPPPP/8/8/8/8/pppppppp/rnbqkbnr";
        Calibrate(600);
        using var board = DrawBoard(swapped, 656);
        using var vision = new Vision(new AppConfig(), _templates);

        Assert.Equal(swapped, vision.ImageToResult(board, 'w').Placement);
    }

    [Fact]
    public void Another_piece_set_is_rejected_with_advice_to_calibrate()
    {
        Calibrate(672);
        using var board = DrawBoard(MidGame, 672, otherSet: true);
        using var vision = new Vision(new AppConfig(), _templates);

        var result = vision.ImageToResult(board, 'w');
        Assert.False(Vision.ResultIsConfident(result, 0.55, 2));
        Assert.True(Vision.ResultSuggestsOtherPieceSet(result));

        var analyzer = new BoardSnapshotAnalyzer(
            new AppConfig { BoardRegion = new BoardRegion(0, 0, 672, 672) },
            () => new Vision(new AppConfig(), _templates),
            () => throw new InvalidOperationException("engine must not start"),
            _ => board.Clone());
        Assert.Equal(Vision.OtherPieceSetMessage, analyzer.Analyze(PlayerColor.White).Message);
    }

    [Fact]
    public void Empty_board_does_not_suggest_another_piece_set()
    {
        Calibrate(672);
        using var board = DrawBoard("8/8/8/8/8/8/8/8", 672);
        using var vision = new Vision(new AppConfig(), _templates);

        Assert.False(Vision.ResultSuggestsOtherPieceSet(vision.ImageToResult(board, 'w')));
    }

    private void Calibrate(int size)
    {
        using var board = DrawBoard(GameLogic.StartPlacement, size);
        CalibrationService.ExtractTemplates(board, BoardOrientation.WhiteBottom, _templates);
    }

    private static Mat DrawBoard(string placement, int size, bool otherSet = false)
    {
        // Draw large and shrink, which gives the soft edges of browser rendering.
        const int cell = 240;
        using var large = new Mat(cell * 8, cell * 8, MatType.CV_8UC3);
        var squares = GameLogic.PlacementToSquares(placement);
        for (int row = 0; row < 8; row++)
        {
            for (int col = 0; col < 8; col++)
            {
                var rect = new Rect(col * cell, row * cell, cell, cell);
                Cv2.Rectangle(
                    large, rect, (row + col) % 2 == 0 ? new Scalar(181, 217, 240) : new Scalar(99, 136, 181), -1);
                if (squares[$"{(char)('a' + col)}{8 - row}"] is { } piece)
                    DrawPiece(large, rect, piece, otherSet);
            }
        }

        var board = new Mat();
        Cv2.Resize(large, board, new Size(size, size), 0, 0, InterpolationFlags.Area);
        return board;
    }

    private static void DrawPiece(Mat image, Rect cell, char piece, bool otherSet)
    {
        var fill = char.IsUpper(piece) ? new Scalar(215, 230, 240) : new Scalar(75, 75, 75);
        Point At(double x, double y) => new(cell.X + x * cell.Width, cell.Y + y * cell.Height);

        if (otherSet)
        {
            Shape([At(.5, .2), At(.8, .5), At(.5, .8), At(.2, .5)]);
            Shape([At(.42, .42), At(.58, .42), At(.58, .58), At(.42, .58)]);
            return;
        }

        switch (char.ToLowerInvariant(piece))
        {
            case 'p':
                Shape([At(.42, .5), At(.58, .5), At(.7, .85), At(.3, .85)]);
                Circle(.5, .38, .12);
                break;
            case 'n':
                Shape([At(.3, .85), At(.38, .55), At(.2, .5), At(.42, .2), At(.68, .3), At(.75, .85)]);
                break;
            case 'b':
                Shape([At(.5, .18), At(.66, .45), At(.58, .7), At(.42, .7), At(.34, .45)]);
                Shape([At(.25, .75), At(.75, .75), At(.75, .85), At(.25, .85)]);
                break;
            case 'r':
                Shape([At(.32, .35), At(.68, .35), At(.68, .75), At(.32, .75)]);
                Shape([At(.24, .2), At(.76, .2), At(.76, .35), At(.24, .35)]);
                Shape([At(.22, .75), At(.78, .75), At(.78, .87), At(.22, .87)]);
                break;
            case 'q':
                Shape([At(.15, .25), At(.35, .5), At(.5, .18), At(.65, .5), At(.85, .25), At(.72, .85), At(.28, .85)]);
                break;
            case 'k':
                Circle(.33, .5, .17);
                Circle(.67, .5, .17);
                Shape([At(.46, .12), At(.54, .12), At(.54, .4), At(.46, .4)]);
                Shape([At(.27, .65), At(.73, .65), At(.73, .85), At(.27, .85)]);
                break;
        }

        void Shape(Point[] points)
        {
            Cv2.FillPoly(image, [points], fill, LineTypes.AntiAlias);
            Cv2.Polylines(image, [points], true, Scalar.All(0), 7, LineTypes.AntiAlias);
        }

        void Circle(double x, double y, double radius)
        {
            Cv2.Circle(image, At(x, y), (int)(radius * cell.Width), fill, -1, LineTypes.AntiAlias);
            Cv2.Circle(image, At(x, y), (int)(radius * cell.Width), Scalar.All(0), 7, LineTypes.AntiAlias);
        }
    }
}
