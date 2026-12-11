using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using RevitDevKit.Core.IntelliSense;
using RevitDevKit.Core.Output;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace RevitDevKit.UI.ScriptEditor
{
    // Errors and warnings underlined while the user types, as in Visual Studio: a red wavy line under an error, a green one
    // under a warning, the compiler's message on hover. Checked a moment after the typing stops, on a thread of its own;
    // the lines move with the text in between and the next check replaces them.
    internal sealed class DiagnosticsController : IBackgroundRenderer
    {
        private const int DelayMs = 600;

        private static readonly Color ErrorColor = Color.FromRgb(0xE5, 0x14, 0x00);
        private static readonly Color WarningColor = Color.FromRgb(0x2E, 0xA0, 0x43);

        private readonly TextEditor _editor;
        private readonly DispatcherTimer _timer;
        private readonly TextSegmentCollection<Marker> _markers;
        private CancellationTokenSource _running;
        private int _edits;
        private ToolTip _toolTip;

        private sealed class Marker : TextSegment
        {
            public bool IsError;
            public string Text;
        }

        private DiagnosticsController(TextEditor editor)
        {
            _editor = editor;
            _markers = new TextSegmentCollection<Marker>(editor.Document);
            _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(DelayMs) };
            _timer.Tick += (s, e) => { _timer.Stop(); Check(); };

            // One document for the editor's whole life: Script Editor gives each tab an editor of its own.
            editor.Document.Changed += (s, e) => Restart();

            var view = editor.TextArea.TextView;
            view.BackgroundRenderers.Add(this);
            view.MouseHover += OnMouseHover;
            view.MouseHoverStopped += (s, e) => CloseToolTip();
            view.VisualLinesChanged += (s, e) => CloseToolTip();

            editor.Loaded += (s, e) => Restart();
        }

        public static void Attach(TextEditor editor) => new DiagnosticsController(editor);

        public KnownLayer Layer => KnownLayer.Selection;

        private void Restart()
        {
            _edits++;
            _running?.Cancel();
            _timer.Stop();
            _timer.Start();
        }

        private void Check()
        {
            var document = _editor.Document;
            var text = document.Text;
            var edits = _edits;
            var cancel = new CancellationTokenSource();
            _running?.Cancel();
            _running = cancel;

            Task.Run(() => ScriptDiagnostics.Get(text, cancel.Token), cancel.Token).ContinueWith(task =>
            {
                if (cancel.IsCancellationRequested || edits != _edits) return;
                if (task.IsFaulted)
                {
                    ConsoleOutput.Debug("DevKit diagnostics: " + task.Exception?.GetBaseException().Message);
                    return;
                }
                if (task.IsCanceled) return;
                Show(task.Result);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        private void Show(List<ScriptDiagnostic> diagnostics)
        {
            var document = _editor.Document;
            _markers.Clear();

            foreach (var d in diagnostics)
            {
                if (d.StartLine + 1 > document.LineCount) continue;
                var startLine = document.GetLineByNumber(d.StartLine + 1);
                var endLine = document.GetLineByNumber(Math.Min(d.EndLine + 1, document.LineCount));
                var start = startLine.Offset + Math.Min(d.StartColumn, startLine.Length);
                var end = endLine.Offset + Math.Min(d.EndColumn, endLine.Length);

                // A missing ';' or ')' has no width: the line goes under the character before it, as in Visual Studio.
                if (end <= start)
                {
                    if (start > startLine.Offset) start--;
                    else if (start < startLine.EndOffset) end = start + 1;
                    end = Math.Max(end, start + 1);
                }
                if (end > document.TextLength) end = document.TextLength;
                if (end <= start) continue;

                _markers.Add(new Marker
                {
                    StartOffset = start,
                    Length = end - start,
                    IsError = d.IsError,
                    Text = d.Id + ": " + d.Message
                });
            }

            _editor.TextArea.TextView.InvalidateLayer(Layer);
        }

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (_markers.Count == 0 || !textView.VisualLinesValid) return;
            var visible = textView.VisualLines;
            if (visible.Count == 0) return;

            var from = visible.First().FirstDocumentLine.Offset;
            var to = visible.Last().LastDocumentLine.EndOffset;

            // Warnings first, so an error over the same text is drawn on top.
            foreach (var marker in _markers.FindOverlappingSegments(from, to - from).OrderBy(m => m.IsError))
            {
                var pen = new Pen(new SolidColorBrush(marker.IsError ? ErrorColor : WarningColor), 1);
                pen.Freeze();

                foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, marker))
                    drawingContext.DrawGeometry(null, pen, Wave(rect));
            }
        }

        // A wavy line along the bottom of the text: 2 px up and down every 4 px.
        private static StreamGeometry Wave(Rect rect)
        {
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                var y = Math.Floor(rect.Bottom) - 1.5;
                var x = Math.Floor(rect.Left) + 0.5;
                var right = Math.Max(rect.Right, rect.Left + 4);
                context.BeginFigure(new Point(x, y), false, false);
                var up = true;
                while (x < right)
                {
                    x += 2;
                    context.LineTo(new Point(x, up ? y - 2 : y), true, true);
                    up = !up;
                }
            }
            geometry.Freeze();
            return geometry;
        }

        private void OnMouseHover(object sender, MouseEventArgs e)
        {
            var view = _editor.TextArea.TextView;
            var position = view.GetPositionFloor(e.GetPosition(view) + view.ScrollOffset);
            if (position == null) return;

            var offset = _editor.Document.GetOffset(position.Value.Location);
            var messages = _markers.FindSegmentsContaining(offset)
                .Concat(offset > 0 ? _markers.FindSegmentsContaining(offset - 1) : Enumerable.Empty<Marker>())
                .Distinct()
                .OrderByDescending(m => m.IsError)
                .Select(m => m.Text)
                .ToList();
            if (messages.Count == 0) return;

            CloseToolTip();
            _toolTip = new ToolTip
            {
                Content = new TextBlock { Text = string.Join("\n", messages), TextWrapping = TextWrapping.Wrap, MaxWidth = 600 },
                PlacementTarget = view,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse,
                IsOpen = true
            };
            e.Handled = true;
        }

        private void CloseToolTip()
        {
            if (_toolTip == null) return;
            _toolTip.IsOpen = false;
            _toolTip = null;
        }
    }
}
