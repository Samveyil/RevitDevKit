using BIMPlugins.ExtStorage;
using System;
using System.Runtime.InteropServices;

namespace RevitDevKit.UI.Shared
{
    internal static class RevitWindow
    {
        // Process.MainWindowHandle may be a tooltip, owned windows would close with it
        public static IntPtr Handle => RevitAPI.UIApplication.MainWindowHandle;

        // After closing our window, or another program may come to front
        public static void Activate() => SetForegroundWindow(Handle);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);
    }
}
