using OpenCvSharp;

namespace ChessTrainer.Core.Calibration;

/// <summary>
/// Finds boards by their evenly spaced square boundaries. Unlike contours, this
/// does not need the board to stand apart from the page around it.
/// </summary>
internal static class BoardGrid
{
    private const double MinSupport = 0.55;
    private const int MinMatchingSquares = 52;
    private const int MinMatchingPerLine = 5;
    private const int MaxLinesPerSize = 10;

    private readonly record struct Fit(double Left, double Top, double Cell, double Support, int Matching)
    {
        public double Score => Matching / 64.0 + Support;
    }

    public static List<BoardCandidate> Find(Mat bgr, int minSize)
    {
        using var gray = new Mat();
        Cv2.CvtColor(bgr, gray, ColorConversionCodes.BGR2GRAY);
        using Mat vertical = Boundaries(gray, vertical: true);
        using Mat horizontal = Boundaries(gray, vertical: false);
        int[] columns = Project(vertical, new Rect(0, 0, bgr.Width, bgr.Height), byColumn: true);
        int[] rows = Project(horizontal, new Rect(0, 0, bgr.Width, bgr.Height), byColumn: false);

        using var lab = new Mat();
        Cv2.CvtColor(bgr, lab, ColorConversionCodes.BGR2Lab);
        using var integral = new Mat();
        Cv2.Integral(lab, integral, MatType.CV_32S);

        var fits = new List<Fit>();
        double maxCell = Math.Min(bgr.Width, bgr.Height) / 8.0;
        for (double cell = Math.Max(8, minSize / 8.0); cell <= maxCell; cell += 0.25)
        {
            var tops = Combs(rows, cell);
            if (tops.Count == 0)
                continue;
            foreach (var (left, leftSupport) in Combs(columns, cell))
            {
                foreach (var (top, topSupport) in tops)
                {
                    int matching = MatchingSquares(integral, left, top, cell);
                    if (matching >= MinMatchingSquares)
                        fits.Add(new Fit(left, top, cell, (leftSupport + topSupport) / 2, matching));
                }
            }
        }

        var found = new List<BoardCandidate>();
        foreach (var fit in fits.OrderByDescending(fit => fit.Score))
        {
            var rough = ToRect(fit.Left, fit.Top, fit.Cell, bgr);
            if (found.Any(board => Overlap(rough, new Rect(board.Left, board.Top, board.Width, board.Height)) > 0.4))
                continue;

            var (left, cellX) = Refine(Project(vertical, rough, byColumn: true), fit.Left, fit.Cell);
            var (top, cellY) = Refine(Project(horizontal, rough, byColumn: false), fit.Top, fit.Cell);
            var board = ToRect(left, top, (cellX + cellY) / 2, bgr);
            double size = Math.Min(1.0, board.Width / (0.6 * Math.Min(bgr.Width, bgr.Height)));
            double confidence = fit.Matching / 64.0 * 0.6 + Math.Min(1.0, fit.Support) * 0.2 + size * 0.2;
            found.Add(new BoardCandidate(board.X, board.Y, board.Width, board.Height, confidence, board.Width / 8.0));
        }
        return found;
    }

    public static double Overlap(Rect a, Rect b)
    {
        Rect common = a.Intersect(b);
        double area = (double)common.Width * common.Height;
        return area / ((double)a.Width * a.Height + (double)b.Width * b.Height - area);
    }

    // Marks long, straight brightness steps. A mark at x is the boundary between x - 1 and x.
    private static Mat Boundaries(Mat gray, bool vertical)
    {
        var along = vertical ? new Size(1, 9) : new Size(9, 1);
        using var smooth = new Mat();
        Cv2.Blur(gray, smooth, along);
        var marks = new Mat(gray.Size(), MatType.CV_8UC1, Scalar.Black);
        int dx = vertical ? 1 : 0, dy = vertical ? 0 : 1;
        var size = new Size(gray.Width - dx, gray.Height - dy);
        using (var current = new Mat(smooth, new Rect(new Point(dx, dy), size)))
        using (var previous = new Mat(smooth, new Rect(new Point(0, 0), size)))
        using (var step = new Mat())
        using (var target = new Mat(marks, new Rect(new Point(dx, dy), size)))
        {
            Cv2.Absdiff(current, previous, step);
            Cv2.Threshold(step, target, 7, 1, ThresholdTypes.Binary);
        }
        using var line = Cv2.GetStructuringElement(MorphShapes.Rect, along);
        Cv2.MorphologyEx(marks, marks, MorphTypes.Open, line);
        return marks;
    }

    // Counts marks per column (or row) of an area, indexed in image coordinates.
    private static int[] Project(Mat marks, Rect area, bool byColumn)
    {
        using var part = new Mat(marks, area);
        using var sums = new Mat();
        Cv2.Reduce(part, sums, byColumn ? ReduceDimension.Row : ReduceDimension.Column, ReduceTypes.Sum, MatType.CV_32S);
        var result = new int[(byColumn ? marks.Width : marks.Height) + 1];
        int offset = byColumn ? area.X : area.Y;
        for (int index = 0; index < (byColumn ? area.Width : area.Height); index++)
            result[offset + index] = byColumn ? sums.At<int>(0, index) : sums.At<int>(index, 0);
        return result;
    }

    // Positions where the seven inner boundaries of an eight-square line all have support.
    private static List<(double Start, double Support)> Combs(int[] projection, double cell)
    {
        int length = projection.Length - 1;
        int last = (int)Math.Floor(length - cell * 8);
        double expected = cell * 8;
        var support = new double[Math.Max(0, last + 1)];
        for (int start = 0; start <= last; start++)
        {
            double total = 0;
            for (int index = 1; index < 8; index++)
            {
                int at = (int)Math.Round(start + index * cell);
                int marks = Math.Max(projection[at], Math.Max(projection[at - 1], projection[at + 1]));
                total += Math.Min(1.0, marks / expected);
            }
            support[start] = total / 7;
        }

        var peaks = new List<(double, double)>();
        for (int start = 0; start <= last; start++)
        {
            double value = support[start];
            if (value >= MinSupport
                && (start == 0 || value >= support[start - 1]) && (start == last || value >= support[start + 1]))
                peaks.Add((start, value));
        }
        return peaks.OrderByDescending(peak => peak.Item2).Take(MaxLinesPerSize).ToList();
    }

    // Counts squares whose corners, which pieces leave free, have the color their place on a board requires.
    private static int MatchingSquares(Mat integral, double left, double top, double cell)
    {
        var colors = new double[64][];
        int patch = Math.Max(2, (int)(cell * 0.10));
        double near = cell * 0.06, far = cell * 0.94 - patch;
        var samples = new double[4];
        for (int square = 0; square < 64; square++)
        {
            double x = left + square % 8 * cell, y = top + square / 8 * cell;
            Vec3d[] corners =
            [
                Mean(integral, x + near, y + near, patch), Mean(integral, x + far, y + near, patch),
                Mean(integral, x + near, y + far, patch), Mean(integral, x + far, y + far, patch)
            ];
            colors[square] = new double[3];
            for (int channel = 0; channel < 3; channel++)
            {
                for (int corner = 0; corner < 4; corner++)
                    samples[corner] = corners[corner][channel];
                Array.Sort(samples);
                colors[square][channel] = (samples[1] + samples[2]) / 2;
            }
        }

        double[] first = Median(colors, 0), second = Median(colors, 1);
        double[] axis = [second[0] - first[0], second[1] - first[1], second[2] - first[2]];
        double contrast = Math.Sqrt(axis.Sum(value => value * value));
        if (contrast < 10)
            return 0;

        int matching = 0;
        Span<int> rows = stackalloc int[8], columns = stackalloc int[8];
        for (int square = 0; square < 64; square++)
        {
            int row = square / 8, column = square % 8;
            double along = 0, distance = 0;
            for (int channel = 0; channel < 3; channel++)
                along += (colors[square][channel] - first[channel]) * axis[channel];
            along /= contrast * contrast;
            for (int channel = 0; channel < 3; channel++)
                distance += Math.Pow(colors[square][channel] - first[channel] - along * axis[channel], 2);
            int expected = (row + column) % 2;
            // A move highlight tints a square but keeps it on its side of the middle.
            if (Math.Abs(along - expected) >= 0.45 || Math.Sqrt(distance) > contrast * 0.8 + 10)
                continue;
            matching++;
            rows[row]++;
            columns[column]++;
        }

        // A grid shifted by one square matches everywhere except along one edge.
        for (int line = 0; line < 8; line++)
        {
            if (rows[line] < MinMatchingPerLine || columns[line] < MinMatchingPerLine)
                return 0;
        }
        return matching;
    }

    private static double[] Median(double[][] colors, int parity)
    {
        var result = new double[3];
        for (int channel = 0; channel < 3; channel++)
        {
            var values = Enumerable.Range(0, 64).Where(square => (square / 8 + square % 8) % 2 == parity)
                .Select(square => colors[square][channel]).Order().ToArray();
            result[channel] = (values[15] + values[16]) / 2;
        }
        return result;
    }

    private static Vec3d Mean(Mat integral, double x, double y, int size)
    {
        int left = (int)Math.Round(x), top = (int)Math.Round(y);
        var a = integral.At<Vec3i>(top, left);
        var b = integral.At<Vec3i>(top, left + size);
        var c = integral.At<Vec3i>(top + size, left);
        var d = integral.At<Vec3i>(top + size, left + size);
        double area = size * size;
        return new Vec3d(
            (d.Item0 - b.Item0 - c.Item0 + a.Item0) / area,
            (d.Item1 - b.Item1 - c.Item1 + a.Item1) / area,
            (d.Item2 - b.Item2 - c.Item2 + a.Item2) / area);
    }

    // Least-squares line through the boundaries actually present inside the board.
    private static (double Start, double Cell) Refine(int[] projection, double start, double cell)
    {
        var points = new List<(int Index, double Position)>();
        for (int index = 1; index < 8; index++)
        {
            int center = (int)Math.Round(start + index * cell);
            double weight = 0, sum = 0;
            for (int at = Math.Max(0, center - 3); at <= Math.Min(projection.Length - 1, center + 3); at++)
            {
                weight += projection[at];
                sum += (double)projection[at] * at;
            }
            if (weight >= cell * 2)
                points.Add((index, sum / weight));
        }
        if (points.Count < 4)
            return (start, cell);

        double meanIndex = points.Average(point => point.Index), meanPosition = points.Average(point => point.Position);
        double fitted = points.Sum(point => (point.Index - meanIndex) * (point.Position - meanPosition))
            / points.Sum(point => Math.Pow(point.Index - meanIndex, 2));
        return Math.Abs(fitted - cell) > 1 ? (start, cell) : (meanPosition - meanIndex * fitted, fitted);
    }

    private static Rect ToRect(double left, double top, double cell, Mat image)
    {
        int side = Math.Min((int)Math.Round(cell * 8), Math.Min(image.Width, image.Height));
        return new Rect(
            Math.Clamp((int)Math.Round(left), 0, image.Width - side),
            Math.Clamp((int)Math.Round(top), 0, image.Height - side), side, side);
    }
}
