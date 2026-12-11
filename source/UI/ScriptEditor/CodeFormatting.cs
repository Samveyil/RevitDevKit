using ICSharpCode.AvalonEdit.Document;
using RevitDevKit.Core.IntelliSense;
using RevitDevKit.Core.Output;
using RevitDevKit.Localization;
using System;
using System.Threading.Tasks;

namespace RevitDevKit.UI.ScriptEditor
{
    // Format Document and Format Selection of Script Editor: Roslyn's formatter applied to the document as edits, one
    // undo step. Code with errors is formatted as far as it parses, as in Visual Studio.
    internal static class CodeFormatting
    {
        private static bool _warmed;

        // While the editor opens: the formatter's services take a second to put together the first time.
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

        // The whole document, or the whole lines of [start, start + length). False if nothing changed.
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

                // From the last change to the first, so the offsets of the ones before stay right.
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

        // The document's own line ends: the formatter's new lines match the ones already there.
        private static string NewLineOf(TextDocument document)
        {
            var line = document.GetLineByNumber(1);
            return line.DelimiterLength == 0 ? Environment.NewLine : document.GetText(line.EndOffset, line.DelimiterLength);
        }
    }
}
