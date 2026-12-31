using ChessTrainer.Core.Calibration;
using OpenCvSharp;

namespace ChessTrainer.Tests;

public class BoardDetectorTests
{
    [Fact]
    public void Detects_synthetic_board_within_tight_pixel_tolerance()
    {
        using var screen = CreateScreen(1280, 800);
        DrawCheckerBoard(screen, left: 320, top: 144, size: 480);

        var candidate = BoardDetector.DetectBestBoard(screen);

        Assert.NotNull(candidate);
        Assert.InRange(candidate!.Left, 312, 328);
        Assert.InRange(candidate.Top, 136, 152);
        Assert.InRange(candidate.Width, 464, 496);
        Assert.Equal(candidate.Width, candidate.Height);
        Assert.Equal(candidate.Width / 8.0, candidate.CellSize, precision: 3);
        Assert.True(candidate.Confidence >= BoardDetector.DefaultMinConfidence);
    }

    [Fact]
    public void Solid_non_board_image_returns_no_candidate()
    {
        using var solid = new Mat(800, 1200, MatType.CV_8UC3, new Scalar(128, 128, 128));

        Assert.Null(BoardDetector.DetectBestBoard(solid));
    }

    [Fact]
    public void Detects_muted_board_without_requiring_a_high_contrast_border()
    {
        using var screen = new Mat(900, 1400, MatType.CV_8UC3, new Scalar(92, 104, 112));
        DrawCheckerBoard(
            screen,
            left: 470,
            top: 150,
            size: 520,
            light: new Scalar(126, 145, 153),
            dark: new Scalar(90, 111, 121));

        var candidate = BoardDetector.DetectBestBoard(screen);

        Assert.NotNull(candidate);
        Assert.InRange(candidate!.Left, 440, 500);
        Assert.InRange(candidate.Top, 120, 180);
        Assert.InRange(candidate.Width, 480, 560);
    }

    [Fact]
    public void Candidates_are_sorted_by_confidence_and_prefer_the_larger_board()
    {
        using var screen = CreateScreen(1280, 800);
        DrawCheckerBoard(screen, left: 320, top: 144, size: 480);
        DrawCheckerBoard(screen, left: 960, top: 480, size: 240);

        var candidates = BoardDetector.DetectCandidates(screen);

        Assert.True(candidates.Count >= 2);
        for (int index = 1; index < candidates.Count; index++)
            Assert.True(candidates[index - 1].Confidence >= candidates[index].Confidence);
        Assert.InRange(candidates[0].Left, 312, 328); // the 480px board wins
    }

    [Theory]
    [InlineData(564, 127, 744)]
    [InlineData(481, 133, 701)]
    [InlineData(300, 90, 403)]
    public void Fits_the_exact_grid_when_the_board_touches_other_page_elements(int left, int top, int size)
    {
        using var screen = CreatePage(left, top, size);

        var candidate = BoardDetector.DetectBestBoard(screen);

        AssertBoard(candidate, left, top, size);
    }

    [Theory]
    [InlineData(-30, -25, 60)] // drawn around the board
    [InlineData(20, 15, -40)] // drawn inside the board
    [InlineData(-35, 30, 10)] // shifted
    [InlineData(4, -5, 3)] // almost right
    public void Manual_selection_snaps_to_the_board_it_covers(int offsetX, int offsetY, int growth)
    {
        using var screen = CreatePage(564, 127, 744);

        var board = BoardDetector.SnapSelection(screen,
            new Rect(564 + offsetX, 127 + offsetY, 744 + growth, 744 + growth));

        AssertBoard(board, 564, 127, 744);
        Assert.Null(BoardDetector.SnapSelection(screen, new Rect(1350, 200, 400, 400)));
    }

    [Fact]
    public void A_board_scrolled_partly_out_of_view_is_not_replaced_by_a_shifted_one()
    {
        using var screen = CreatePage(564, 127, 744);
        using var visible = new Mat(screen, new Rect(0, 0, 1920, 127 + 7 * 93 + 20));

        Assert.Null(BoardDetector.DetectBestBoard(visible));
    }

    [Fact]
    public void Preview_image_is_cropped_and_size_bounded()
    {
        using var screen = CreateScreen(1280, 800);
        DrawCheckerBoard(screen, left: 320, top: 144, size: 480);
        var candidate = BoardDetector.DetectBestBoard(screen);
        Assert.NotNull(candidate);

        using var preview = BoardDetector.CreatePreviewImage(screen, candidate!);

        Assert.False(preview.Empty());
        Assert.True(Math.Max(preview.Width, preview.Height) <= 520);
        Assert.True(Math.Max(preview.Width, preview.Height) >= 256);
    }

    private static void AssertBoard(BoardCandidate? board, int left, int top, int size)
    {
        Assert.NotNull(board);
        Assert.InRange(board!.Left, left - 1, left + 1);
        Assert.InRange(board.Top, top - 1, top + 1);
        Assert.InRange(board.Width, size - 1, size + 1);
        Assert.Equal(board.Width, board.Height);
    }

    // A dark page whose lines run into the board, with pieces, a move highlight and browser bars.
    private static Mat CreatePage(int left, int top, int size)
    {
        var screen = new Mat(1080, 1920, MatType.CV_8UC3, new Scalar(18, 21, 22));
        Cv2.Rectangle(screen, new Rect(0, 0, 1920, 76), new Scalar(60, 60, 60), -1);
        Cv2.Line(screen, new Point(0, top), new Point(1919, top), new Scalar(90, 90, 90));
        for (int y = top + 30; y < top + size; y += 30)
            Cv2.Line(screen, new Point(left + size, y), new Point(1919, y), new Scalar(64, 64, 64));
        for (int row = 0; row < 8; row++)
        {
            for (int col = 0; col < 8; col++)
            {
                int x = left + (int)Math.Round(col * size / 8.0), right = left + (int)Math.Round((col + 1) * size / 8.0);
                int y = top + (int)Math.Round(row * size / 8.0), bottom = top + (int)Math.Round((row + 1) * size / 8.0);
                var color = (row, col) switch
                {
                    (4, 6) => new Scalar(107, 210, 206),
                    (5, 6) => new Scalar(58, 162, 170),
                    _ => (row + col) % 2 == 0 ? new Scalar(181, 217, 240) : new Scalar(99, 136, 181)
                };
                Cv2.Rectangle(screen, new Rect(x, y, right - x, bottom - y), color, -1);
                if (row is 0 or 1 or 6 || (row, col) == (4, 6))
                    Cv2.Circle(screen, new Point((x + right) / 2, (y + bottom) / 2), (right - x) / 3,
                        row < 2 ? new Scalar(40, 40, 40) : new Scalar(245, 245, 245), -1);
            }
        }
        return screen;
    }

    private static Mat CreateScreen(int width, int height) =>
        new(height, width, MatType.CV_8UC3, new Scalar(30, 30, 30));

    private static void DrawCheckerBoard(
        Mat screen,
        int left,
        int top,
        int size,
        Scalar? light = null,
        Scalar? dark = null)
    {
        int cell = size / 8;
        var lightColor = light ?? new Scalar(181, 217, 240);
        var darkColor = dark ?? new Scalar(99, 136, 181);
        for (int row = 0; row < 8; row++)
        {
            for (int col = 0; col < 8; col++)
            {
                Cv2.Rectangle(
                    screen,
                    new Rect(left + col * cell, top + row * cell, cell, cell),
                    (row + col) % 2 == 0 ? lightColor : darkColor,
                    thickness: -1);
            }
        }
    }
}
