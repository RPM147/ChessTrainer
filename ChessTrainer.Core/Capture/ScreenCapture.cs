using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using ChessTrainer.Core.Config;
using OpenCvSharp;
using OpenCvSharp.Extensions;
using DrawingBitmap = System.Drawing.Bitmap;
using DrawingSize = System.Drawing.Size;

namespace ChessTrainer.Core.Capture;

public static class ScreenCapture
{
    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;

    private static int _dpiGuardLogged;

    public static Mat CaptureRegion(BoardRegion region)
    {
        ValidateRegion(region);
        WarnIfProcessIsNotDpiAware();

        using var bitmap = new DrawingBitmap(region.Width, region.Height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(
                region.Left,
                region.Top,
                0,
                0,
                new DrawingSize(region.Width, region.Height),
                CopyPixelOperation.SourceCopy);
        }

        return BitmapToBgrMat(bitmap);
    }

    public static (Mat Image, int Left, int Top) CaptureFullScreen()
    {
        WarnIfProcessIsNotDpiAware();

        int left = GetSystemMetrics(SmXVirtualScreen);
        int top = GetSystemMetrics(SmYVirtualScreen);
        int width = GetSystemMetrics(SmCxVirtualScreen);
        int height = GetSystemMetrics(SmCyVirtualScreen);
        if (width <= 0 || height <= 0)
            throw new InvalidOperationException("Virtual screen bounds are not available.");

        var image = CaptureRegion(new BoardRegion(left, top, width, height));
        return (image, left, top);
    }

    public static void DumpRegion(BoardRegion region, string outPath)
    {
        using var image = CaptureRegion(region);
        ImageIo.Write(outPath, image);
    }

    public static bool ProcessIsDpiAware()
    {
        try
        {
            int result = GetProcessDpiAwareness(IntPtr.Zero, out var awareness);
            return result == 0 && awareness != ProcessDpiAwareness.ProcessDpiUnaware;
        }
        catch (DllNotFoundException)
        {
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            return true;
        }
    }

    private static void WarnIfProcessIsNotDpiAware()
    {
        if (ProcessIsDpiAware())
            return;

        if (Interlocked.Exchange(ref _dpiGuardLogged, 1) == 0)
        {
            Trace.TraceWarning(
                "ChessTrainer process is not DPI-aware. Capture coordinates and overlay coordinates may drift on scaled displays.");
        }
    }

    private static Mat BitmapToBgrMat(DrawingBitmap bitmap)
    {
        using var source = BitmapConverter.ToMat(bitmap);
        if (source.Empty())
            throw new InvalidOperationException("Captured bitmap converted to an empty Mat.");

        if (source.Channels() == 4)
        {
            var bgr = new Mat();
            Cv2.CvtColor(source, bgr, ColorConversionCodes.BGRA2BGR);
            return bgr;
        }

        if (source.Channels() == 1)
        {
            var bgr = new Mat();
            Cv2.CvtColor(source, bgr, ColorConversionCodes.GRAY2BGR);
            return bgr;
        }

        return source.Clone();
    }

    private static void ValidateRegion(BoardRegion region)
    {
        if (region.Width <= 0)
            throw new ArgumentOutOfRangeException(nameof(region), region.Width, "Region width must be positive.");

        if (region.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(region), region.Height, "Region height must be positive.");
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("shcore.dll")]
    private static extern int GetProcessDpiAwareness(IntPtr hprocess, out ProcessDpiAwareness value);

    private enum ProcessDpiAwareness
    {
        ProcessDpiUnaware = 0,
        ProcessSystemDpiAware = 1,
        ProcessPerMonitorDpiAware = 2,
    }
}
