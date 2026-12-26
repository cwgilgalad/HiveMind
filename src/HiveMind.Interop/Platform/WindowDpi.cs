using Windows.Win32;
using Windows.Win32.Foundation;

namespace HiveMind.Interop.Platform;

/// <summary>Reads how large Windows draws a window.</summary>
public static class WindowDpi
{
    private const double UnscaledDpi = 96;

    /// <summary>How many pixels one device-independent pixel is in a window; 1 when there is no such window.</summary>
    /// <param name="window">The window's handle.</param>
    public static double ScaleOf(nint window) =>
        PInvoke.GetDpiForWindow(new HWND(window)) is > 0 and var dpi ? dpi / UnscaledDpi : 1;
}
