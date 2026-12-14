using RevitDevKit.Core.Output;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Interop;
using System.Windows.Threading;

namespace RevitDevKit.Core.Running
{
    public sealed class ProgressSnapshot
    {
        public string Text { get; internal set; }
        public double Value { get; internal set; }
        public double Maximum { get; internal set; }
        public bool IsIndeterminate => Maximum <= 0;
        public TimeSpan Elapsed { get; internal set; }

        // Stopwatch timestamp. The overlay counts time itself, also during one long call.
        public long Started { get; internal set; }

        public TimeSpan ElapsedNow =>
            TimeSpan.FromSeconds((Stopwatch.GetTimestamp() - Started) / (double)Stopwatch.Frequency);
    }

    // Scripts hold Revit's UI thread. Pumping messages now and then keeps progress, console and Cancel alive;
    // input to other windows is dropped meanwhile so the user can't run commands mid-script.
    public static class ScriptProgress
    {
        private const int ProgressPumpMs = 50;
        private const int OutputPumpMs = 150;
        private const int ShowAfterMs = 250;
        private const int MaxPumpMs = 40;

        internal sealed class Frame
        {
            public string Text;
            public double Value;
            public double Maximum;
            public bool Manual;
            public Stopwatch Clock = Stopwatch.StartNew();
        }

        private static readonly List<Frame> Frames = new List<Frame>();
        private static readonly Stopwatch SincePump = new Stopwatch();
        private static readonly Stopwatch SinceStart = new Stopwatch();
        private static long _lastPumpMs;
        private static volatile bool _live;
        private static bool _pumping;
        private static volatile bool _cancelRequested;
        private static volatile ProgressSnapshot _current;
        private static bool _shown;
        private static int _threadId;
        private static IntPtr _host;

        // Script Editor's window, takes input during a run.
        public static IntPtr HostWindow { get; set; }

        // Set after the first pump. The editor locks itself only then, not on every short run.
        public static bool IsLive { get; private set; }

        // Null if nothing reported or only for a moment. The overlay thread reads it too, so snapshots are immutable.
        public static ProgressSnapshot Current
        {
            get => _current;
            private set => _current = value;
        }

        public static event Action Changed;

        // Stops at the next Progress or CheckCancel.
        public static void Cancel()
        {
            if (_live) _cancelRequested = true;
        }

        public static bool IsCancelRequested => _cancelRequested;

        // Live only for a run from a visible Script Editor.
        internal static IDisposable Begin(bool live)
        {
            var host = HostWindow;
            _live = live && host != IntPtr.Zero && IsWindowVisible(host);
            _host = host;
            _cancelRequested = false;
            _shown = false;
            _threadId = Thread.CurrentThread.ManagedThreadId;
            Frames.Clear();
            Current = null;
            IsLive = false;
            SinceStart.Restart();
            SincePump.Restart();
            _lastPumpMs = 0;

            if (_live) ConsoleOutput.ChunkWritten += OnChunkWritten;
            return new Ending();
        }

        private sealed class Ending : IDisposable
        {
            private bool _done;

            public void Dispose()
            {
                if (_done) return;
                _done = true;

                ConsoleOutput.ChunkWritten -= OnChunkWritten;
                var wasLive = IsLive;
                _live = false;
                _cancelRequested = false;
                Frames.Clear();
                Current = null;
                IsLive = false;
                if (wasLive) RaiseChanged();
            }
        }

        // Progress(text, items, action) pushes its own step. Steps reported inside an item show over it until the item ends.
        internal static ProgressLoop Push(string text, double maximum)
        {
            var frame = new Frame { Text = text, Maximum = maximum };
            Frames.Add(frame);
            Report(frame);
            CheckCancel();
            return new ProgressLoop(frame);
        }

        internal sealed class ProgressLoop : IDisposable
        {
            private Frame _frame;

            public ProgressLoop(Frame frame) => _frame = frame;

            public void Next(string text)
            {
                if (_frame == null) return;
                DropAbove();
                _frame.Text = text;
                Report(_frame);
            }

            public void Step()
            {
                if (_frame == null) return;
                DropAbove();
                _frame.Value++;
                Report(_frame);
                CheckCancel();
            }

            // Runs in finally, must not throw.
            public void Dispose()
            {
                if (_frame == null) return;
                var index = Frames.IndexOf(_frame);
                if (index >= 0) Frames.RemoveRange(index, Frames.Count - index);
                _frame = null;
                Report(Frames.Count > 0 ? Frames[Frames.Count - 1] : null);
            }

            private void DropAbove()
            {
                var index = Frames.IndexOf(_frame);
                if (index >= 0 && index < Frames.Count - 1) Frames.RemoveRange(index + 1, Frames.Count - index - 1);
            }
        }

        // Progress(i, total, text) and Progress(text).
        internal static void Set(double value, double maximum, string text)
        {
            // Inside a loop the script's own step shows over the loop's until the item ends.
            var frame = Frames.Count > 0 ? Frames[Frames.Count - 1] : null;
            if (frame == null || !frame.Manual)
            {
                frame = new Frame { Manual = true };
                Frames.Add(frame);
            }

            var newStage = maximum <= 0 && text != null && text != frame.Text;
            if (frame.Maximum != maximum || newStage)
                frame.Clock.Restart();
            frame.Value = value;
            frame.Maximum = maximum;
            if (text != null) frame.Text = text;

            // Usually one long call follows, so show the stage and draw right now.
            if (newStage && _live)
            {
                _shown = true;
                Current = Snapshot(frame);
                Pump();
                if (_cancelRequested) throw new ScriptCancelledException();
                return;
            }

            Report(frame);
            CheckCancel();
        }

        internal static void CheckCancel()
        {
            if (!_live) return;
            if (TimeToPump(ProgressPumpMs)) Pump();
            if (_cancelRequested) throw new ScriptCancelledException();
        }

        // Cancel clicked during the last call may still be queued.
        internal static void CheckCancelAtEnd()
        {
            if (!_live) return;
            if (IsLive) Pump();
            if (_cancelRequested) throw new ScriptCancelledException();
        }

        private static void Report(Frame frame)
        {
            if (!_live) return;

            if (frame == null) Current = null;
            else if (_shown || SinceStart.ElapsedMilliseconds >= ShowAfterMs)
            {
                _shown = true;
                Current = Snapshot(frame);
            }
        }

        private static ProgressSnapshot Snapshot(Frame frame)
        {
            var elapsed = frame.Clock.Elapsed;

            return new ProgressSnapshot
            {
                Text = frame.Text,
                Value = frame.Maximum > 0 ? Math.Min(frame.Value, frame.Maximum) : frame.Value,
                Maximum = frame.Maximum,
                Elapsed = elapsed,
                Started = Stopwatch.GetTimestamp() - (long)(elapsed.TotalSeconds * Stopwatch.Frequency)
            };
        }

        private static void OnChunkWritten(object sender, LogChunkEventArgs e)
        {
            if (_live && TimeToPump(OutputPumpMs)) Pump();
        }

        // At most a fifth of the time goes to drawing (40 ms pump -> 160 ms wait).
        private static bool TimeToPump(int interval) =>
            SincePump.ElapsedMilliseconds >= Math.Max(interval, _lastPumpMs * 4);

        private static void Pump()
        {
            if (_pumping || Thread.CurrentThread.ManagedThreadId != _threadId) return;

            var dispatcher = Dispatcher.FromThread(Thread.CurrentThread);
            if (dispatcher == null || dispatcher.HasShutdownStarted) return;

            _pumping = true;
            var took = Stopwatch.StartNew();
            try
            {
                if (!IsLive) IsLive = true;
                RaiseChanged();

                // ContextIdle runs after layout, drawing, the console timer and editor clicks.
                var frame = new DispatcherFrame();
                dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));

                // The console timer can keep the frame busy, so cut it at MaxPumpMs.
                var limit = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = TimeSpan.FromMilliseconds(MaxPumpMs) };
                limit.Tick += (s, e) => frame.Continue = false;
                limit.Start();

                ComponentDispatcher.ThreadFilterMessage += FilterInput;
                try { Dispatcher.PushFrame(frame); }
                finally
                {
                    ComponentDispatcher.ThreadFilterMessage -= FilterInput;
                    limit.Stop();
                }
            }
            catch (Exception ex)
            {
                // Better not to draw than to stop the script.
                Debug.WriteLine("DevKit progress: " + ex.Message);
            }
            finally
            {
                _pumping = false;
                _lastPumpMs = took.ElapsedMilliseconds;
                SincePump.Restart();
            }
        }

        private static void RaiseChanged()
        {
            try { Changed?.Invoke(); }
            catch (Exception ex) { Debug.WriteLine("DevKit progress: " + ex.Message); }
        }

        private const int WmKeyFirst = 0x0100, WmKeyLast = 0x0109;
        private const int WmMouseFirst = 0x0200, WmMouseLast = 0x020E;
        private const int WmNcMouseFirst = 0x00A0, WmNcMouseLast = 0x00AD;
        private const int WmInput = 0x00FF;
        private const int WmPointerFirst = 0x0245, WmPointerLast = 0x0257;

        private static void FilterInput(ref MSG msg, ref bool handled)
        {
            if (handled) return;

            var message = msg.message;
            var input = message >= WmKeyFirst && message <= WmKeyLast
                || message >= WmMouseFirst && message <= WmMouseLast
                || message >= WmNcMouseFirst && message <= WmNcMouseLast
                || message >= WmPointerFirst && message <= WmPointerLast
                || message == WmInput;

            if (!input || InHost(msg.hwnd)) return;
            handled = true;

            // Windows activates Revit on click before any message, so Esc there cancels too.
            if (message == WmKeyDown && (int)msg.wParam == VkEscape) _cancelRequested = true;
        }

        private const int WmKeyDown = 0x0100;
        private const int VkEscape = 0x1B;

        // The editor, its controls, or windows it owns (menus, tooltips, completion list).
        internal static bool InHost(IntPtr hwnd)
        {
            if (_host == IntPtr.Zero || hwnd == IntPtr.Zero) return false;

            var window = GetAncestor(hwnd, GaRoot);
            for (var depth = 0; window != IntPtr.Zero && depth < 16; depth++)
            {
                if (window == _host) return true;
                window = GetWindow(window, GwOwner);
            }
            return false;
        }

        private const uint GaRoot = 2;
        private const uint GwOwner = 4;

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hwnd, uint command);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hwnd);
    }
}
