using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace NpsPilot.Infrastructure;

/// <summary>
/// Clips a borderless window to a rounded rectangle while it is restored.
/// Maximized windows stay square so they continue to fill the work area.
/// </summary>
public static class WindowCorners
{
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public static void Attach(Window window, double radius = 16)
    {
        void Apply()
        {
            if (!window.IsLoaded) return;
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            if (window.WindowState != WindowState.Normal)
            {
                SetWindowRgn(hwnd, IntPtr.Zero, true);
                return;
            }

            var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(window);
            var width = Math.Max(1, (int)Math.Round(window.ActualWidth * dpi.DpiScaleX));
            var height = Math.Max(1, (int)Math.Round(window.ActualHeight * dpi.DpiScaleY));
            var rounded = Math.Max(1, (int)Math.Round(radius * dpi.DpiScaleX));
            var region = CreateRoundRectRgn(0, 0, width + 1, height + 1, rounded * 2, rounded * 2);
            SetWindowRgn(hwnd, region, true);

            // Windows 11's system corner preference is a nicer fallback for
            // shadows and hit-testing; harmless on systems that reject it.
            try
            {
                var preference = DwmwcpRound;
                DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref preference, sizeof(int));
            }
            catch
            {
                // Windows 10 does not support this attribute.
            }
        }

        window.SourceInitialized += (_, _) => Apply();
        window.SizeChanged += (_, _) => Apply();
        window.StateChanged += (_, _) => Apply();
        window.Loaded += (_, _) => Apply();
    }
}
