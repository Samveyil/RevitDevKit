using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace RevitDevKit.Core.IntelliSense
{
    // Script Editor's Format Document (Ctrl+K, D) and Format Selection (Ctrl+K, F): Roslyn's own formatter, the one
    // Visual Studio uses, with its default C# style. A script without a class is parsed as C# script, which takes
    // statements, #r and using lines at the top level as they are.
    public static class ScriptFormatter
    {
        // The formatter's services come from MEF: put together once, on first use, which takes about a second.
        private static AdhocWorkspace _workspace;
        private static readonly object Sync = new object();

        private static AdhocWorkspace Workspace
        {
            get
            {
                lock (Sync) return _workspace ?? (_workspace = new AdhocWorkspace());
            }
        }

        // The changes that format the code, or the lines of [start, start + length) in it; to be applied from the last.
        // Edits rather than the new text: the caret, the selection and the undo stay where they belong.
        public static IList<TextChange> Changes(string code, int start, int length, string newLine, int indentSize, CancellationToken token = default)
        {
            ResolverOrder.PutDevKitFirst();
            var options = CSharpParseOptions.Default
                .WithLanguageVersion(LanguageVersion.Latest)
                .WithKind(SourceCodeKind.Script);
            var tree = CSharpSyntaxTree.ParseText(code ?? string.Empty, options, cancellationToken: token);
            var root = tree.GetRoot(token);

            var workspace = Workspace;
            var formatting = workspace.Options
                .WithChangedOption(FormattingOptions.NewLine, LanguageNames.CSharp, newLine)
                .WithChangedOption(FormattingOptions.UseTabs, LanguageNames.CSharp, false)
                .WithChangedOption(FormattingOptions.IndentationSize, LanguageNames.CSharp, indentSize)
                .WithChangedOption(FormattingOptions.TabSize, LanguageNames.CSharp, indentSize);

            var span = length > 0 ? new TextSpan(start, length) : root.FullSpan;
            return Formatter.GetFormattedTextChanges(root, span, workspace, formatting, token)
                .OrderByDescending(c => c.Span.Start)
                .ToList();
        }

        // On a thread of its own while the editor opens, so the first Ctrl+K, D does not wait for MEF.
        public static void Warm() => Changes("var a=1;", 0, 0, "\n", 4);
    }
}
