using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RevitDevKit.UI.ScriptEditor
{
    // Multi-caret editing on top of AvalonEdit's box selection (Alt+drag), like in VS.
    internal sealed class BoxSelectionController : IBackgroundRenderer
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        private readonly TextEditor _editor;
        private UIElement _caretLayer;
        private FieldInfo _caretShown;
        private FieldInfo _caretBlinkOn;
        private bool _caretLayerSought;

        private BoxSelectionController(TextEditor editor)
        {
            _editor = editor;
            var area = editor.TextArea;
            area.TextView.BackgroundRenderers.Add(this);
            area.PreviewKeyDown += (s, e) => EditorGuard.Run(() => OnPreviewKeyDown(e));
            area.SelectionChanged += (s, e) => EditorGuard.Run(() =>
            {
                UpdateSelectionOutline();
                Invalidate();
            });
            area.TextView.ScrollOffsetChanged += (s, e) => EditorGuard.Run(InvalidateBox);
            area.TextView.VisualLinesChanged += (s, e) => EditorGuard.Run(InvalidateBox);
        }

        public static void Attach(TextEditor editor)
        {
            new BoxSelectionController(editor);
        }

        public KnownLayer Layer => KnownLayer.Caret;

        private TextArea Area => _editor.TextArea;

        private RectangleSelection Box => Area.Selection as RectangleSelection;

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            // An exception here would crash Revit.
            EditorGuard.Run(() => DrawCarets(textView, drawingContext));
        }

        private void DrawCarets(TextView textView, DrawingContext drawingContext)
        {
            var box = Box;
            if (box == null || !Area.IsKeyboardFocusWithin || !textView.VisualLinesValid || !MainCaretBlinkOn(textView))
                return;

            var first = Math.Min(box.StartPosition.Line, box.EndPosition.Line);
            var last = Math.Max(box.StartPosition.Line, box.EndPosition.Line);
            var caretLine = Area.Caret.Line;
            var column = Area.Caret.VisualColumn;
            var brush = textView.GetValue(TextBlock.ForegroundProperty) as Brush ?? Brushes.Black;
            var pixel = PixelSize(textView);

            foreach (var visualLine in textView.VisualLines)
            {
                var number = visualLine.FirstDocumentLine.LineNumber;
                if (number < first || number > last || number == caretLine)
                    continue;

                var top = visualLine.GetVisualPosition(column, VisualYPosition.LineTop) - textView.ScrollOffset;
                var bottom = visualLine.GetVisualPosition(column, VisualYPosition.LineBottom) - textView.ScrollOffset;
                drawingContext.DrawRectangle(brush, null, new Rect(
                    Snap(top.X, pixel.Width), Snap(top.Y, pixel.Height),
                    Snap(SystemParameters.CaretWidth, pixel.Width), Snap(bottom.Y - top.Y, pixel.Height)));
            }
        }

        // Blink together with AvalonEdit's caret. Reads its private fields; if they're gone we just don't blink.
        private bool MainCaretBlinkOn(TextView textView)
        {
            FindCaretLayer(textView);
            if (_caretShown == null || _caretBlinkOn == null)
                return true;

            // AvalonEdit hides its caret when its line is scrolled away.
            return !(bool)_caretShown.GetValue(_caretLayer) || (bool)_caretBlinkOn.GetValue(_caretLayer);
        }

        private void FindCaretLayer(TextView textView)
        {
            if (_caretLayerSought)
                return;

            _caretLayerSought = true;
            _caretLayer = textView.Layers.OfType<UIElement>().FirstOrDefault(l => l.GetType().Name == "CaretLayer");
            if (_caretLayer == null)
                return;

            var shown = _caretLayer.GetType().GetField("isVisible", Private);
            var blinkOn = _caretLayer.GetType().GetField("blink", Private);
            if (shown?.FieldType == typeof(bool) && blinkOn?.FieldType == typeof(bool))
            {
                _caretShown = shown;
                _caretBlinkOn = blinkOn;
            }
        }

        // AvalonEdit draws a zero-width box as a blue strip that stays while carets blink off.
        private void UpdateSelectionOutline()
        {
            var box = Box;
            if (box != null && Column(box.StartPosition) == Column(box.EndPosition))
            {
                if (Area.SelectionBorder != null)
                    Area.SelectionBorder = null;
                if (Area.SelectionBrush != Brushes.Transparent)
                    Area.SelectionBrush = Brushes.Transparent;
            }
            else
            {
                Area.ClearValue(TextArea.SelectionBorderProperty);
                Area.ClearValue(TextArea.SelectionBrushProperty);
            }
        }

        // AvalonEdit only redraws the caret layer when its own caret moves.
        private void InvalidateBox()
        {
            if (Box != null)
                Invalidate();
        }

        // InvalidateLayer restarts caret blinking, so it's only the fallback.
        private void Invalidate()
        {
            FindCaretLayer(Area.TextView);
            if (_caretLayer != null)
                _caretLayer.InvalidateVisual();
            else
                Area.TextView.InvalidateLayer(KnownLayer.Caret);
        }

        private static Size PixelSize(Visual visual)
        {
            var target = PresentationSource.FromVisual(visual)?.CompositionTarget;
            if (target == null)
                return new Size(1, 1);

            var matrix = target.TransformToDevice;
            return new Size(1 / matrix.M11, 1 / matrix.M22);
        }

        // Snap to device pixels like AvalonEdit does, otherwise carets look blurry.
        private static double Snap(double value, double pixel) =>
            Math.Round(value / pixel, MidpointRounding.AwayFromZero) * pixel;

        private void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (Box == null)
                return;

            var plain = Keyboard.Modifiers == ModifierKeys.None;
            switch (e.Key)
            {
                case Key.Tab when plain: Indent(); break;
                case Key.Tab when Keyboard.Modifiers == ModifierKeys.Shift: Outdent(); break;
                case Key.Left when plain: MoveColumn(-1); break;
                case Key.Right when plain: MoveColumn(1); break;
                case Key.Up when plain: MoveLine(-1); break;
                case Key.Down when plain: MoveLine(1); break;
                default: return;
            }

            e.Handled = true;
        }

        private void Indent()
        {
            var box = Box;
            var size = _editor.Options.IndentationSize;
            var column = Math.Min(Column(box.StartPosition), Column(box.EndPosition));
            var spaces = size - column % size;
            var startLine = box.StartPosition.Line;
            var endLine = box.EndPosition.Line;
            var caretAtStart = CaretAtStart(box);

            box.ReplaceSelectionWithText(new string(' ', spaces));
            // AvalonEdit may lose the box after the edit.
            SetBox(At(startLine, column + spaces), At(endLine, column + spaces), caretAtStart);
        }

        // Same amount off every line so relative indentation stays. Blank lines don't count.
        private void Outdent()
        {
            var box = Box;
            var document = _editor.Document;
            var size = _editor.Options.IndentationSize;
            var start = box.StartPosition;
            var end = box.EndPosition;
            var first = Math.Min(start.Line, end.Line);
            var last = Math.Max(start.Line, end.Line);

            int? textShift = null;
            var blankShift = size;
            for (var number = first; number <= last; number++)
            {
                var line = document.GetLineByNumber(number);
                var spaces = LeadingSpaces(line, size);
                if (spaces < line.Length)
                    textShift = Math.Min(textShift ?? size, spaces);
                else
                    blankShift = Math.Min(blankShift, spaces);
            }

            var shift = textShift ?? blankShift;
            if (shift == 0)
                return;

            // Before the edit: positions may only know old offsets.
            var startColumn = Column(start);
            var endColumn = Column(end);
            var caretAtStart = CaretAtStart(box);

            document.BeginUpdate();
            try
            {
                for (var number = first; number <= last; number++)
                {
                    var line = document.GetLineByNumber(number);
                    var spaces = Math.Min(shift, LeadingSpaces(line, size));
                    if (spaces > 0)
                        document.Remove(line.Offset, spaces);
                }
            }
            finally
            {
                document.EndUpdate();
            }

            SetBox(At(start.Line, startColumn - shift), At(end.Line, endColumn - shift), caretAtStart);
        }

        private int LeadingSpaces(DocumentLine line, int limit)
        {
            var spaces = 0;
            while (spaces < limit && spaces < line.Length && _editor.Document.GetCharAt(line.Offset + spaces) == ' ')
                spaces++;
            return spaces;
        }

        // A wide box collapses to its edge first.
        private void MoveColumn(int delta)
        {
            var box = Box;
            var startColumn = Column(box.StartPosition);
            var endColumn = Column(box.EndPosition);
            int column;
            if (startColumn != endColumn)
            {
                column = delta < 0 ? Math.Min(startColumn, endColumn) : Math.Max(startColumn, endColumn);
            }
            else
            {
                column = Math.Max(0, startColumn + delta);
                if (delta > 0 && startColumn >= LongestLine(box))
                    column = startColumn;
            }

            SetBox(At(box.StartPosition.Line, column), At(box.EndPosition.Line, column), CaretAtStart(box));
        }

        private void MoveLine(int delta)
        {
            var box = Box;
            var start = box.StartPosition;
            var end = box.EndPosition;
            if (Math.Min(start.Line, end.Line) + delta < 1 || Math.Max(start.Line, end.Line) + delta > _editor.Document.LineCount)
                return;

            SetBox(At(start.Line + delta, Column(start)), At(end.Line + delta, Column(end)), CaretAtStart(box));
        }

        // RectangleSelection compares only offsets, so an equal box would be ignored. Clear it first.
        private void SetBox(TextViewPosition start, TextViewPosition end, bool caretAtStart)
        {
            var box = new RectangleSelection(Area, start, end);
            if (Area.Selection.Equals(box))
                Area.ClearSelection();

            Area.Selection = box;
            Area.Caret.Position = caretAtStart ? start : end;
            Area.Caret.BringCaretToView();
        }

        private bool CaretAtStart(RectangleSelection box) =>
            box.StartPosition.Line != box.EndPosition.Line && Area.Caret.Line == box.StartPosition.Line;

        private int LongestLine(RectangleSelection box)
        {
            var longest = 0;
            for (var line = Math.Min(box.StartPosition.Line, box.EndPosition.Line); line <= Math.Max(box.StartPosition.Line, box.EndPosition.Line); line++)
                longest = Math.Max(longest, VisualLineOf(line).VisualLength);
            return longest;
        }

        private int Column(TextViewPosition position)
        {
            if (position.VisualColumn >= 0)
                return position.VisualColumn;

            var visualLine = VisualLineOf(position.Line);
            return visualLine.GetVisualColumn(_editor.Document.GetOffset(position.Location) - visualLine.FirstDocumentLine.Offset);
        }

        private TextViewPosition At(int line, int visualColumn)
        {
            visualColumn = Math.Max(0, visualColumn);
            var visualLine = VisualLineOf(line);
            var offset = visualLine.FirstDocumentLine.Offset + visualLine.GetRelativeOffset(Math.Min(visualColumn, visualLine.VisualLength));
            return new TextViewPosition(_editor.Document.GetLocation(offset), visualColumn);
        }

        private VisualLine VisualLineOf(int line) =>
            Area.TextView.GetOrConstructVisualLine(_editor.Document.GetLineByNumber(line));
    }
}
