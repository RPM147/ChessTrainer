using ChessTrainer.Core.Config;
using OpenCvSharp;

namespace ChessTrainer.Core.Calibration;

/// <summary>
/// A detected board rectangle in image coordinates, scored 0..1.
/// </summary>
public sealed record BoardCandidate(
    int Left,
    int Top,
    int Width,
    int Height,
    double Confidence,
    double CellSize)
{
    public BoardRegion ToRegion() => new(Left, Top, Width, Height);
}

/// <summary>
/// GUI-free board auto-detection (GUIDE Phase 11). Fits the 8x8 grid of square
/// boundaries first. Square-ish edge contours add boards whose grid is too
/// faint, scored with alternating cell colors in Lab space, within-group color
/// consistency and grid-line regularity.
/// </summary>
public static class BoardDetector
{
    public const double DefaultMinConfidence = 0.50;
    public const int DefaultMinBoardSize = 160;

    private const double CannyLow = 50;
    private const double CannyHigh = 150;

    public static BoardCandidate? DetectBestBoard(
        Mat image,
        double minConfidence = DefaultMinConfidence,
        int minSize = DefaultMinBoardSize)
    {
        var candidates = DetectCandidates(image, minSize);
        if (candidates.Count == 0)
            return null;

        var best = candidates[0];
        return best.Confidence < minConfidence ? null : best;
    }

    public static IReadOnlyList<BoardCandidate> DetectCandidates(
        Mat image,
        int minSize = DefaultMinBoardSize,
        int maxCandidates = 12,
        bool nestedContours = false)
    {
        using Mat bgr = AsBgr(image);
        int width = bgr.Width;
        int height = bgr.Height;

        using var gray = new Mat();
        Cv2.CvtColor(bgr, gray, ColorConversionCodes.BGR2GRAY);
        using var edges = new Mat();
        Cv2.Canny(gray, edges, CannyLow, CannyHigh);
        using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(3, 3));
        using var dilated = new Mat();
        Cv2.Dilate(edges, dilated, kernel, iterations: 1);

        var rects = new List<(int X, int Y, int W, int H)>();
        Cv2.FindContours(
            dilated,
            out Point[][] contours,
            out _,
            nestedContours ? RetrievalModes.List : RetrievalModes.External,
            ContourApproximationModes.ApproxSimple);
        foreach (var contour in contours)
        {
            Rect bound = Cv2.BoundingRect(contour);
            if (nestedContours && (bound.Width < minSize || bound.Height < minSize
                || Math.Abs(bound.Width - bound.Height) > Math.Max(8, bound.Width / 20)))
                continue;
            if (SnapSquare(bound.X, bound.Y, bound.Width, bound.Height, width, height) is { } rect
                && RectIsPlausible(rect, minSize, width, height))
            {
                rects.Add(rect);
            }
        }

        if (EdgeBoundingBox(edges, width, height) is { } edgeRect
            && RectIsPlausible(edgeRect, minSize, width, height))
        {
            rects.Add(edgeRect);
        }

        // A fitted grid is exact, so a contour around the same board adds nothing.
        var scored = BoardGrid.Find(bgr, minSize);
        int fitted = scored.Count;
        foreach (var rect in DedupeRects(rects))
        {
            var area = new Rect(rect.X, rect.Y, rect.W, rect.H);
            if (scored.Take(fitted).Any(board =>
                    BoardGrid.Overlap(area, new Rect(board.Left, board.Top, board.Width, board.Height)) > 0.4))
                continue;
            var candidate = ScoreCandidate(bgr, edges, rect);
            if (candidate is not null)
                scored.Add(candidate);
        }

        return scored
            .GroupBy(candidate => QuantizedKey(candidate))
            .Select(group => group.OrderByDescending(candidate => candidate.Confidence).First())
            .OrderByDescending(candidate => candidate.Confidence)
            .Take(maxCandidates)
            .ToList();
    }

    /// <summary>
    /// Aligns a hand-drawn rectangle with the board it covers. The drawing may be
    /// somewhat too large or too small. Returns null when it covers no clear board.
    /// </summary>
    public static BoardCandidate? SnapSelection(Mat screen, Rect selection)
    {
        ArgumentNullException.ThrowIfNull(screen);
        int margin = Math.Max(selection.Width, selection.Height) / 4;
        var area = new Rect(selection.X - margin, selection.Y - margin,
            selection.Width + 2 * margin, selection.Height + 2 * margin).Intersect(new Rect(0, 0, screen.Width, screen.Height));
        int minSize = (int)(Math.Min(selection.Width, selection.Height) * 0.6);
        if (minSize < 64 || area.Width < minSize || area.Height < minSize)
            return null;

        using var part = new Mat(screen, area);
        using Mat bgr = AsBgr(part);
        return BoardGrid.Find(bgr, minSize)
            .Select(board => board with { Left = board.Left + area.X, Top = board.Top + area.Y })
            .Select(board => (Board: board, Overlap: BoardGrid.Overlap(selection,
                new Rect(board.Left, board.Top, board.Width, board.Height))))
            .Where(match => match.Overlap >= 0.5)
            .OrderByDescending(match => match.Overlap)
            .FirstOrDefault().Board;
    }

    /// <summary>Returns the exact board crop for a candidate (always BGR).</summary>
    public static Mat CropCandidate(Mat image, BoardCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(candidate);

        var rect = new Rect(candidate.Left, candidate.Top, candidate.Width, candidate.Height);
        using var crop = new Mat(image, rect);
        return AsBgr(crop);
    }

    /// <summary>Draws the candidate boundary plus its 8x8 grid on a copy of the image.</summary>
    public static Mat DrawCandidateOverlay(Mat image, BoardCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        Mat output = AsBgr(image);
        var color = new Scalar(0, 255, 0);
        Cv2.Rectangle(
            output,
            new Rect(candidate.Left, candidate.Top, candidate.Width, candidate.Height),
            color,
            thickness: 2);

        for (int index = 1; index < 8; index++)
        {
            int x = candidate.Left + (int)Math.Round(candidate.CellSize * index);
            int y = candidate.Top + (int)Math.Round(candidate.CellSize * index);
            Cv2.Line(output, new Point(x, candidate.Top), new Point(x, candidate.Top + candidate.Height), color, 1);
            Cv2.Line(output, new Point(candidate.Left, y), new Point(candidate.Left + candidate.Width, y), color, 1);
        }

        return output;
    }

    /// <summary>Margin crop around the candidate with the grid overlay, downscaled
    /// to fit a preview window.</summary>
    public static Mat CreatePreviewImage(Mat image, BoardCandidate candidate, int margin = 24, int maxSize = 520)
    {
        using Mat overlay = DrawCandidateOverlay(image, candidate);

        int left = Math.Max(0, candidate.Left - margin);
        int top = Math.Max(0, candidate.Top - margin);
        int right = Math.Min(overlay.Width, candidate.Left + candidate.Width + margin);
        int bottom = Math.Min(overlay.Height, candidate.Top + candidate.Height + margin);
        if (right <= left || bottom <= top)
            return overlay.Clone();

        using var crop = new Mat(overlay, new Rect(left, top, right - left, bottom - top));
        double scale = Math.Min(1.0, maxSize / (double)Math.Max(crop.Width, crop.Height));
        if (scale >= 1.0)
            return crop.Clone();

        var resized = new Mat();
        Cv2.Resize(
            crop,
            resized,
            new Size(Math.Max(1, (int)(crop.Width * scale)), Math.Max(1, (int)(crop.Height * scale))),
            0,
            0,
            InterpolationFlags.Area);
        return resized;
    }

    private static Mat AsBgr(Mat image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (image.Empty())
            throw new ArgumentException("Image is empty.", nameof(image));

        if (image.Channels() == 3)
            return image.Clone();

        var conversion = image.Channels() switch
        {
            1 => ColorConversionCodes.GRAY2BGR,
            4 => ColorConversionCodes.BGRA2BGR,
            _ => throw new ArgumentException($"Unsupported channel count: {image.Channels()}.", nameof(image)),
        };
        var bgr = new Mat();
        Cv2.CvtColor(image, bgr, conversion);
        return bgr;
    }

    private static (int X, int Y, int W, int H)? SnapSquare(
        int x,
        int y,
        int width,
        int height,
        int imageWidth,
        int imageHeight)
    {
        if (width <= 0 || height <= 0)
            return null;

        int side = (int)Math.Round((width + height) / 2.0);
        side -= side % 8;
        if (side <= 0 || side > imageWidth || side > imageHeight)
            return null;

        double centerX = x + width / 2.0;
        double centerY = y + height / 2.0;
        int left = Math.Clamp((int)Math.Round(centerX - side / 2.0), 0, imageWidth - side);
        int top = Math.Clamp((int)Math.Round(centerY - side / 2.0), 0, imageHeight - side);
        return (left, top, side, side);
    }

    private static (int X, int Y, int W, int H)? EdgeBoundingBox(Mat edges, int width, int height)
    {
        using var nonZero = new Mat();
        Cv2.FindNonZero(edges, nonZero);
        if (nonZero.Empty())
            return null;

        Rect bound = Cv2.BoundingRect(nonZero);
        const int padding = 2;
        int x = Math.Max(0, bound.X - padding);
        int y = Math.Max(0, bound.Y - padding);
        int right = Math.Min(width, bound.X + bound.Width + padding);
        int bottom = Math.Min(height, bound.Y + bound.Height + padding);
        return SnapSquare(x, y, right - x, bottom - y, width, height);
    }

    private static bool RectIsPlausible(
        (int X, int Y, int W, int H) rect,
        int minSize,
        int imageWidth,
        int imageHeight)
    {
        if (rect.W < minSize || rect.H < minSize)
            return false;
        if (rect.W != rect.H)
            return false;
        if (rect.X < 0 || rect.Y < 0 || rect.X + rect.W > imageWidth || rect.Y + rect.H > imageHeight)
            return false;

        long imageArea = (long)imageWidth * imageHeight;
        long rectArea = (long)rect.W * rect.H;
        return rectArea <= imageArea * 95 / 100;
    }

    private static List<(int X, int Y, int W, int H)> DedupeRects(
        List<(int X, int Y, int W, int H)> rects,
        int tolerance = 8)
    {
        var unique = new List<(int X, int Y, int W, int H)>();
        foreach (var rect in rects)
        {
            if (!unique.Any(existing => ChebyshevDistance(rect, existing) <= tolerance))
                unique.Add(rect);
        }

        return unique;
    }

    private static int ChebyshevDistance((int X, int Y, int W, int H) a, (int X, int Y, int W, int H) b) =>
        Math.Max(
            Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)),
            Math.Max(Math.Abs(a.W - b.W), Math.Abs(a.H - b.H)));

    private static BoardCandidate? ScoreCandidate(Mat bgr, Mat edges, (int X, int Y, int W, int H) rect)
    {
        var roi = new Rect(rect.X, rect.Y, rect.W, rect.H);
        using var crop = new Mat(bgr, roi);
        using var edgeCrop = new Mat(edges, roi);
        if (crop.Empty())
            return null;

        double squareScore = 1.0 - Math.Abs(rect.W - rect.H) / (double)Math.Max(rect.W, rect.H);
        double sizeScore = Math.Min(1.0, rect.W / 320.0);
        var (patternScore, contrastScore) = CheckerPatternScore(crop);
        double gridScore = GridScore(edgeCrop);

        double confidence =
            squareScore * 0.10
            + sizeScore * 0.10
            + patternScore * 0.50
            + contrastScore * 0.15
            + gridScore * 0.15;

        return new BoardCandidate(
            rect.X,
            rect.Y,
            rect.W,
            rect.H,
            Math.Clamp(confidence, 0.0, 1.0),
            rect.W / 8.0);
    }

    private static (double Pattern, double Contrast) CheckerPatternScore(Mat crop)
    {
        using var lab = new Mat();
        Cv2.CvtColor(crop, lab, ColorConversionCodes.BGR2Lab);

        double cellWidth = crop.Width / 8.0;
        double cellHeight = crop.Height / 8.0;
        var means = new double[8, 8][];
        for (int row = 0; row < 8; row++)
        {
            for (int col = 0; col < 8; col++)
            {
                int x1 = (int)((col + 0.25) * cellWidth);
                int x2 = Math.Max(x1 + 1, (int)((col + 0.75) * cellWidth));
                int y1 = (int)((row + 0.25) * cellHeight);
                int y2 = Math.Max(y1 + 1, (int)((row + 0.75) * cellHeight));

                using var sample = new Mat(lab, new Rect(x1, y1, x2 - x1, y2 - y1));
                Scalar mean = Cv2.Mean(sample);
                means[row, col] = [mean.Val0, mean.Val1, mean.Val2];
            }
        }

        double[] lightMean = GroupMean(means, parity: 0);
        double[] darkMean = GroupMean(means, parity: 1);

        double contrast = Distance(lightMean, darkMean);
        double contrastScore = Math.Min(1.0, contrast / 45.0);

        double lightSpread = GroupSpread(means, parity: 0, lightMean);
        double darkSpread = GroupSpread(means, parity: 1, darkMean);
        double consistency = 1.0 - Math.Min(1.0, (lightSpread + darkSpread) / 70.0);

        double adjacency = Math.Min(1.0, AdjacencyDistance(means) / 40.0);
        double basePattern = Math.Clamp(consistency * 0.45 + adjacency * 0.55, 0.0, 1.0);
        double pattern = Math.Clamp(basePattern * Math.Min(1.0, contrastScore * 1.35), 0.0, 1.0);
        return (pattern, contrastScore);
    }

    private static string QuantizedKey(BoardCandidate candidate)
    {
        int q = Math.Max(8, (int)Math.Round(candidate.CellSize / 2.0));
        return string.Join(
            ':',
            candidate.Left / q,
            candidate.Top / q,
            candidate.Width / q,
            candidate.Height / q);
    }

    private static double[] GroupMean(double[,][] means, int parity)
    {
        var sum = new double[3];
        int count = 0;
        for (int row = 0; row < 8; row++)
        {
            for (int col = 0; col < 8; col++)
            {
                if ((row + col) % 2 != parity)
                    continue;

                for (int channel = 0; channel < 3; channel++)
                    sum[channel] += means[row, col][channel];
                count++;
            }
        }

        for (int channel = 0; channel < 3; channel++)
            sum[channel] /= count;
        return sum;
    }

    private static double GroupSpread(double[,][] means, int parity, double[] center)
    {
        double total = 0;
        int count = 0;
        for (int row = 0; row < 8; row++)
        {
            for (int col = 0; col < 8; col++)
            {
                if ((row + col) % 2 != parity)
                    continue;

                total += Distance(means[row, col], center);
                count++;
            }
        }

        return total / count;
    }

    private static double AdjacencyDistance(double[,][] means)
    {
        double total = 0;
        int count = 0;
        for (int row = 0; row < 8; row++)
        {
            for (int col = 0; col < 7; col++)
            {
                total += Distance(means[row, col], means[row, col + 1]);
                count++;
            }
        }

        for (int row = 0; row < 7; row++)
        {
            for (int col = 0; col < 8; col++)
            {
                total += Distance(means[row, col], means[row + 1, col]);
                count++;
            }
        }

        return total / count;
    }

    private static double Distance(double[] a, double[] b)
    {
        double d0 = a[0] - b[0];
        double d1 = a[1] - b[1];
        double d2 = a[2] - b[2];
        return Math.Sqrt(d0 * d0 + d1 * d1 + d2 * d2);
    }

    private static double GridScore(Mat edgeCrop)
    {
        int height = edgeCrop.Rows;
        int width = edgeCrop.Cols;
        double cellWidth = width / 8.0;
        double cellHeight = height / 8.0;

        double total = 0;
        int count = 0;
        for (int index = 1; index < 8; index++)
        {
            int x = (int)Math.Round(index * cellWidth);
            int y = (int)Math.Round(index * cellHeight);
            int x1 = Math.Max(0, x - 2);
            int x2 = Math.Min(width, x + 3);
            int y1 = Math.Max(0, y - 2);
            int y2 = Math.Min(height, y + 3);

            using var columnBand = new Mat(edgeCrop, new Rect(x1, 0, x2 - x1, height));
            using var rowBand = new Mat(edgeCrop, new Rect(0, y1, width, y2 - y1));
            total += Cv2.Mean(columnBand).Val0 / 255.0;
            total += Cv2.Mean(rowBand).Val0 / 255.0;
            count += 2;
        }

        return count == 0 ? 0.0 : Math.Min(1.0, total / count * 4.0);
    }
}
