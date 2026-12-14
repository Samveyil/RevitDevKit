using ICSharpCode.AvalonEdit.Document;
using RevitDevKit.Core.IntelliSense;
using RevitDevKit.Core.Output;
using RevitDevKit.Localization;
using System;
using System.Threading.Tasks;

namespace RevitDevKit.UI.ScriptEditor
{
    // Applied as edits in one undo step. Broken code is formatted as far as it parses, like VS.
    internal static class CodeFormatting
    {
        private static bool _warmed;

        // The formatter takes a second to set up the first time.
        public static void Warm()
        {
            if (_warmed) return;
            _warmed = true;
            Task.Run(() =>
            {
                try { ScriptFormatter.Warm(); }
                catch (Exception ex) { ConsoleOutput.Debug(string.Format(ScriptEditorStrings.FormatFailed, ex.Message)); }
            });
        }

        // false if nothing changed.
        public static bool Apply(TextDocument document, int start = 0, int length = 0)
        {
            try
            {
                if (length > 0)
                {
                    var first = document.GetLineByOffset(start);
                    var last = document.GetLineByOffset(Math.Min(document.TextLength, start + length));
                    start = first.Offset;
                    length = last.EndOffset - first.Offset;
                }

                var text = document.Text;
                var changes = ScriptFormatter.Changes(text, start, length, NewLineOf(document), 4);
                if (changes.Count == 0) return false;

                // Last to first so earlier offsets stay valid.
                document.BeginUpdate();
                try
                {
                    foreach (var change in changes)
                        document.Replace(change.Span.Start, change.Span.Length, change.NewText);
                }
                finally { document.EndUpdate(); }
                return true;
            }
            catch (Exception ex)
            {
                ConsoleOutput.Warning(string.Format(ScriptEditorStrings.FormatFailed, ex.Message));
                return false;
            }
        }

        // Keep the document's own line endings.
        private static string NewLineOf(TextDocument document)
        {
            var line = document.GetLineByNumber(1);
            return line.DelimiterLength == 0 ? Environment.NewLine : document.GetText(line.EndOffset, line.DelimiterLength);
        }
    }
}
