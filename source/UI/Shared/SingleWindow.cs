using System;
using System.Windows;
using System.Windows.Interop;
using RevitDevKit.Localization;

namespace RevitDevKit.UI.Shared
{
    // One modeless window per session, showing it again brings it to front.
    internal sealed class SingleWindow<TWindow> where TWindow : Window
    {
        private TWindow _window;
        private bool _closing;

        // Closing only hides it so it reopens instantly as it was. Really closed by Close, Reopen and Revit shutdown.
        public bool HideOnClose { get; set; }

        // Runs when a hidden window is shown again.
        public Action<TWindow> Reshown { get; set; }

        public void Show(Func<TWindow> create, Action<TWindow> beforeShow = null)
        {
            if (_window != null)
            {
                beforeShow?.Invoke(_window);

                if (!_window.IsVisible)
                {
                    _window.Show();
                    Reshown?.Invoke(_window);
                }

                if (_window.WindowState == WindowState.Minimized)
                    _window.WindowState = WindowState.Normal;

                _window.Activate();
                return;
            }

            var window = create();
            beforeShow?.Invoke(window);
            window.Closed += (s, e) =>
            {
                if (_window != window) return;
                _window = null;
                RevitWindow.Activate();
            };

            if (HideOnClose)
            {
                window.Closing += (s, e) =>
                {
                    if (_closing || _window != window) return;
                    e.Cancel = true;
                    window.Hide();
                    RevitWindow.Activate();
                };
            }

            // Owned by Revit so it never hides behind it.
            try
            {
                new WindowInteropHelper(window).Owner = RevitWindow.Handle;
            }
            catch { } // cosmetic

            // Revit's loop takes Ctrl+C, Ctrl+V and Delete first. Must happen before Show.
            try
            {
                System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(window);
            }
            catch (Exception ex)
            {
                Core.Output.ConsoleOutput.Debug(string.Format(CoreStrings.KeyboardWithoutElementHost, ex.Message));
            }

            _window = window;
            window.Show();
        }

        // Rebuild in the same place, for text set at build time (language).
        public void Reopen(Func<TWindow, TWindow> recreate)
        {
            var old = _window;
            if (old == null) return;

            // Hidden: close for good, it's rebuilt next time.
            if (!old.IsVisible)
            {
                Close();
                return;
            }

            var window = recreate(old);
            var bounds = old.WindowState == WindowState.Normal ? new Rect(old.Left, old.Top, old.Width, old.Height) : old.RestoreBounds;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = bounds.Left;
            window.Top = bounds.Top;
            window.Width = bounds.Width;
            window.Height = bounds.Height;
            if (old.WindowState == WindowState.Maximized) window.WindowState = WindowState.Maximized;

            _window = null;
            Show(() => window);
            try { old.Close(); } catch { } // cosmetic
        }

        public void Close()
        {
            var window = _window;
            _window = null;

            _closing = true;
            try { window?.Close(); } catch { } // Revit may be shutting down
            finally { _closing = false; }
        }
    }
}
