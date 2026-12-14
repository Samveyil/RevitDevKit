using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace RevitDevKit.Core.IntelliSense
{
    // Roslyn's formatter (the one VS uses) with the default C# style. Class-less scripts are parsed as C# script.
    public static class ScriptFormatter
    {
        // MEF composition, about a second on first use.
        private static AdhocWorkspace _workspace;
        private static readonly object Sync = new object();

        private static AdhocWorkspace Workspace
        {
            get
            {
                lock (Sync) return _workspace ?? (_workspace = new AdhocWorkspace());
            }
        }

        // Returned in reverse order. Edits, not new text, so caret, selection and undo stay put.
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

        // Warm up on a background thread so the first Ctrl+K, D doesn't wait.
        public static void Warm() => Changes("var a=1;", 0, 0, "\n", 4);
    }
}
