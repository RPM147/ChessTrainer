using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ChessTrainer.Core.Chess;

namespace ChessTrainer.App.Panel;

internal static class BoardDiagram
{
    private static readonly Brush Light = new SolidColorBrush(Color.FromRgb(233, 235, 217));
    private static readonly Brush Dark = new SolidColorBrush(Color.FromRgb(101, 143, 127));
    private static readonly Brush Highlight = new SolidColorBrush(Color.FromRgb(240, 205, 110));
    private static readonly FontFamily Symbols = new("Segoe UI Symbol");

    public static void Draw(UniformGrid board, string placement, bool flipped, string? uci = null,
        Action<string>? choose = null, string? selected = null, IReadOnlySet<string>? targets = null)
    {
        var squares = GameLogic.PlacementToSquares(placement);
        board.Children.Clear();
        for (int i = 0; i < 64; i++)
        {
            int index = flipped ? 63 - i : i;
            char file = (char)('a' + index % 8);
            char rank = (char)('8' - index / 8);
            string name = $"{file}{rank}";
            bool light = (i / 8 + i % 8) % 2 == 0;
            bool last = uci is not null && (uci[..2] == name || uci[2..4] == name);
            var square = new Grid { Background = last ? Highlight : light ? Light : Dark, ToolTip = name };
            if (targets?.Contains(name) == true)
                square.Background = Brushes.Khaki;
            if (name == selected)
                square.Background = Brushes.SkyBlue;
            if (choose is not null)
            {
                square.Cursor = Cursors.Hand;
                square.MouseLeftButtonDown += (_, _) => choose(name);
            }
            board.Children.Add(square);
            if (squares[name] is char piece)
            {
                int kind = "kqrbnp".IndexOf(char.ToLowerInvariant(piece));
                // Layer the outline over a solid glyph so white pieces stay opaque on dark squares.
                bool white = char.IsUpper(piece);
                square.Children.Add(Glyph((char)('♚' + kind), white ? Brushes.White : Brushes.Black));
                if (white)
                    square.Children.Add(Glyph((char)('♔' + kind), Brushes.Black));
            }
            if (i >= 56 || i % 8 == 0)
            {
                var ink = square.Background == Dark ? Brushes.White : Brushes.DarkSlateGray;
                if (i % 8 == 0)
                    square.Children.Add(Label(rank, ink, HorizontalAlignment.Left, VerticalAlignment.Top));
                if (i >= 56)
                    square.Children.Add(Label(file, ink, HorizontalAlignment.Right, VerticalAlignment.Bottom));
            }
        }

        static TextBlock Label(char c, Brush ink, HorizontalAlignment x, VerticalAlignment y) => new()
        {
            Text = c.ToString(), Foreground = ink, HorizontalAlignment = x, VerticalAlignment = y,
            FontSize = 12, FontWeight = FontWeights.Bold, Margin = new Thickness(2, 0, 2, 0)
        };

        static TextBlock Glyph(char glyph, Brush color) => new()
        {
            Text = glyph.ToString(), FontSize = 46, FontFamily = Symbols, Foreground = color,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
        };
    }
}
