using System.Drawing;
using System.Drawing.Text;
using ChessTrainer.Core.Calibration;
using ChessTrainer.Core.Config;
using OpenCvSharp;
using OpenCvSharp.Extensions;
using Color = System.Drawing.Color;

namespace ChessTrainer.Tests;

public class BoardOrientationReaderTests
{
    [Theory]
    [InlineData(403, "Tahoma", 12, false, 0)]
    [InlineData(403, "Consolas", 12, true, 2)]
    [InlineData(512, "Calibri", 15, true, 1)]
    [InlineData(721, "Trebuchet MS", 16, false, 2)]
    [InlineData(944, "Microsoft Sans Serif", 19, true, 0)]
    [InlineData(944, "Tahoma", 27, true, 0)]
    [InlineData(1500, "Tahoma", 42, true, 2)]
    public void Reads_both_columns_with_highlights_pieces_blur_and_two_missing_ranks(
        int size, string family, int em, bool bold, int theme)
    {
        foreach (var orientation in Enum.GetValues<BoardOrientation>())
        foreach (bool right in new[] { false, true })
        {
            using var board = Board(orientation, size, family, em, bold, theme, right, omitTwo: true);
            Cv2.GaussianBlur(board, board, new OpenCvSharp.Size(3, 3), 0.65);
            Assert.Equal(orientation, BoardOrientationReader.Read(board));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("abcdefgh")]
    [InlineData("8765")]
    [InlineData("88888888")]
    public void Requires_a_clear_sequence(string ranks)
    {
        using var board = Board(BoardOrientation.WhiteBottom, ranks: ranks);
        Assert.Null(BoardOrientationReader.Read(board));
    }

    [Fact]
    public void Rejects_noise_and_wood_grain()
    {
        using var noise = new Mat(604, 604, MatType.CV_8UC3);
        Cv2.Randu(noise, 0, 255);
        Assert.Null(BoardOrientationReader.Read(noise));
        using var grain = new Mat();
        Cv2.GaussianBlur(noise, grain, new OpenCvSharp.Size(31, 3), 8, 0.8);
        Assert.Null(BoardOrientationReader.Read(grain));
    }

    internal static Mat Board(BoardOrientation orientation, int size = 640, string family = "Tahoma",
        int em = 16, bool bold = true, int theme = 0, bool right = true, bool omitTwo = false, string? ranks = null)
    {
        using var bitmap = new Bitmap(size, size);
        using var g = Graphics.FromImage(bitmap);
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        using var font = new System.Drawing.Font(family, em, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        using var light = new SolidBrush(theme == 1 ? Color.AliceBlue : Color.FromArgb(240, 217, 181));
        using var dark = new SolidBrush(theme switch
        {
            1 => Color.SteelBlue,
            2 => Color.FromArgb(118, 150, 86),
            _ => Color.FromArgb(181, 136, 99)
        });
        using var format = new StringFormat { Alignment = right ? StringAlignment.Far : StringAlignment.Near };
        ranks ??= orientation == BoardOrientation.BlackBottom ? "12345678" : "87654321";
        for (int row = 0; row < 8; row++)
        for (int col = 0; col < 8; col++)
        {
            int x = col * size / 8, y = row * size / 8, cell = size / 8;
            bool white = (row + col) % 2 == 0;
            Brush label = white ? dark : light;
            g.FillRectangle(white ? light : dark, x, y, cell + 1, cell + 1);
            if (row is 2 or 5)
            {
                using var tint = new SolidBrush(Color.FromArgb(70, Color.Yellow));
                g.FillRectangle(tint, x, y, cell + 1, cell + 1);
            }
            if (row is 0 or 1 or 6 or 7)
                g.FillEllipse(row < 2 ? Brushes.Black : Brushes.White, x + cell / 5, y + cell / 5, cell * 3 / 5, cell * 3 / 4);
            if (row == 7)
                g.DrawString(((char)('a' + col)).ToString(), font, label, x + 2, size - em - 5);
            if (col == (right ? 7 : 0) && row < ranks.Length && !(omitTwo && row is 1 or 6))
                g.DrawString(ranks[row].ToString(), font, label, right ? size - 1 : 1, y, format);
        }
        return BitmapConverter.ToMat(bitmap);
    }
}
