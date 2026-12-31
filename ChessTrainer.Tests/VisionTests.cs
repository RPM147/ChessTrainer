using ChessTrainer.Core.Capture;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Config;
using ChessTrainer.Core.Vision;
using OpenCvSharp;

namespace ChessTrainer.Tests;

public class VisionTests
{
    private const int CellSize = 80;
    private const int TemplateSize = 56;
    private const double FontScale = 1.25;
    private const int Thickness = 2;

    [Fact]
    public void Clean_synthetic_start_board_is_confident_and_correct()
    {
        string templatesDir = CreateTemplates();
        using var board = CreateBoard(GameLogic.StartPlacement, BoardOrientation.WhiteBottom);
        using var vision = new Vision(new AppConfig
        {
            BoardOrientation = BoardOrientation.WhiteBottom,
            VisionMinConfidence = 0.55,
            VisionMaxLowConfidenceSquares = 2,
        }, templatesDir);

        var result = vision.ImageToResult(board, 'w');

        Assert.Equal(GameLogic.StartPlacement, result.Placement);
        Assert.Equal($"{GameLogic.StartPlacement} w KQkq - 0 1", result.Fen);
        Assert.True(Vision.ResultIsConfident(result, 0.55, 2));
        Assert.Empty(result.LowConfidenceSquares);
        Assert.Equal('r', result.BoardArray[0][0]);
        Assert.Equal('K', result.BoardArray[7][4]);
    }

    [Fact]
    public void Black_bottom_board_is_mirrored_to_standard_placement()
    {
        string templatesDir = CreateTemplates();
        using var board = CreateBoard(GameLogic.StartPlacement, BoardOrientation.BlackBottom);
        using var vision = new Vision(new AppConfig
        {
            BoardOrientation = BoardOrientation.BlackBottom,
        }, templatesDir);

        var result = vision.ImageToResult(board, 'b');

        Assert.Equal(GameLogic.StartPlacement, result.Placement);
        Assert.Equal($"{GameLogic.StartPlacement} b KQkq - 0 1", result.Fen);
        Assert.True(Vision.ResultIsConfident(result, 0.55, 2));
    }

    [Fact]
    public void Scrambled_board_fails_confidence_gate()
    {
        string templatesDir = CreateTemplates();
        using var board = CreateScrambledBoard();
        using var vision = new Vision(new AppConfig(), templatesDir);

        var result = vision.ImageToResult(board, 'w');

        Assert.False(Vision.ResultIsConfident(result, 0.55, 2));
        Assert.True(result.LowConfidenceSquares.Count > 2 || result.Confidence < 0.55);
    }

    [Fact]
    public void Confidence_is_computed_over_occupied_squares_only()
    {
        string templatesDir = CreateTemplates();
        using var board = CreateEmptyBoard();
        AddNoiseToCell(board, row: 4, col: 4);
        using var vision = new Vision(new AppConfig(), templatesDir);

        var result = vision.ImageToResult(board, 'w');

        Assert.True(result.Confidence < 0.55);
        Assert.Single(result.LowConfidenceSquares);
    }

    [Fact]
    public void Blank_capture_fails_confidence_gate_despite_high_raw_confidence()
    {
        // A black frame (wrong region, covered board) classifies all squares
        // as empty with confidence 1.0; the plausibility gate must reject it
        // instead of letting it become the state baseline (FIX Phase 2.2).
        string templatesDir = CreateTemplates();
        using var board = new Mat(CellSize * 8, CellSize * 8, MatType.CV_8UC3, Scalar.All(0));
        using var vision = new Vision(new AppConfig(), templatesDir);

        var result = vision.ImageToResult(board, 'w');

        Assert.Equal("8/8/8/8/8/8/8/8", result.Placement);
        Assert.Equal(1.0, result.Confidence);
        Assert.False(Vision.ResultIsConfident(result, 0.55, 2));
        Assert.False(Vision.ResultIsPlausible(result));
    }

    [Fact]
    public void SetActiveColor_replaces_only_active_color_field()
    {
        string original = $"{GameLogic.StartPlacement} w KQkq - 0 1";

        string updated = Vision.SetActiveColor(original, 'b');

        Assert.Equal($"{GameLogic.StartPlacement} b KQkq - 0 1", updated);
    }

    [Fact]
    public void Corrupt_template_fails_vision_construction_with_clear_error()
    {
        string templatesDir = CreateTemplates();
        File.WriteAllText(Path.Combine(templatesDir, "white_q.png"), "not a png");

        Assert.Throws<InvalidDataException>(() => new Vision(new AppConfig(), templatesDir));
    }

    [Fact]
    public void Repeated_classification_is_stable_with_resized_template_cache()
    {
        string templatesDir = CreateTemplates();
        using var board = CreateBoard(GameLogic.StartPlacement, BoardOrientation.WhiteBottom);
        using var vision = new Vision(new AppConfig
        {
            BoardOrientation = BoardOrientation.WhiteBottom,
        }, templatesDir);

        var first = vision.ImageToResult(board, 'w');
        var second = vision.ImageToResult(board, 'w');

        Assert.Equal(first.Placement, second.Placement);
        Assert.Equal(first.Fen, second.Fen);
        Assert.Equal(first.LowConfidenceSquares, second.LowConfidenceSquares);
        Assert.Equal(first.Squares.Select(square => square.Piece), second.Squares.Select(square => square.Piece));
    }

    [Fact]
    public void Frame_reuse_requires_identical_pixels_and_active_side()
    {
        using var vision = new Vision(new AppConfig(), CreateTemplates());
        using var board = CreateEmptyBoard();
        using var copy = board.Clone();
        var first = vision.ImageToResult(board, 'w');
        Assert.Same(first, vision.ImageToResult(copy, 'w'));

        copy.Set(0, 0, new Vec3b(1, 2, 3));
        var changed = vision.ImageToResult(copy, 'w');
        Assert.NotSame(first, changed);
        Assert.Equal(1, vision.LastClassifiedSquares);
        var black = vision.ImageToResult(copy, 'b');
        Assert.Equal(0, vision.LastClassifiedSquares);
        Assert.NotSame(changed, black);
        Assert.Contains(" b ", black.Fen);

        using var other = copy.Clone();
        copy.Dispose();
        Parallel.For(0, 8, _ => Assert.Same(black, vision.ImageToResult(other, 'b')));
    }

    [Theory]
    [InlineData(BoardOrientation.WhiteBottom)]
    [InlineData(BoardOrientation.BlackBottom)]
    public void Incremental_move_matches_full_classification_in_logical_order(BoardOrientation orientation)
    {
        var config = new AppConfig { BoardOrientation = orientation };
        string templates = CreateTemplates();
        using var vision = new Vision(config, templates);
        using var fresh = new Vision(config, templates);
        using var start = CreateBoard(GameLogic.StartPlacement, orientation);
        using var moved = CreateBoard("rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR", orientation);
        var first = vision.ImageToResult(start, 'w');
        Assert.Equal(64, vision.LastClassifiedSquares);
        var result = vision.ImageToResult(moved, 'b');
        Assert.Equal(2, vision.LastClassifiedSquares);
        var expected = fresh.ImageToResult(moved, 'b');
        Assert.Equal(expected.Fen, result.Fen);
        Assert.Equal(expected.Confidence, result.Confidence);
        Assert.Equal(expected.Squares, result.Squares);
        Assert.Same(first.Squares[0], result.Squares[0]);
        Assert.Equal(first.Fen, vision.ImageToResult(start, 'w').Fen);
        Assert.Equal(2, vision.LastClassifiedSquares);
    }

    [Fact]
    public void Incremental_comparison_covers_rounded_edges_and_invalidates_on_size_or_type_change()
    {
        using var vision = new Vision(new AppConfig(), CreateTemplates());
        using var board = CreateEmptyBoard();
        vision.ImageToResult(board, 'w');
        using var odd = new Mat(637, 639, MatType.CV_8UC3, Scalar.All(180));
        vision.ImageToResult(odd, 'w');
        Assert.Equal(64, vision.LastClassifiedSquares);
        odd.Set(636, 638, new Vec3b(181, 180, 180));
        vision.ImageToResult(odd, 'w');
        Assert.Equal(1, vision.LastClassifiedSquares);
        using var gray = new Mat(637, 639, MatType.CV_8UC1, Scalar.All(180));
        vision.ImageToResult(gray, 'w');
        Assert.Equal(64, vision.LastClassifiedSquares);
    }

    private static string CreateTemplates()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ChessTrainer.Tests", "templates", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);

        foreach (var piece in Vision.PIECES)
        {
            using var template = new Mat(TemplateSize, TemplateSize, MatType.CV_8UC3, new Scalar(230, 230, 230));
            DrawPiece(template, new Rect(0, 0, TemplateSize, TemplateSize), piece.Key);
            ImageIo.Write(Path.Combine(dir, piece.Value + ".png"), template);
        }

        return dir;
    }

    private static Mat CreateBoard(string placement, BoardOrientation orientation)
    {
        var board = CreateEmptyBoard();
        var squares = GameLogic.PlacementToSquares(placement);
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

    private static Mat CreateEmptyBoard()
    {
        var board = new Mat(CellSize * 8, CellSize * 8, MatType.CV_8UC3, Scalar.All(0));
        for (int row = 0; row < 8; row++)
        {
            for (int col = 0; col < 8; col++)
            {
                var shade = (row + col) % 2 == 0
                    ? new Scalar(230, 230, 230)
                    : new Scalar(180, 180, 180);
                Cv2.Rectangle(board, CellRect(row, col), shade, thickness: -1);
            }
        }

        return board;
    }

    private static Mat CreateScrambledBoard()
    {
        var board = CreateEmptyBoard();
        for (int row = 0; row < 8; row++)
        {
            for (int col = 0; col < 8; col++)
            {
                var rect = CellRect(row, col);
                Cv2.Line(
                    board,
                    new Point(rect.X + 18, rect.Y + 18),
                    new Point(rect.X + rect.Width - 18, rect.Y + rect.Height - 18),
                    new Scalar(20, 20, 20),
                    3,
                    LineTypes.AntiAlias);
                Cv2.Line(
                    board,
                    new Point(rect.X + rect.Width - 18, rect.Y + 18),
                    new Point(rect.X + 18, rect.Y + rect.Height - 18),
                    new Scalar(20, 20, 20),
                    3,
                    LineTypes.AntiAlias);
            }
        }

        return board;
    }

    private static void AddNoiseToCell(Mat board, int row, int col)
    {
        var rect = CellRect(row, col);
        using var roi = new Mat(board, rect);
        using var noise = new Mat(rect.Height, rect.Width, MatType.CV_8UC3);
        Cv2.Randu(noise, Scalar.All(0), Scalar.All(255));
        noise.CopyTo(roi);
    }

    private static void DrawPiece(Mat image, Rect rect, char piece)
    {
        string text = piece.ToString();
        var textSize = Cv2.GetTextSize(text, HersheyFonts.HersheySimplex, FontScale, Thickness, out _);
        var origin = new Point(
            rect.X + (rect.Width - textSize.Width) / 2,
            rect.Y + (rect.Height + textSize.Height) / 2);
        Cv2.PutText(
            image,
            text,
            origin,
            HersheyFonts.HersheySimplex,
            FontScale,
            new Scalar(20, 20, 20),
            Thickness,
            LineTypes.AntiAlias);
    }

    private static Rect CellRect(int row, int col) =>
        new(col * CellSize, row * CellSize, CellSize, CellSize);
}
