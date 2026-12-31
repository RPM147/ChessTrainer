using System.Runtime.InteropServices;
using ChessTrainer.Core.Config;

namespace ChessTrainer.App;

/// <summary>
/// Detects when the calibrated board region sits on a monitor whose DPI
/// differs from the primary monitor's. The overlay converts physical pixels
/// with a single per-window transform, so arrows drift in that setup — a
/// known limitation surfaced as a one-time warning (FIX Phase 4.4).
/// </summary>
internal static class MonitorDpiProbe
{
    private const uint MonitorDefaultToNearest = 2;
    private const int MdtEffectiveDpi = 0;

    public static bool RegionDpiDiffersFromPrimary(BoardRegion region)
    {
        try
        {
            var regionCenter = new NativePoint(
                region.Left + region.Width / 2,
                region.Top + region.Height / 2);
            nint regionMonitor = MonitorFromPoint(regionCenter, MonitorDefaultToNearest);
            nint primaryMonitor = MonitorFromPoint(new NativePoint(0, 0), MonitorDefaultToNearest);
            if (regionMonitor == primaryMonitor)
                return false;

            if (GetDpiForMonitor(regionMonitor, MdtEffectiveDpi, out uint regionDpi, out _) != 0
                || GetDpiForMonitor(primaryMonitor, MdtEffectiveDpi, out uint primaryDpi, out _) != 0)
            {
                return false;
            }

            return regionDpi != primaryDpi;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Older Windows without shcore: skip the warning rather than fail.
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct NativePoint(int x, int y)
    {
        public readonly int X = x;
        public readonly int Y = y;
    }

    [DllImport("user32.dll")]
    private static extern nint MonitorFromPoint(NativePoint pt, uint dwFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(nint hmonitor, int dpiType, out uint dpiX, out uint dpiY);
}
