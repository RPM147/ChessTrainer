using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ChessTrainer.Core.Config;

namespace ChessTrainer.App.Panel;

/// <summary>
/// Full-screen transparent window for selecting the board rectangle. Returns the
/// region in PHYSICAL pixels (converted from WPF DIPs) so it matches ScreenCapture
/// and the overlay (GUIDE Phase 10 note + Lesson 10).
/// </summary>
public partial class BoardSelectorWindow : Window
{
    private Point _startDip;
    private bool _dragging;

    public BoardSelectorWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        KeyDown += OnKeyDown;
        RootCanvas.MouseLeftButtonDown += OnMouseDown;
        RootCanvas.MouseMove += OnMouseMove;
        RootCanvas.MouseLeftButtonUp += OnMouseUp;
    }

    public BoardRegion? SelectedRegion { get; private set; }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        Canvas.SetLeft(HintBorder, 24);
        Canvas.SetTop(HintBorder, 24);

        Activate();
        Focus();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
            return;

        SelectedRegion = null;
        DialogResult = false;
        Close();
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        _startDip = e.GetPosition(RootCanvas);
        _dragging = true;

        Canvas.SetLeft(SelectionRect, _startDip.X);
        Canvas.SetTop(SelectionRect, _startDip.Y);
        SelectionRect.Width = 0;
        SelectionRect.Height = 0;
        SelectionRect.Visibility = Visibility.Visible;

        RootCanvas.CaptureMouse();
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging)
            return;

        Point current = e.GetPosition(RootCanvas);
        Canvas.SetLeft(SelectionRect, Math.Min(_startDip.X, current.X));
        Canvas.SetTop(SelectionRect, Math.Min(_startDip.Y, current.Y));
        SelectionRect.Width = Math.Abs(current.X - _startDip.X);
        SelectionRect.Height = Math.Abs(current.Y - _startDip.Y);
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging)
            return;

        _dragging = false;
        RootCanvas.ReleaseMouseCapture();

        Point end = e.GetPosition(RootCanvas);
        double dipX0 = Math.Min(_startDip.X, end.X);
        double dipY0 = Math.Min(_startDip.Y, end.Y);
        double dipX1 = Math.Max(_startDip.X, end.X);
        double dipY1 = Math.Max(_startDip.Y, end.Y);

        SelectedRegion = ToPhysicalRegion(dipX0, dipY0, dipX1, dipY1);
        DialogResult = SelectedRegion is not null;
        Close();
    }

    private BoardRegion? ToPhysicalRegion(double dipX0, double dipY0, double dipX1, double dipY1)
    {
        Matrix toDevice = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;

        Point topLeft = toDevice.Transform(new Point(Left + dipX0, Top + dipY0));
        Point bottomRight = toDevice.Transform(new Point(Left + dipX1, Top + dipY1));

        int left = (int)Math.Round(topLeft.X);
        int top = (int)Math.Round(topLeft.Y);
        int width = (int)Math.Round(bottomRight.X - topLeft.X);
        int height = (int)Math.Round(bottomRight.Y - topLeft.Y);

        if (width < 16 || height < 16)
            return null;

        return new BoardRegion(left, top, width, height);
    }
}
