using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using RevitDevKit.Localization;

namespace RevitDevKit.UI.Shared
{
    // One modeless window per Revit session: showing it again brings the open one to front.
    internal sealed class SingleWindow<TWindow> where TWindow : Window
    {
        private TWindow _window;
        private bool _closing;

        // Closed by the user or by the code, the window is only hidden, and showing it again brings it back as it was
        // instead of building it anew: a window with many controls opens at once the second time. It is really closed
        // by Close, by Reopen and when Revit shuts down.
        public bool HideOnClose { get; set; }

        // Runs when a hidden window is shown again, as its constructor ran when it was built.
        public Action<TWindow> Reshown { get; set; }

        // beforeShow runs for both an already open window and a newly created one.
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
                if (_window == window) _window = null;
            };

            if (HideOnClose)
            {
                window.Closing += (s, e) =>
                {
                    if (_closing || _window != window) return;
                    e.Cancel = true;
                    window.Hide();
                };
            }

            // Owned by Revit's main window so it never hides behind it.
            try
            {
                new WindowInteropHelper(window).Owner = Process.GetCurrentProcess().MainWindowHandle;
            }
            catch { } // owning the window is cosmetic

            // A modeless window gets its keys through Revit's message loop, which takes its own shortcuts first:
            // Ctrl+C, Ctrl+V and Delete would copy and delete elements instead of editing text. This passes the
            // window's keys to it first. It must come before Show.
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

        // The open window replaced by a new one in the same place and size, for text that changes only when a window
        // is built (the language). recreate builds it from the old one, which closes after the new one shows.
        public void Reopen(Func<TWindow, TWindow> recreate)
        {
            var old = _window;
            if (old == null) return;

            // Hidden: closed for good, and built in the new language the next time it is shown.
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
            try { old.Close(); } catch { } // closing the old one is cosmetic; no longer _window, it is not hidden
        }

        public void Close()
        {
            var window = _window;
            _window = null;

            _closing = true;
            try { window?.Close(); } catch { } // Revit may already be shutting down
            finally { _closing = false; }
        }
    }
}
