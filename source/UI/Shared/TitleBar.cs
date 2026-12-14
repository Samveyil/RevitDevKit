using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace RevitDevKit.UI.Shared
{
    // Windows draws the title bar. Win10 20H1+ only; older versions ignore it.
    internal static class TitleBar
    {
        private const int DwmwaUseImmersiveDarkMode = 20;
        private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;
        private const int DwmwaCaptionColor = 35;
        private const uint DwmwaColorDefault = 0xFFFFFFFF;

        public static void Follow(Window window)
        {
            if (new WindowInteropHelper(window).Handle != IntPtr.Zero) Apply(window);
            else window.SourceInitialized += (s, e) => Apply(window);
        }

        public static void Apply(Window window)
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) return;

            try
            {
                var dark = DevKitTheme.IsDark ? 1 : 0;
                if (DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int)) != 0)
                    DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkModeBefore20H1, ref dark, sizeof(int));

                // 0x00BBGGRR; default gives the bar back to Windows.
                var background = ((System.Windows.Media.SolidColorBrush)DevKitTheme.GetBrush(DevKitTheme.WindowBackgroundKey)).Color;
                var caption = DevKitTheme.IsDark ? (uint)(background.R | background.G << 8 | background.B << 16) : DwmwaColorDefault;
                var windows11 = DwmSetWindowAttribute(handle, DwmwaCaptionColor, ref caption, sizeof(uint)) == 0;

                // Win10 only repaints on activation or resize, so grow by a pixel and back.
                if (!windows11 && window.IsLoaded) Nudge(handle);
            }
            catch
            {
                // dwmapi missing or refusing
            }
        }

        private static void Nudge(IntPtr handle)
        {
            if (IsZoomed(handle) || IsIconic(handle) || !GetWindowRect(handle, out var rect)) return;

            const uint flags = SwpNoMove | SwpNoZOrder | SwpNoActivate;
            var width = rect.Right - rect.Left;
            var height = rect.Bottom - rect.Top;
            SetWindowPos(handle, IntPtr.Zero, 0, 0, width + 1, height, flags);
            SetWindowPos(handle, IntPtr.Zero, 0, 0, width, height, flags);
        }

        private const uint SwpNoSize = 0x0001;
        private const uint SwpNoMove = 0x0002;
        private const uint SwpNoZOrder = 0x0004;
        private const uint SwpNoActivate = 0x0010;

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left, Top, Right, Bottom;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref uint value, int size);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hwnd);
    }
}
