using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using ChessTrainer.Core.Analysis;
using ChessTrainer.Core.Config;

namespace ChessTrainer.App.Overlay;

public partial class ArrowOverlay : Window, IBoardOverlay
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;
    private const int WsExLayered = 0x00080000;
    private const int WsExToolWindow = 0x00000080;
    private const uint WdaExcludeFromCapture = 0x00000011;

    private static readonly Brush[] MoveBrushes =
    [
        Brushes.LimeGreen,
        Brushes.DodgerBlue,
        Brushes.Red,
    ];

    private AppConfig _config;
    private Action? _drawing;
    private IReadOnlyList<string> _uncertain = [];

    public ArrowOverlay()
        : this(ConfigStore.Load())
    {
    }

    public ArrowOverlay(AppConfig config)
    {
        InitializeComponent();
        _config = ConfigStore.Normalize(config);

        Loaded += (_, _) => ConfigureVirtualScreenBounds();
        SourceInitialized += (_, _) =>
        {
            EnableClickThrough();
            KeepArrowsOutOfBoardCapture();
        };
    }

    public void DrawMoves(IReadOnlyList<string> uciMoves)
    {
        var snapshot = uciMoves.ToArray();
        QueueDrawing(() =>
        {
            int limit = Math.Min(snapshot.Length, MoveBrushes.Length);
            for (int index = limit - 1; index >= 0; index--)
            {
                if (TryParseUciMove(snapshot[index], out string from, out string to))
                    DrawArrow(SquareCenter(from), SquareCenter(to), MoveBrushes[index]);
            }
        });
    }

    public void DrawPieceHint(string square) => QueueDrawing(() => DrawHighlight(square, 1));

    public void DrawAreaHint(string pieceSquare, string targetSquare) => QueueDrawing(() =>
    {
        DrawHighlight(targetSquare, 4);
        DrawHighlight(pieceSquare, 1);
    });

    public void Clear() => QueueDrawing(null);

    public void MarkUncertain(IReadOnlyList<string> squares)
    {
        var snapshot = squares.ToArray();
        Dispatcher.BeginInvoke(() =>
        {
            _uncertain = snapshot;
            Redraw();
        });
    }

    // Always enqueue, even on the UI thread. A hotkey must not jump ahead
    // of an earlier drawing still queued by the analysis thread.
    private void QueueDrawing(Action? drawing) => Dispatcher.BeginInvoke(() =>
    {
        _drawing = drawing;
        Redraw();
    });

    private void Redraw()
    {
        ArrowCanvas.Children.Clear();
        if (_config.BoardRegion.Width > 0 && _config.BoardRegion.Height > 0)
        {
            _drawing?.Invoke();
            foreach (string square in _uncertain)
                DrawHighlight(square, 1, uncertain: true);
        }
    }

    public void SetOrientation(BoardOrientation orientation)
    {
        Dispatcher.VerifyAccess();
        _config = _config with { BoardOrientation = orientation };
        Redraw();
    }

    public void SetRegion(BoardRegion region)
    {
        Dispatcher.VerifyAccess();
        _config = _config with { BoardRegion = region };
        Redraw();
    }

    public void ReloadConfig() => Dispatcher.BeginInvoke(() =>
    {
        _config = ConfigStore.Load();
        ConfigureVirtualScreenBounds();
        Redraw();
    });

    private void DrawHighlight(string square, int cells, bool uncertain = false)
    {
        var (col, row) = ConfigHelpers.BoardCell(square, _config.BoardOrientation);
        // The two halves of each axis stay aligned after rotating the board.
        col -= col % cells;
        row -= row % cells;
        Point start = BoardPoint(col, row);
        Point end = BoardPoint(col + cells, row + cells);
        bool area = cells == 4;
        var border = new Rectangle
        {
            Width = end.X - start.X,
            Height = end.Y - start.Y,
            Stroke = uncertain ? Brushes.Orange : area ? Brushes.DeepSkyBlue : Brushes.LimeGreen,
            Fill = area ? new SolidColorBrush(Color.FromArgb(55, 0, 170, 255)) : null,
            StrokeThickness = area ? 3 : 5,
            RadiusX = area ? 0 : 10,
            RadiusY = area ? 0 : 10,
            IsHitTestVisible = false,
        };
        if (uncertain)
        {
            border.StrokeThickness = 3;
            border.StrokeDashArray = new DoubleCollection { 3, 2 };
        }
        Canvas.SetLeft(border, start.X);
        Canvas.SetTop(border, start.Y);
        ArrowCanvas.Children.Add(border);
    }

    private void ConfigureVirtualScreenBounds()
    {
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;
    }

    private void EnableClickThrough()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        nint style = GetWindowLongPtr(hwnd, GwlExStyle);
        style |= WsExTransparent | WsExLayered | WsExToolWindow;
        SetWindowLongPtr(hwnd, GwlExStyle, style);
    }

    /// <summary>
    /// The board is read from the screen, so our own arrows would be read as part
    /// of it: an arrowhead on an empty square looks like an unknown piece. As a side
    /// effect arrows are also missing from screenshots and recordings.
    /// Needs Windows 10 2004; older versions ignore it and keep working as before.
    /// </summary>
    private void KeepArrowsOutOfBoardCapture() =>
        _ = SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, WdaExcludeFromCapture);

    private Point SquareCenter(string square)
    {
        var (col, row) = ConfigHelpers.BoardCell(square, _config.BoardOrientation);
        return BoardPoint(col + 0.5, row + 0.5);
    }

    private Point BoardPoint(double col, double row)
    {
        var region = _config.BoardRegion;
        return PhysicalScreenToOverlayPoint(region.Left + col * region.Width / 8, region.Top + row * region.Height / 8);
    }

    private Point PhysicalScreenToOverlayPoint(double physicalX, double physicalY)
    {
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is not null)
        {
            Point dipScreen = source.CompositionTarget.TransformFromDevice.Transform(new Point(physicalX, physicalY));
            return new Point(dipScreen.X - Left, dipScreen.Y - Top);
        }

        return new Point(physicalX - Left, physicalY - Top);
    }

    private void DrawArrow(Point start, Point end, Brush brush)
    {
        var vector = end - start;
        if (vector.Length < 1)
            return;

        vector.Normalize();
        var perpendicular = new Vector(-vector.Y, vector.X);
        const double arrowHeadLength = 22;
        const double arrowHeadWidth = 14;

        Point headBase = end - vector * arrowHeadLength;
        var line = new Line
        {
            X1 = start.X,
            Y1 = start.Y,
            X2 = headBase.X,
            Y2 = headBase.Y,
            Stroke = brush,
            StrokeThickness = 7,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Opacity = 0.9,
            IsHitTestVisible = false,
        };

        var head = new Polygon
        {
            Fill = brush,
            Opacity = 0.9,
            IsHitTestVisible = false,
            Points = new PointCollection
            {
                end,
                headBase + perpendicular * arrowHeadWidth,
                headBase - perpendicular * arrowHeadWidth,
            },
        };

        ArrowCanvas.Children.Add(line);
        ArrowCanvas.Children.Add(head);
    }

    private static bool TryParseUciMove(string move, out string from, out string to)
    {
        from = string.Empty;
        to = string.Empty;

        if (move.Length < 4)
            return false;

        from = move[..2];
        to = move[2..4];
        return IsSquare(from) && IsSquare(to);
    }

    private static bool IsSquare(string square) =>
        square.Length == 2
        && square[0] is >= 'a' and <= 'h'
        && square[1] is >= '1' and <= '8';

    private static nint GetWindowLongPtr(nint hwnd, int index) =>
        IntPtr.Size == 8
            ? GetWindowLongPtr64(hwnd, index)
            : GetWindowLong32(hwnd, index);

    private static nint SetWindowLongPtr(nint hwnd, int index, nint newLong) =>
        IntPtr.Size == 8
            ? SetWindowLongPtr64(hwnd, index, newLong)
            : SetWindowLong32(hwnd, index, newLong);

    [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
    private static extern int GetWindowLong32(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
    private static extern int SetWindowLong32(nint hWnd, int nIndex, nint dwNewLong);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
    private static extern nint GetWindowLongPtr64(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
    private static extern nint SetWindowLongPtr64(nint hWnd, int nIndex, nint dwNewLong);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowDisplayAffinity(nint hWnd, uint dwAffinity);
}
