using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ChessTrainer.App.Panel;

public partial class GameWindow
{
    private void Plot_Resized(object sender, SizeChangedEventArgs e) => DrawPlot();

    private void Plot_Click(object sender, MouseButtonEventArgs e)
    {
        if (_selected?.Analysis is { } points && Plot.ActualWidth > 0)
            GoTo((int)Math.Round((e.GetPosition(Plot).X - 4) / Math.Max(1, Plot.ActualWidth - 8) * (points.Count - 1)));
    }

    private void DrawPlot()
    {
        Plot.Children.Clear();
        var points = _selected?.Analysis;
        Plot.Cursor = points is null ? Cursors.Arrow : Cursors.Hand;
        double width = Plot.ActualWidth;
        double height = Plot.ActualHeight;
        if (width <= 0 || height <= 0)
            return;
        Plot.Children.Add(new Line { X2 = width, Y1 = height / 2, Y2 = height / 2,
            Stroke = Brushes.LightSlateGray, StrokeDashArray = [4, 4] });
        if (points is null)
            return;

        double X(int index) => points.Count == 1 ? width / 2 : 4 + (width - 8) * index / (points.Count - 1);
        double Y(double chance) => 4 + (height - 8) * (1 - chance / 100);
        Plot.Children.Add(new Line { X1 = X(_ply), X2 = X(_ply), Y2 = height, Stroke = Brushes.SlateGray });
        Polyline? segment = null;
        foreach (var point in points)
        {
            if (point.WhiteChance is not double chance)
            {
                segment = null;
                continue;
            }

            if (segment is null)
            {
                segment = new Polyline { Stroke = (Brush)FindResource("Accent"), StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
                Plot.Children.Add(segment);
            }
            double x = X(point.Ply), y = Y(chance);
            segment.Points.Add(new Point(x, y));
            if (point.Ply != _ply && !point.MissedMate && !point.IsError && segment.Points.Count > 1)
                continue;
            double size = point.Ply == _ply ? 9 : 6;
            var dot = new Ellipse
            {
                Width = size, Height = size,
                Fill = point.MissedMate ? Brushes.MediumOrchid : point.IsError ? Brushes.OrangeRed : segment.Stroke,
                Stroke = Brushes.White, ToolTip = $"{point.Review?.San ?? Ui.T($"Ply {point.Ply}", $"Yarım hamle {point.Ply}")}   {Ui.Translate(point.Score)}"
            };
            Canvas.SetLeft(dot, x - size / 2);
            Canvas.SetTop(dot, y - size / 2);
            Plot.Children.Add(dot);
        }
    }
}
