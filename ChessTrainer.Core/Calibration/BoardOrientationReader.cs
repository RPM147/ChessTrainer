using System.Drawing;
using System.Drawing.Text;
using ChessTrainer.Core.Config;
using OpenCvSharp;
using OpenCvSharp.Extensions;

namespace ChessTrainer.Core.Calibration;

public static class BoardOrientationReader
{
    private const double MinSimilarity = 0.53;
    private sealed record Glyph(float[] Pixels, double Aspect);
    private static readonly Lazy<Glyph[][]> Templates = new(RenderTemplates);

    public static BoardOrientation? Read(Mat board)
    {
        if (board.Empty() || board.Depth() != MatType.CV_8U || board.Width < 200 || board.Height < 200 || board.Channels() is not (1 or 3 or 4))
            return null;

        var right = ReadColumn(board, true);
        var left = ReadColumn(board, false);
        return right is not null && left is not null && left != right ? null : right ?? left;
    }

    private static BoardOrientation? ReadColumn(Mat board, bool right)
    {
        int ascending = 0, descending = 0;
        double margin = 0;
        Span<double> scores = stackalloc double[8];
        // Lichess digits keep their size on larger boards, chess.com digits grow with the squares.
        double cell = board.Height / 8.0;
        int width = Math.Max(17, (int)(cell * 0.22)), height = Math.Max(25, (int)(cell * 0.36));
        for (int row = 0; row < 8; row++)
        {
            int top = (int)Math.Ceiling(row * board.Height / 8.0);
            using var patch = new Mat(board, new Rect(right ? board.Width - width : 0, top, width, height));
            var glyph = Extract(patch, right, cell);
            if (glyph is null)
                continue;

            double best = 0;
            for (int i = 0; i < 8; i++)
            {
                double score = 0;
                foreach (var template in Templates.Value[i])
                {
                    double similarity = 0;
                    for (int p = 0; p < glyph.Pixels.Length; p++)
                        similarity += glyph.Pixels[p] * template.Pixels[p];
                    score = Math.Max(score, similarity - 0.3 * Math.Abs(glyph.Aspect - template.Aspect));
                }
                scores[i] = score;
                best = Math.Max(best, score);
            }

            // Similar digits can be ambiguous at small sizes. Count plausible matches
            // and let the evidence across all ranks decide the direction.
            double threshold = Math.Max(MinSimilarity, best - 0.15);
            if (scores[row] >= threshold)
                ascending++;
            if (scores[7 - row] >= threshold)
                descending++;
            if (best >= MinSimilarity)
                margin += scores[row] - scores[7 - row];
        }

        if (ascending >= 5 && margin > 0.55)
            return BoardOrientation.BlackBottom;
        if (descending >= 5 && margin < -0.55)
            return BoardOrientation.WhiteBottom;
        return null;
    }

    private static Glyph? Extract(Mat patch, bool right, double cell)
    {
        using var gray = new Mat();
        if (patch.Channels() == 1)
            patch.CopyTo(gray);
        else
            Cv2.CvtColor(patch, gray, ColorConversionCodes.BGR2GRAY);

        // The local background also works on tinted last-move squares.
        gray.GetArray(out byte[] pixels);
        Array.Sort(pixels);
        double background = pixels[pixels.Length / 2];
        double contrast = Math.Max(background - pixels[8], pixels[^9] - background);
        if (contrast < 18)
            return null;
        Cv2.Absdiff(gray, Scalar.All(background), gray);
        using var mask = new Mat();
        Cv2.Threshold(gray, mask, Math.Clamp(contrast * 0.32, 13, 33), 255, ThresholdTypes.Binary);
        var contours = Cv2.FindContoursAsArray(mask, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        foreach (var contour in contours)
        {
            var box = Cv2.BoundingRect(contour);
            int inset = right ? patch.Width - box.Right : box.Left;
            int far = right ? box.Left : patch.Width - box.Right;
            if (box.Height < 6 || box.Height > Math.Max(18, cell * 0.24) || box.Width < 2 || box.Width > box.Height ||
                inset > Math.Max(8, cell * 0.09) || box.Top > Math.Max(10, cell * 0.17) ||
                far == 0 || box.Bottom == patch.Height)
                continue;
            return Normalize(gray, box);
        }
        return null;
    }

    private static Glyph Normalize(Mat gray, Rect box)
    {
        using var crop = new Mat(gray, box);
        using var sample = new Mat();
        Cv2.Resize(crop, sample, new OpenCvSharp.Size(10, 16));
        sample.GetArray(out byte[] bytes);
        float mean = (float)bytes.Average(b => (double)b);
        float[] pixels = Array.ConvertAll(bytes, b => b - mean);
        float norm = MathF.Sqrt(pixels.Sum(x => x * x));
        if (norm > 0)
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] /= norm;
        return new Glyph(pixels, (double)box.Width / box.Height);
    }

    private static Glyph[][] RenderTemplates()
    {
        var digits = Enumerable.Range(1, 8).Select(_ => new List<Glyph>()).ToArray();
        using var bitmap = new Bitmap(32, 32);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        foreach (string family in new[] { "Arial", "Segoe UI", "Verdana" })
        foreach (var style in new[] { FontStyle.Regular, FontStyle.Bold })
        foreach (int size in new[] { 11, 13, 16, 20 })
        {
            using var font = new System.Drawing.Font(family, size, style, GraphicsUnit.Pixel);
            for (int i = 0; i < digits.Length; i++)
            {
                graphics.Clear(System.Drawing.Color.Black);
                graphics.DrawString(((char)('1' + i)).ToString(), font, Brushes.White, 0, 0);
                using var image = BitmapConverter.ToMat(bitmap);
                using var gray = new Mat();
                Cv2.CvtColor(image, gray, ColorConversionCodes.BGRA2GRAY);
                using var mask = new Mat();
                Cv2.Threshold(gray, mask, 80, 255, ThresholdTypes.Binary);
                digits[i].Add(Normalize(gray, Cv2.BoundingRect(mask)));
            }
        }
        return digits.Select(list => list.ToArray()).ToArray();
    }
}
