using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;

namespace RevitDevKit.UI.ScriptEditor
{
    // Auto-closing brackets and quotes like in VS. Only what we inserted is stepped over.
    internal sealed class BracketController
    {
        private static readonly Dictionary<char, char> Pairs = new Dictionary<char, char> { { '(', ')' }, { '[', ']' }, { '{', '}' } };

        // Only where they open a literal: the same char ends a string, and ' may be text in a comment.
        private const string Quotes = "\"'";

        // Everything we may have closed, including '<' that CompletionController closes for generics.
        private static readonly Dictionary<char, char> AllPairs = new Dictionary<char, char>
        {
            { '(', ')' }, { '[', ']' }, { '{', '}' }, { '<', '>' }, { '"', '"' }, { '\'', '\'' }
        };

        private readonly TextEditor _editor;
        private readonly List<TextAnchor> _inserted = new List<TextAnchor>();

        private BracketController(TextEditor editor)
        {
            _editor = editor;
            editor.TextArea.TextEntering += (s, e) => EditorGuard.Run(() => OnTextEntering(e));
            editor.TextArea.TextEntered += (s, e) => EditorGuard.Run(() => OnTextEntered(e));
            editor.TextArea.PreviewKeyDown += (s, e) => EditorGuard.Run(() => OnPreviewKeyDown(e));
            editor.Document.Changing += (s, e) => EditorGuard.Run(() => OnDocumentChanging(e));
        }

        public static BracketController Attach(TextEditor editor)
        {
            return new BracketController(editor);
        }

        // In box selection a pair would change one line only, so do nothing.
        internal static bool IsBoxSelection(TextArea area) => area.Selection is RectangleSelection;

        public void Close(char closing)
        {
            var caret = Caret;
            Document.Insert(caret, closing.ToString());
            _inserted.Add(Document.CreateAnchor(caret));
            Caret = caret;
        }

        private TextDocument Document => _editor.Document;

        private int Caret
        {
            get => _editor.TextArea.Caret.Offset;
            set => _editor.TextArea.Caret.Offset = value;
        }

        // Forget a bracket deleted by hand, otherwise its anchor moves on and a later ')' is taken for it.
        private void OnDocumentChanging(DocumentChangeEventArgs e)
        {
            if (e.RemovalLength > 0)
                _inserted.RemoveAll(a => a.IsDeleted || a.Offset >= e.Offset && a.Offset < e.Offset + e.RemovalLength);
        }

        private void OnTextEntered(TextCompositionEventArgs e)
        {
            if (e.Text.Length != 1 || IsBoxSelection(_editor.TextArea))
                return;

            var typed = e.Text[0];
            var isQuote = Quotes.IndexOf(typed) >= 0;
            if (!isQuote && !Pairs.ContainsKey(typed))
                return;

            // Only before whitespace, line end or a closing char, so ( before a word stays alone.
            if (Caret < Document.TextLength && !ClosesHere(Document.GetCharAt(Caret)))
                return;

            if (isQuote && !OpensLiteral())
                return;

            Close(isQuote ? typed : Pairs[typed]);
        }

        private void OnTextEntering(TextCompositionEventArgs e)
        {
            if (e.Text.Length != 1 || !AllPairs.ContainsValue(e.Text[0]) || IsBoxSelection(_editor.TextArea))
                return;

            var caret = Caret;
            if (Quotes.IndexOf(e.Text[0]) >= 0 && IsEscaped(caret, e.Text[0]))
                return;

            var inserted = InsertedAt(caret, e.Text[0]);
            if (inserted == null)
                return;

            _inserted.Remove(inserted);
            Caret = caret + 1;
            e.Handled = true;
        }

        private void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (Keyboard.Modifiers != ModifierKeys.None || IsBoxSelection(_editor.TextArea))
                return;

            if (e.Key == Key.Back)
                e.Handled = RemoveEmptyPair();
            else if (e.Key == Key.Enter)
                e.Handled = OpenBlock();
        }

        private bool RemoveEmptyPair()
        {
            var caret = Caret;
            if (caret == 0 || caret >= Document.TextLength || !_editor.TextArea.Selection.IsEmpty)
                return false;

            if (!AllPairs.TryGetValue(Document.GetCharAt(caret - 1), out var closing) || InsertedAt(caret, closing) == null)
                return false;

            Document.Remove(caret - 1, 2);
            return true;
        }

        // "if (x) {|}" -> braces on their own lines, caret indented between them.
        private bool OpenBlock()
        {
            var caret = Caret;
            if (caret == 0 || caret >= Document.TextLength || Document.GetCharAt(caret - 1) != '{' || Document.GetCharAt(caret) != '}')
                return false;

            var line = Document.GetLineByOffset(caret);
            var lineText = Document.GetText(line.Offset, line.Length);
            var indent = lineText.Substring(0, lineText.Length - lineText.TrimStart().Length);
            var head = Document.GetText(line.Offset, caret - 1 - line.Offset).TrimEnd();
            var newLine = NewLine(line);
            var unit = _editor.Options.IndentationString;

            var braceOnItsOwnLine = head.Trim().Length == 0;
            var start = braceOnItsOwnLine ? caret - 1 : line.Offset + head.Length;
            var opening = braceOnItsOwnLine ? "{" : newLine + indent + "{";

            Document.Replace(start, caret + 1 - start, opening + newLine + indent + unit + newLine + indent + "}");
            Caret = start + opening.Length + newLine.Length + indent.Length + unit.Length;
            return true;
        }

        private string NewLine(DocumentLine line)
        {
            var delimited = line.DelimiterLength > 0 ? line : line.PreviousLine;
            return delimited == null || delimited.DelimiterLength == 0
                ? Environment.NewLine
                : Document.GetText(delimited.EndOffset, delimited.DelimiterLength);
        }

        // Not after a letter (don't), and not inside an open literal or // comment.
        private bool OpensLiteral()
        {
            var before = LineBefore(Caret - 1);
            if (before.Length > 0 && (char.IsLetterOrDigit(before[before.Length - 1]) || before[before.Length - 1] == '_'))
                return false;

            return OpenAt(before, out _) == '\0';
        }

        // \" inside "..." isn't the end. "\\" ends with an escaped backslash, @"..." has no escapes.
        private bool IsEscaped(int caret, char quote)
        {
            var before = LineBefore(caret);
            if (OpenAt(before, out var verbatim) != quote || verbatim)
                return false;

            var backslashes = before.Length - before.TrimEnd('\\').Length;
            return backslashes % 2 == 1;
        }

        private string LineBefore(int offset)
        {
            var line = Document.GetLineByOffset(offset);
            return Document.GetText(line.Offset, offset - line.Offset);
        }

        private static char OpenAt(string text, out bool verbatim)
        {
            var open = '\0';
            verbatim = false;

            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (open == '\0')
                {
                    if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
                        return '/';
                    if (c == '"' || c == '\'')
                    {
                        open = c;
                        verbatim = c == '"' && i > 0 && (text[i - 1] == '@' || i > 1 && text[i - 1] == '$' && text[i - 2] == '@');
                    }
                }
                else if (!verbatim && c == '\\')
                {
                    i++;
                }
                else if (c == open)
                {
                    if (verbatim && i + 1 < text.Length && text[i + 1] == '"')
                    {
                        i++; // "" inside @"..."
                    }
                    else
                    {
                        open = '\0';
                        verbatim = false;
                    }
                }
            }

            return open;
        }

        private TextAnchor InsertedAt(int offset, char closing)
        {
            _inserted.RemoveAll(a => a.IsDeleted);
            if (offset >= Document.TextLength || Document.GetCharAt(offset) != closing)
                return null;

            return _inserted.FirstOrDefault(a => a.Offset == offset);
        }

        internal static bool ClosesHere(char next)
        {
            return char.IsWhiteSpace(next) || next == ')' || next == ']' || next == '}' || next == ';' || next == ',';
        }
    }
}
