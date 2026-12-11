using RevitDevKit.Core.Running;
using RevitDevKit.Localization;
using RevitDevKit.UI.Shared;
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace RevitDevKit.UI.ScriptEditor
{
    // The progress of a running script, drawn on a thread of its own. The script runs on Revit's UI thread, the one
    // Script Editor is drawn on, and a long call of it (Doc.Export, Save, a slow loop without Progress) holds that thread:
    // the editor's own status bar stands still then. This window, without a frame, lies exactly over the status bar's
    // progress while the script runs: its bar moves, its time goes on and its Cancel button takes a click whatever
    // Revit's thread is doing. The script stops at its next Progress or CheckCancel.
    //
    // A window of its own, neither a child nor owned by the editor: Windows ties a child or an owned window to its
    // parent's thread, and a click on it would wait for Revit's busy thread to reorder the windows. Instead it keeps
    // itself just above the editor in the order of windows, checking every tick; the editor cannot move while the
    // script holds its thread, so the overlay stays in place.
    internal sealed class ProgressOverlay
    {
        private const int RefreshMs = 100;
        private const int FollowMs = 15;
        private static readonly uint ProcessId = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;

        private Session _session;

        public bool IsShown => _session != null;

        // Over the given screen rectangle, in pixels, with the status bar's colours; on its own thread.
        public void Show(IntPtr owner, Int32Rect bounds, Color background, Color foreground)
        {
            if (_session != null) return;
            _session = new Session();
            _session.Start(owner, bounds, background, foreground);
        }

        // Without waiting: the overlay's thread closes the window and ends by itself.
        public void Close()
        {
            _session?.Close();
            _session = null;
        }

        // One run's window and thread: a run that ends while the next begins never closes the next one's window.
        private sealed class Session
        {
            private Dispatcher _dispatcher;
            private Window _window;
            private volatile bool _closing;
            private int _offsetLeft, _offsetRight, _offsetBottom, _height;
            private int _x, _y, _width;
            private bool _topmost;

            public void Start(IntPtr owner, Int32Rect bounds, Color background, Color foreground)
            {
                var ready = new ManualResetEventSlim();
                var thread = new Thread(() => Run(owner, bounds, background, foreground, ready))
                {
                    IsBackground = true,
                    Name = "DevKit progress"
                };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();

                // No waiting for it: the script goes on, and the window appears on its own thread a moment later.
            }

            public void Close()
            {
                _closing = true;
                try { _dispatcher?.BeginInvoke(DispatcherPriority.Send, new Action(Finish)); }
                catch { /* the thread has ended already */ }
            }

            private void Run(IntPtr owner, Int32Rect bounds, Color background, Color foreground, ManualResetEventSlim ready)
            {
                try
                {
                    _dispatcher = Dispatcher.CurrentDispatcher;
                    if (_closing) return;

                    // Where the status bar lies in the editor: the overlay keeps that place when the editor moves.
                    if (GetWindowRect(owner, out var editor))
                    {
                        _offsetLeft = bounds.X - editor.Left;
                        _offsetRight = editor.Right - bounds.X - bounds.Width;
                        _offsetBottom = editor.Bottom - bounds.Y - bounds.Height;
                    }
                    _height = bounds.Height;
                    _x = bounds.X; _y = bounds.Y; _width = bounds.Width;

                    var view = new OverlayView(background);
                    _window = new Window
                    {
                        WindowStyle = WindowStyle.None,
                        ResizeMode = ResizeMode.NoResize,
                        ShowInTaskbar = false,
                        ShowActivated = false,
                        Background = new SolidColorBrush(background),
                        Foreground = new SolidColorBrush(foreground),
                        Content = view,
                        Left = -32000,
                        Top = -32000,
                        Width = 10,
                        Height = 10
                    };
                    _window.Resources.MergedDictionaries.Add(new ResourceDictionary
                    {
                        Source = new Uri("pack://application:,,,/RevitDevKit;component/UI/Shared/Theme.xaml")
                    });
                    DevKitTheme.Attach(_window);

                    var helper = new WindowInteropHelper(_window);
                    _window.SourceInitialized += (s, e) =>
                    {
                        // Pixels, not WPF units: the rectangle was measured on the editor, which may be on a screen of
                        // another scale than this window would guess.
                        SetWindowPos(helper.Handle, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, SwpNoActivate | SwpNoZOrder);

                        // A click must not make it the active window: Windows would first ask the editor, whose thread
                        // is busy, to let go, and the overlay would wait with it. Never active, its button still clicks.
                        var style = GetWindowLongPtr(helper.Handle, GwlExStyle).ToInt64();
                        SetWindowLongPtr(helper.Handle, GwlExStyle, new IntPtr(style | WsExNoActivate | WsExToolWindow));
                    };
                    _window.Show();
                    Follow(helper.Handle, owner);

                    var follow = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(FollowMs) };
                    follow.Tick += (s, e) => { if (!_closing) Follow(helper.Handle, owner); };
                    follow.Start();

                    var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(RefreshMs) };
                    timer.Tick += (s, e) =>
                    {
                        if (_closing) Finish();
                        else
                        {
                            Follow(helper.Handle, owner);
                            view.Update(ScriptProgress.Current, ScriptProgress.IsCancelRequested);
                        }
                    };
                    timer.Start();
                    view.Update(ScriptProgress.Current, ScriptProgress.IsCancelRequested);

                    ready.Set();
                    if (_closing) Finish();
                    Dispatcher.Run();
                    timer.Stop();
                    follow.Stop();
                }
                catch (Exception ex)
                {
                    // Without the overlay the editor's own status bar still shows the progress at every Progress.
                    System.Diagnostics.Debug.WriteLine("DevKit progress overlay: " + ex.Message);
                }
                finally
                {
                    ready.Set();
                }
            }

            // Over the editor wherever it is: moved or resized while the script pumps, the overlay follows its status bar.
            // While Revit is the program in front the overlay is topmost: placed only just above the editor, Windows
            // would sort it under the editor again, which Revit's window owns, and the click would go to the editor's
            // busy thread instead. Under another program it is an ordinary window again, just above the editor.
            // Only this window is moved, so nothing waits for Revit.
            private void Follow(IntPtr overlay, IntPtr editor)
            {
                if (overlay == IntPtr.Zero || _window == null) return;

                if (!IsWindowVisible(editor) || IsIconic(editor) || !GetWindowRect(editor, out var r))
                {
                    if (_window.IsVisible) _window.Hide();
                    return;
                }
                if (!_window.IsVisible) _window.Show();

                var x = r.Left + _offsetLeft;
                var y = r.Bottom - _offsetBottom - _height;
                var width = Math.Max(1, r.Right - r.Left - _offsetLeft - _offsetRight);
                if (x != _x || y != _y || width != _width)
                {
                    _x = x; _y = y; _width = width;
                    SetWindowPos(overlay, IntPtr.Zero, x, y, width, _height, SwpNoActivate | SwpNoZOrder);
                }

                GetWindowThreadProcessId(GetForegroundWindow(), out var foregroundProcess);
                var revitInFront = foregroundProcess == ProcessId;
                if (revitInFront)
                {
                    if (!_topmost)
                    {
                        _topmost = true;
                        SetWindowPos(overlay, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
                    }
                    return;
                }

                if (_topmost)
                {
                    _topmost = false;
                    SetWindowPos(overlay, HwndNoTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
                }
                if (GetWindow(overlay, GwHwndNext) == editor) return;
                var above = GetWindow(editor, GwHwndPrev);
                if (above == overlay) return;
                SetWindowPos(overlay, above == IntPtr.Zero ? HwndTop : above, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
            }

            // On the overlay's thread: the window goes, then the thread.
            private void Finish()
            {
                try { _window?.Close(); }
                catch { /* closing already */ }
                _window = null;
                Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
            }
        }

        // What the editor's status bar shows for a running script, laid out the same, on the overlay's thread.
        private sealed class OverlayView : DockPanel
        {
            private readonly TextBlock _text;
            private readonly ProgressBar _bar;
            private readonly TextBlock _count;
            // Not a MaterialDesign button: its Ripple keeps the pressed buttons in one static list, and the editor's thread
            // would then touch this thread's button on its next mouse move, which WPF does not allow.
            private readonly Border _cancel;
            private readonly TextBlock _cancelText;
            private bool _cancelled;

            public OverlayView(Color background)
            {
                LastChildFill = false;
                Margin = new Thickness(3, 0, 3, 0);
                Background = new SolidColorBrush(background);

                _text = new TextBlock
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    MaxWidth = 260,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 0, 10, 0)
                };
                _bar = new ProgressBar { Width = 200, Height = 6, VerticalAlignment = VerticalAlignment.Center, Minimum = 0 };
                _count = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
                _count.SetResourceReference(TextBlock.ForegroundProperty, DevKitTheme.SecondaryTextKey);
                _cancelText = new TextBlock
                {
                    Text = ScriptEditorStrings.CancelRun,
                    FontSize = 12,
                    FontWeight = FontWeights.Medium,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                _cancelText.SetResourceReference(TextBlock.ForegroundProperty, "BIMPlugins.PrimaryBrush");
                _cancel = new Border
                {
                    Child = _cancelText,
                    Margin = new Thickness(10, 0, 0, 0),
                    Height = 20,
                    Padding = new Thickness(8, 0, 8, 0),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Background = Brushes.Transparent,
                    Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = ScriptEditorStrings.CancelRunToolTip
                };
                _cancel.SetResourceReference(Border.BorderBrushProperty, "BIMPlugins.PrimaryBrush");
                _cancel.MouseEnter += (s, e) => { if (!_cancelled) _cancel.Background = new SolidColorBrush(Color.FromArgb(0x22, 0x80, 0x80, 0x80)); };
                _cancel.MouseLeave += (s, e) => _cancel.Background = Brushes.Transparent;
                _cancel.MouseLeftButtonUp += (s, e) =>
                {
                    if (_cancelled) return;
                    ScriptProgress.Cancel();
                    Update(ScriptProgress.Current, true);
                };

                foreach (var child in new UIElement[] { _text, _bar, _count, _cancel })
                {
                    SetDock(child, Dock.Left);
                    Children.Add(child);
                }
            }

            public void Update(ProgressSnapshot progress, bool cancelling)
            {
                if (progress == null) return;

                _text.Text = progress.Text;
                if (progress.IsIndeterminate)
                {
                    if (!_bar.IsIndeterminate) _bar.IsIndeterminate = true;
                }
                else
                {
                    _bar.IsIndeterminate = false;
                    _bar.Maximum = progress.Maximum;
                    _bar.Value = progress.Value;
                }

                var time = Time(progress.ElapsedNow);
                if (progress.RemainingNow is TimeSpan remaining)
                    time += ", " + string.Format(ScriptEditorStrings.ProgressRemaining, Time(remaining));
                var count = progress.IsIndeterminate
                    ? (progress.Value > 0 ? progress.Value.ToString("N0") : null)
                    : progress.Value.ToString("N0") + " / " + progress.Maximum.ToString("N0");
                _count.Text = count == null ? time : count + " · " + time;

                if (cancelling && !_cancelled)
                {
                    _cancelled = true;
                    _cancel.Opacity = 0.5;
                    _cancel.Cursor = null;
                    _cancel.Background = Brushes.Transparent;
                    _cancelText.Text = ScriptEditorStrings.CancelRun + "\u2026";
                }
            }

            private static string Time(TimeSpan time) =>
                time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");
        }

        private const int GwlExStyle = -20;
        private const long WsExNoActivate = 0x08000000;
        private const long WsExToolWindow = 0x00000080;
        private const uint SwpNoZOrder = 0x0004;
        private const uint SwpNoSize = 0x0001;
        private const uint SwpNoMove = 0x0002;
        private const uint GwHwndNext = 2;
        private const uint GwHwndPrev = 3;
        private static readonly IntPtr HwndTop = IntPtr.Zero;
        private static readonly IntPtr HwndTopmost = new IntPtr(-1);
        private static readonly IntPtr HwndNoTopmost = new IntPtr(-2);

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hwnd, uint command);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hwnd);
        private const uint SwpNoActivate = 0x0010;

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    }
}
