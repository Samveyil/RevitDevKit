using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;

namespace RevitDevKit.UI.ScriptEditor
{
    internal enum CommentAction
    {
        Comment,
        Uncomment,
        Toggle
    }

    // Ctrl+K,C / Ctrl+K,U / Ctrl+/, and Ctrl+K,D / Ctrl+K,F for formatting.
    internal sealed class CommentController
    {
        private const string LineComment = "//";
        private const string BlockStart = "/*";
        private const string BlockEnd = "*/";

        private readonly TextEditor _editor;
        private bool _chord;

        // Ctrl+D alone duplicates a line, after Ctrl+K it formats.
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TextEditor, CommentController> Controllers =
            new System.Runtime.CompilerServices.ConditionalWeakTable<TextEditor, CommentController>();

        public static bool IsChordPending(TextEditor editor) => Controllers.TryGetValue(editor, out var c) && c._chord;

        private CommentController(TextEditor editor)
        {
            _editor = editor;
            editor.TextArea.PreviewKeyDown += (s, e) => EditorGuard.Run(() => OnPreviewKeyDown(e));
            editor.TextArea.LostKeyboardFocus += (s, e) => _chord = false;
        }

        public static void Attach(TextEditor editor)
        {
            Controllers.Add(editor, new CommentController(editor));
        }

        private void OnPreviewKeyDown(KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var control = Keyboard.Modifiers == ModifierKeys.Control;

            if (_chord)
            {
                if (IsModifier(key))
                    return;

                // Any other key ends the chord and does its own thing.
                _chord = false;
                if (control && key == Key.C)
                    Run(CommentAction.Comment, e);
                else if (control && key == Key.U)
                    Run(CommentAction.Uncomment, e);
                else if (control && key == Key.D)
                    Format(e, selection: false);
                else if (control && key == Key.F)
                    Format(e, selection: true);
                return;
            }

            if (!control)
                return;

            if (key == Key.K)
            {
                _chord = true;
                e.Handled = true;
            }
            // '/' on any layout, and on the numpad.
            else if (key == Key.Oem2 || key == Key.Divide)
            {
                Run(CommentAction.Toggle, e);
            }
        }

        // Nothing selected: format the document.
        private void Format(KeyEventArgs e, bool selection)
        {
            e.Handled = true;
            if (selection && _editor.SelectionLength > 0)
                CodeFormatting.Apply(_editor.Document, _editor.SelectionStart, _editor.SelectionLength);
            else
                CodeFormatting.Apply(_editor.Document);
        }

        private void Run(CommentAction action, KeyEventArgs e)
        {
            Apply(_editor, action);
            e.Handled = true;
        }

        private static bool IsModifier(Key key) =>
            key == Key.LeftCtrl || key == Key.RightCtrl ||
            key == Key.LeftShift || key == Key.RightShift ||
            key == Key.LeftAlt || key == Key.RightAlt;

        public static void Apply(TextEditor editor, CommentAction action)
        {
            var document = editor.Document;
            var selection = editor.TextArea.Selection;

            if (!selection.IsEmpty && !(selection is RectangleSelection))
            {
                var start = editor.SelectionStart;
                var end = start + editor.SelectionLength;
                var line = document.GetLineByOffset(start);

                if (line == document.GetLineByOffset(end) && IsPartOfLine(document, line, start, end) &&
                    Block(editor, start, end, action))
                    return;
            }

            Lines(editor, action);
        }

        private static bool IsPartOfLine(TextDocument document, DocumentLine line, int start, int end) =>
            document.GetText(start, end - start).Trim() != document.GetText(line.Offset, line.Length).Trim();

        // false when line comments fit better: uncommenting a non-block, or commenting something with its own "*/".
        private static bool Block(TextEditor editor, int start, int end, CommentAction action)
        {
            var document = editor.Document;
            var text = document.GetText(start, end - start);
            var inner = text.Trim();
            var from = start + (text.Length - text.TrimStart().Length);
            var to = end - (text.Length - text.TrimEnd().Length);
            var isBlock = inner.Length >= BlockStart.Length + BlockEnd.Length &&
                          inner.StartsWith(BlockStart, StringComparison.Ordinal) &&
                          inner.EndsWith(BlockEnd, StringComparison.Ordinal);

            var uncomment = action == CommentAction.Uncomment || action == CommentAction.Toggle && isBlock;
            if (uncomment ? !isBlock : inner.Contains(BlockEnd))
                return false;

            document.BeginUpdate();
            try
            {
                if (uncomment)
                {
                    document.Remove(to - BlockEnd.Length, BlockEnd.Length);
                    document.Remove(from, BlockStart.Length);
                    to -= BlockStart.Length + BlockEnd.Length;
                }
                else
                {
                    document.Insert(to, BlockEnd);
                    document.Insert(from, BlockStart);
                    to += BlockStart.Length + BlockEnd.Length;
                }
            }
            finally
            {
                document.EndUpdate();
            }

            editor.Select(from, to - from);
            return true;
        }

        private static void Lines(TextEditor editor, CommentAction action)
        {
            var document = editor.Document;
            var area = editor.TextArea;
            var selection = area.Selection;
            var box = selection is RectangleSelection;

            // Check for a box first: a zero-width one is empty too.
            int first, last;
            if (box)
            {
                first = Math.Min(selection.StartPosition.Line, selection.EndPosition.Line);
                last = Math.Max(selection.StartPosition.Line, selection.EndPosition.Line);
            }
            else if (selection.IsEmpty)
            {
                first = last = area.Caret.Line;
            }
            else
            {
                var start = editor.SelectionStart;
                var end = start + editor.SelectionLength;
                first = document.GetLineByOffset(start).LineNumber;
                var endLine = document.GetLineByOffset(end);
                // Whole-line selection ends at the start of the next line, which it doesn't take.
                last = end == endLine.Offset && endLine.LineNumber > first ? endLine.LineNumber - 1 : endLine.LineNumber;
            }

            var lines = Enumerable.Range(first, last - first + 1)
                .Select(document.GetLineByNumber)
                .Where(l => Indent(document, l) < l.Length)
                .ToList();
            if (lines.Count == 0)
                return;

            var uncomment = action == CommentAction.Uncomment ||
                            action == CommentAction.Toggle && lines.All(l => IsCommented(document, l));

            var startPosition = Position(document, editor.SelectionStart);
            var endPosition = Position(document, editor.SelectionStart + editor.SelectionLength);
            var caretPosition = Position(document, area.Caret.Offset);
            var edits = new Dictionary<int, Edit>();

            document.BeginUpdate();
            try
            {
                if (uncomment)
                {
                    foreach (var line in lines.Where(l => IsCommented(document, l)))
                    {
                        var at = Indent(document, line);
                        var length = LineComment.Length;
                        if (at + length < line.Length && document.GetCharAt(line.Offset + at + length) == ' ')
                            length++;

                        document.Remove(line.Offset + at, length);
                        edits[line.LineNumber] = new Edit(at, -length);
                    }
                }
                else
                {
                    var at = lines.Min(l => Indent(document, l));
                    var comment = LineComment + " ";
                    foreach (var line in lines)
                    {
                        document.Insert(line.Offset + at, comment);
                        edits[line.LineNumber] = new Edit(at, comment.Length);
                    }
                }
            }
            finally
            {
                document.EndUpdate();
            }

            if (box)
            {
                // A box would cut through the comments, so select the lines instead.
                var from = document.GetLineByNumber(first).Offset;
                editor.Select(from, document.GetLineByNumber(last).EndOffset - from);
            }
            else if (!selection.IsEmpty)
            {
                var from = Offset(document, startPosition, edits, false);
                editor.Select(from, Offset(document, endPosition, edits, true) - from);
            }
            else
            {
                area.Caret.Offset = Offset(document, caretPosition, edits, true);
            }

            area.Caret.BringCaretToView();
        }

        private static int Indent(TextDocument document, DocumentLine line)
        {
            var i = 0;
            while (i < line.Length && char.IsWhiteSpace(document.GetCharAt(line.Offset + i)))
                i++;
            return i;
        }

        private static bool IsCommented(TextDocument document, DocumentLine line)
        {
            var at = Indent(document, line);
            return at + LineComment.Length <= line.Length &&
                   document.GetText(line.Offset + at, LineComment.Length) == LineComment;
        }

        private static Tuple<int, int> Position(TextDocument document, int offset)
        {
            var line = document.GetLineByOffset(offset);
            return Tuple.Create(line.LineNumber, offset - line.Offset);
        }

        // A selection starting right at the inserted comment takes it in; the end and the caret stay after it.
        private static int Offset(TextDocument document, Tuple<int, int> position, Dictionary<int, Edit> edits, bool after)
        {
            var line = document.GetLineByNumber(position.Item1);
            var column = position.Item2;

            if (edits.TryGetValue(position.Item1, out var edit))
            {
                if (edit.Length > 0)
                {
                    if (column > edit.At || after && column == edit.At)
                        column += edit.Length;
                }
                else if (column > edit.At)
                {
                    column = Math.Max(edit.At, column + edit.Length);
                }
            }

            return line.Offset + Math.Min(column, line.Length);
        }

        private struct Edit
        {
            public Edit(int at, int length)
            {
                At = at;
                Length = length;
            }

            public int At { get; }
            public int Length { get; }
        }
    }
}
