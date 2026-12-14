using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Indentation;

namespace RevitDevKit.UI.ScriptEditor
{
    // Like VS: Enter on an indented blank line leaves no spaces behind.
    internal sealed class BlankLineIndentation : DefaultIndentationStrategy
    {
        public override void IndentLine(TextDocument document, DocumentLine line)
        {
            // Take the indent before the line above loses it.
            base.IndentLine(document, line);

            var previous = line?.PreviousLine;
            if (previous == null || previous.Length == 0)
                return;

            var indentation = TextUtilities.GetWhitespaceAfter(document, previous.Offset);
            if (indentation.Length == previous.Length)
                document.Remove(indentation);
        }
    }
}
