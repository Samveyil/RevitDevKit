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
    // What the progress bar of Script Editor shows.
    public sealed class ProgressSnapshot
    {
        public string Text { get; internal set; }
        public double Value { get; internal set; }
        public double Maximum { get; internal set; }
        public bool IsIndeterminate => Maximum <= 0;
        public TimeSpan Elapsed { get; internal set; }

        // null until there is enough to guess from: a second of work and a part of it done.
        public TimeSpan? Remaining { get; internal set; }

        // When the step began, as Stopwatch.GetTimestamp: the progress overlay counts the time itself, also while the
        // script holds Revit's thread in one long call.
        public long Started { get; internal set; }

        public TimeSpan ElapsedNow =>
            TimeSpan.FromSeconds((Stopwatch.GetTimestamp() - Started) / (double)Stopwatch.Frequency);

        public TimeSpan? RemainingNow
        {
            get
            {
                var elapsed = ElapsedNow;
                if (Maximum <= 0 || Value <= 0 || Value >= Maximum || elapsed.TotalSeconds < 1) return null;
                return TimeSpan.FromTicks((long)(elapsed.Ticks / Value * (Maximum - Value)));
            }
        }
    }

    // A script run from Script Editor runs on Revit's UI thread, where Script Editor and the console are drawn: while it
    // works, nothing on that thread is drawn. Here, every so often while it reports progress or writes to the console,
    // the thread's messages are pumped: the editor's progress bar and the console are drawn, and its Cancel button works.
    // Input meant for any other window, Revit's own among them, is thrown away while pumping, so the user cannot start
    // a command, change the selection or close a document in the middle of the script.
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

        // The window that takes input while a script runs: Script Editor's, set while it is open.
        public static IntPtr HostWindow { get; set; }

        // The run is drawn live: the first pump happened. Script Editor locks itself then, not for every short run.
        public static bool IsLive { get; private set; }

        // Progress to show, or null when none was reported, ended, or reported for less than a moment. Read also by the
        // progress overlay's own thread: each snapshot is new and never changed.
        public static ProgressSnapshot Current
        {
            get => _current;
            private set => _current = value;
        }

        // On the UI thread, before a pump draws: IsLive and Current changed.
        public static event Action Changed;

        // Script Editor's Cancel button and Esc. The script stops at its next Progress or CheckCancel.
        public static void Cancel()
        {
            if (_live) _cancelRequested = true;
        }

        public static bool IsCancelRequested => _cancelRequested;

        // Around a run: live only for a run from Script Editor while its window is shown, on the thread the run is on.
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

        // A loop of Progress(text, items, action): a step of its own, over the steps it runs in. The steps its action
        // reports go over it until the item ends; when the loop ends, the step it ran in shows again.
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

            // Before an item, with a text of its own: what is being done now.
            public void Next(string text)
            {
                if (_frame == null) return;
                DropAbove();
                _frame.Text = text;
                Report(_frame);
            }

            // After an item: one more done, and the user may have cancelled.
            public void Step()
            {
                if (_frame == null) return;
                DropAbove();
                _frame.Value++;
                Report(_frame);
                CheckCancel();
            }

            // Never throws: it runs in finally, also when the script failed.
            public void Dispose()
            {
                if (_frame == null) return;
                var index = Frames.IndexOf(_frame);
                if (index >= 0) Frames.RemoveRange(index, Frames.Count - index);
                _frame = null;
                Report(Frames.Count > 0 ? Frames[Frames.Count - 1] : null);
            }

            // What the last item reported inside it ended with the item.
            private void DropAbove()
            {
                var index = Frames.IndexOf(_frame);
                if (index >= 0 && index < Frames.Count - 1) Frames.RemoveRange(index + 1, Frames.Count - index - 1);
            }
        }

        // Progress(i, total, text) and Progress(text): the step the script reports itself, the innermost one.
        internal static void Set(double value, double maximum, string text)
        {
            // Inside a Progress loop the script's own step shows over the loop's until the item ends.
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

            // Progress("Exporting to IFC") comes before one long call that draws nothing until it returns: the stage
            // shows now, not after the usual delay, and the editor is drawn at once, before the call takes the thread.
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

        // Progress, Step and CheckCancel: draw if it is time, then stop if the user cancelled.
        internal static void CheckCancel()
        {
            if (!_live) return;
            if (TimeToPump(ProgressPumpMs)) Pump();
            if (_cancelRequested) throw new ScriptCancelledException();
        }

        // The script's body has returned: a Cancel clicked during its last call, maybe still queued in the editor, counts.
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
            TimeSpan? remaining = null;
            if (frame.Maximum > 0 && frame.Value > 0 && frame.Value < frame.Maximum && elapsed.TotalSeconds >= 1)
                remaining = TimeSpan.FromTicks((long)(elapsed.Ticks / frame.Value * (frame.Maximum - frame.Value)));

            return new ProgressSnapshot
            {
                Text = frame.Text,
                Value = frame.Maximum > 0 ? Math.Min(frame.Value, frame.Maximum) : frame.Value,
                Maximum = frame.Maximum,
                Elapsed = elapsed,
                Remaining = remaining,
                Started = Stopwatch.GetTimestamp() - (long)(elapsed.TotalSeconds * Stopwatch.Frequency)
            };
        }

        // Print, Console.WriteLine and the rest: the console shows them a few times a second while the script works.
        private static void OnChunkWritten(object sender, LogChunkEventArgs e)
        {
            if (_live && TimeToPump(OutputPumpMs)) Pump();
        }

        // At most a fifth of the time goes to drawing: a pump that took 40 ms (a console catching up with thousands of
        // lines) waits 160 ms for the next one, so the script keeps most of the thread.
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

                // Everything queued before ContextIdle runs first: layout, drawing, the console's timer, clicks in the
                // editor. Then the frame ends.
                var frame = new DispatcherFrame();
                dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));

                // Work that keeps coming (the console's timer while it catches up) would hold the frame open: it ends
                // after MaxPumpMs, between two operations, and the rest waits for the next pump.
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
                // Not drawing is better than stopping the script: the next pump tries again.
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

            // A click on Revit still makes it the active window, Windows does that before any message: Esc there
            // cancels too, as it would in the editor.
            if (message == WmKeyDown && (int)msg.wParam == VkEscape) _cancelRequested = true;
        }

        private const int WmKeyDown = 0x0100;
        private const int VkEscape = 0x1B;

        // The editor window itself, a control in it, or a window it owns: its menus, tooltips, the completion list.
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
