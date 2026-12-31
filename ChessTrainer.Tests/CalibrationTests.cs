using ChessTrainer.Core.Calibration;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Config;
using OpenCvSharp;
using VisionEngine = ChessTrainer.Core.Vision.Vision;

namespace ChessTrainer.Tests;

public class CalibrationTests
{
    private const int CellSize = 80;

    [Fact]
    public void Valid_calibration_saves_config_and_templates()
    {
        using var board = CreateStartBoard(BoardOrientation.WhiteBottom);
        string tempRoot = NewTempDir();
        try
        {
            string templatesDir = Path.Combine(tempRoot, "templates");
            string configPath = Path.Combine(tempRoot, "config.json");
            var region = new BoardRegion(10, 20, 640, 640);

            var result = Calibration.SaveValidatedCalibration(
                board, region, BoardOrientation.WhiteBottom, PlayerColor.White, templatesDir, configPath);

            Assert.Equal("saved", result.Status);
            Assert.NotNull(result.Config);
            Assert.Equal(region, result.Config!.BoardRegion);
            Assert.True(File.Exists(configPath));
            Assert.True(File.Exists(Path.Combine(templatesDir, "white_k.png")));
            Assert.True(File.Exists(Path.Combine(templatesDir, "black_q.png")));
        }
        finally
        {
            DeleteDir(tempRoot);
        }
    }

    [Fact]
    public void Calibration_merges_new_region_with_the_selected_settings()
    {
        using var board = CreateStartBoard(BoardOrientation.WhiteBottom);
        string root = NewTempDir();
        try
        {
            string templates = Path.Combine(root, "templates");
            string path = Path.Combine(root, "config.json");
            var selected = new AppConfig
            {
                InitialSideToMove = PlayerColor.Black, EngineMoveTimeMs = 925,
                HintMode = HintMode.Arrows, EngineLimitStrength = true, EngineElo = 1530,
                EngineThreads = 1, HotkeyHint = "F5", DebugSaveFailedScreenshots = true,
            };
            var region = new BoardRegion(1, 2, 640, 640);
            ConfigStore.Save(selected, path);
            var saved = Calibration.SaveValidatedCalibration(board, region, BoardOrientation.WhiteBottom,
                PlayerColor.Black, templates, path);
            Assert.Equal(selected with { BoardRegion = region, PlayerColor = PlayerColor.Black }, saved.Config);

            var draft = selected with { EngineMoveTimeMs = 1234, InitialSideToMove = PlayerColor.White };
            var updated = Calibration.SaveValidatedCalibration(board, region, BoardOrientation.WhiteBottom,
                PlayerColor.White, templates, path, draft);
            Assert.Equal(draft with { BoardRegion = region }, updated.Config);
            Assert.Equal(updated.Config, ConfigStore.Load(path));
        }
        finally
        {
            DeleteDir(root);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Recalibration_keeps_a_recoverable_copy_of_the_previous_settings_and_templates(bool trailingSeparator)
    {
        using var board = CreateStartBoard(BoardOrientation.WhiteBottom);
        string root = NewTempDir();
        try
        {
            string templates = Directory.CreateDirectory(Path.Combine(root, "templates")).FullName;
            string config = Path.Combine(root, "config.json");
            File.WriteAllText(config, "{}");
            File.WriteAllText(Path.Combine(templates, "white_k.png"), "old");

            var result = Calibration.SaveValidatedCalibration(board, new(0, 0, 640, 640),
                BoardOrientation.WhiteBottom, PlayerColor.White,
                trailingSeparator ? templates + Path.DirectorySeparatorChar : templates, config);

            Assert.Equal("saved", result.Status);
            using var archive = System.IO.Compression.ZipFile.OpenRead(Path.Combine(root, "calibration-backup.zip"));
            using var settings = new StreamReader(archive.GetEntry("config.json")!.Open());
            using var king = new StreamReader(archive.GetEntry("templates/white_k.png")!.Open());
            Assert.Equal("{}", settings.ReadToEnd());
            Assert.Equal("old", king.ReadToEnd());
        }
        finally
        {
            DeleteDir(root);
        }
    }

    [Theory]
    [InlineData(FileShare.None)]
    [InlineData(FileShare.Read)]
    public void Locked_config_preserves_existing_templates_before_and_after_swap(FileShare sharing)
    {
        using var board = CreateStartBoard(BoardOrientation.WhiteBottom);
        string root = NewTempDir();
        try
        {
            string templates = Directory.CreateDirectory(Path.Combine(root, "templates")).FullName;
            string config = Path.Combine(root, "config.json");
            File.WriteAllText(config, "{}");
            Calibration.ExtractTemplates(board, BoardOrientation.WhiteBottom, templates);
            string king = Path.Combine(templates, "white_k.png");
            File.WriteAllText(king, "previous");

            using (File.Open(config, FileMode.Open, FileAccess.Read, sharing))
            {
                var error = Record.Exception(() => Calibration.SaveValidatedCalibration(
                    board, new(0, 0, 640, 640), BoardOrientation.WhiteBottom, PlayerColor.White, templates, config));
                Assert.True(error is IOException or UnauthorizedAccessException);
            }

            Assert.Equal("{}", File.ReadAllText(config));
            Assert.Equal("previous", File.ReadAllText(king));
            Assert.Equal(32, Directory.GetFiles(templates).Length);
            Assert.Equal(templates, Assert.Single(Directory.GetDirectories(root)));
            Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        }
        finally
        {
            DeleteDir(root);
        }
    }

    [Fact]
    public void Calibration_uses_multiple_templates_per_piece_type_for_real_board_variation()
    {
        using var board = CreateVariantStartBoard(BoardOrientation.WhiteBottom);
        string tempRoot = NewTempDir();
        try
        {
            string templatesDir = Path.Combine(tempRoot, "templates");
            string configPath = Path.Combine(tempRoot, "config.json");

            var result = Calibration.SaveValidatedCalibration(
                board,
                new BoardRegion(0, 0, board.Width, board.Height),
                BoardOrientation.WhiteBottom,
                PlayerColor.White,
                templatesDir,
                configPath);

            Assert.Equal("saved", result.Status);
            Assert.True(File.Exists(Path.Combine(templatesDir, "white_p.png")));
            Assert.True(File.Exists(Path.Combine(templatesDir, "white_p_02.png")));
            Assert.True(File.Exists(Path.Combine(templatesDir, "black_p_08.png")));
            Assert.True(File.Exists(Path.Combine(templatesDir, "white_r_02.png")));
            Assert.True(File.Exists(Path.Combine(templatesDir, "black_b_02.png")));
        }
        finally
        {
            DeleteDir(tempRoot);
        }
    }

    [Fact]
    public void Quality_failure_keeps_existing_config_and_templates()
    {
        using var garbage = CreateEmptyBoard();
        string tempRoot = NewTempDir();
        try
        {
            string templatesDir = Path.Combine(tempRoot, "templates");
            Directory.CreateDirectory(templatesDir);
            string sentinelTemplate = Path.Combine(templatesDir, "white_k.png");
            File.WriteAllText(sentinelTemplate, "old-template");
            string configPath = Path.Combine(tempRoot, "config.json");
            File.WriteAllText(configPath, "{\"old\":true}");

            var result = Calibration.SaveValidatedCalibration(
                garbage,
                new BoardRegion(0, 0, 640, 640),
                BoardOrientation.WhiteBottom,
                PlayerColor.White,
                templatesDir,
                configPath);

            Assert.Equal("quality_failed", result.Status);
            Assert.Null(result.Config);
            Assert.Equal("old-template", File.ReadAllText(sentinelTemplate));
            Assert.Equal("{\"old\":true}", File.ReadAllText(configPath));
        }
        finally
        {
            DeleteDir(tempRoot);
        }
    }

    [Fact]
    public void Validate_reports_missing_kings_for_blank_board()
    {
        using var garbage = CreateEmptyBoard();
        string templatesDir = NewTempDir();
        try
        {
            Calibration.ExtractTemplates(garbage, BoardOrientation.WhiteBottom, templatesDir);
            var config = ConfigStore.Normalize(new AppConfig
            {
                BoardOrientation = BoardOrientation.WhiteBottom,
                BoardRegion = new BoardRegion(0, 0, 640, 640),
            });

            var quality = Calibration.ValidateStagedCalibration(garbage, config, templatesDir);

            Assert.False(quality.Ok);
            Assert.Contains("king", quality.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            DeleteDir(templatesDir);
        }
    }

    [Fact]
    public void BlackBottom_extraction_preserves_king_and_queen_mapping()
    {
        // Guards Lesson 8: a black-bottom board must not swap king and queen.
        using var board = CreateStartBoard(BoardOrientation.BlackBottom);
        string templatesDir = NewTempDir();
        try
        {
            Calibration.ExtractTemplates(board, BoardOrientation.BlackBottom, templatesDir);
            using var vision = new VisionEngine(
                new AppConfig { BoardOrientation = BoardOrientation.BlackBottom }, templatesDir);

            var result = vision.ImageToResult(board, 'w');

            Assert.Equal(GameLogic.StartPlacement, result.Placement);
            Assert.Equal('q', result.BoardArray[0][3]); // d8 queen
            Assert.Equal('k', result.BoardArray[0][4]); // e8 king
            Assert.Equal('Q', result.BoardArray[7][3]); // d1 queen
            Assert.Equal('K', result.BoardArray[7][4]); // e1 king
        }
        finally
        {
            DeleteDir(templatesDir);
        }
    }

    private static Mat CreateStartBoard(BoardOrientation orientation)
    {
        var board = CreateEmptyBoard();
        var squares = GameLogic.PlacementToSquares(GameLogic.StartPlacement);
        for (int row = 0; row < 8; row++)
        {
            for (int col = 0; col < 8; col++)
            {
                string square = $"{(char)('a' + col)}{8 - row}";
                char? piece = squares[square];
                if (piece is null)
                    continue;

                var (physicalRow, physicalCol) = orientation == BoardOrientation.WhiteBottom
                    ? (row, col)
                    : (7 - row, 7 - col);
                DrawPiece(board, CellRect(physicalRow, physicalCol), piece.Value);
            }
        }

        return board;
    }

    private static Mat CreateVariantStartBoard(BoardOrientation orientation)
    {
        var board = CreateEmptyBoard();
        var squares = GameLogic.PlacementToSquares(GameLogic.StartPlacement);
        for (int row = 0; row < 8; row++)
        {
            for (int col = 0; col < 8; col++)
            {
                string square = $"{(char)('a' + col)}{8 - row}";
                char? piece = squares[square];
                if (piece is null)
                    continue;

                var (physicalRow, physicalCol) = orientation == BoardOrientation.WhiteBottom
                    ? (row, col)
                    : (7 - row, 7 - col);
                DrawPieceVariant(board, CellRect(physicalRow, physicalCol), piece.Value, physicalRow, physicalCol);
            }
        }

        return board;
    }

    private static Mat CreateEmptyBoard()
    {
        var board = new Mat(CellSize * 8, CellSize * 8, MatType.CV_8UC3, Scalar.All(0));
        for (int row = 0; row < 8; row++)
        {
            for (int col = 0; col < 8; col++)
            {
                var shade = (row + col) % 2 == 0 ? new Scalar(230, 230, 230) : new Scalar(180, 180, 180);
                Cv2.Rectangle(board, CellRect(row, col), shade, thickness: -1);
            }
        }

        return board;
    }

    private static void DrawPiece(Mat image, Rect rect, char piece)
    {
        string text = piece.ToString();
        var size = Cv2.GetTextSize(text, HersheyFonts.HersheySimplex, 1.25, 2, out _);
        var origin = new Point(
            rect.X + (rect.Width - size.Width) / 2,
            rect.Y + (rect.Height + size.Height) / 2);
        Cv2.PutText(image, text, origin, HersheyFonts.HersheySimplex, 1.25, new Scalar(20, 20, 20), 2, LineTypes.AntiAlias);
    }

    private static void DrawPieceVariant(Mat image, Rect rect, char piece, int row, int col)
    {
        double scale = piece is 'P' or 'p'
            ? 0.85 + (col % 4) * 0.12
            : 1.05 + ((row + col) % 3) * 0.10;
        int thickness = piece is 'P' or 'p'
            ? 1 + col % 2
            : 2;
        string text = piece.ToString();
        var size = Cv2.GetTextSize(text, HersheyFonts.HersheySimplex, scale, thickness, out _);
        var origin = new Point(
            rect.X + (rect.Width - size.Width) / 2 + (col % 3 - 1) * 3,
            rect.Y + (rect.Height + size.Height) / 2 + (row % 3 - 1) * 2);
        Cv2.PutText(image, text, origin, HersheyFonts.HersheySimplex, scale, new Scalar(20, 20, 20), thickness, LineTypes.AntiAlias);
    }

    private static Rect CellRect(int row, int col) => new(col * CellSize, row * CellSize, CellSize, CellSize);

    private static string NewTempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ChessTrainer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void DeleteDir(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // best-effort
        }
    }
}
