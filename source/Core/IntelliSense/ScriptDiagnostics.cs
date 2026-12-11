using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using RevitDevKit.Core.Compiler;
using RevitDevKit.Localization;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace RevitDevKit.Core.IntelliSense
{
    // An error or a warning in the script as it is being typed, in the script's own lines and columns (from 0).
    public sealed class ScriptDiagnostic
    {
        public int StartLine { get; set; }
        public int StartColumn { get; set; }
        public int EndLine { get; set; }
        public int EndColumn { get; set; }
        public bool IsError { get; set; }
        public string Id { get; set; }
        public string Message { get; set; }
    }

    // What the compiler would say about the script, without building it: the editor underlines it while the user types.
    // The script is prepared and bound exactly as for a run (ScriptSource, the completion's references), so the
    // editor shows the same errors a run would.
    public static class ScriptDiagnostics
    {
        public static List<ScriptDiagnostic> Get(string userCode, CancellationToken token)
        {
            var prepared = ScriptSource.Prepare(userCode);
            var tree = CSharpSyntaxTree.ParseText(prepared.Code, ScriptCompiler.CreateParseOptions(), cancellationToken: token);
            var compilation = ScriptCompletion.BaseCompilation(prepared.ExtraReferences).AddSyntaxTrees(tree);

            var userLines = (userCode ?? string.Empty).Replace("\r\n", "\n").Split('\n').Length;
            var result = new List<ScriptDiagnostic>();

            foreach (var d in compilation.GetDiagnostics(token))
            {
                if (d.Severity != DiagnosticSeverity.Error && d.Severity != DiagnosticSeverity.Warning) continue;
                if (!d.Location.IsInSource || d.Location.SourceTree != tree) continue;

                // The wrapper's lines (usings, the class around a fragment) are not the user's: only what falls in theirs.
                var span = d.Location.GetLineSpan();
                var startLine = span.StartLinePosition.Line - prepared.LineOffset;
                var endLine = span.EndLinePosition.Line - prepared.LineOffset;
                if (startLine < 0 || startLine >= userLines) continue;
                if (endLine >= userLines) endLine = userLines - 1;

                result.Add(new ScriptDiagnostic
                {
                    StartLine = startLine,
                    StartColumn = span.StartLinePosition.Character,
                    EndLine = endLine,
                    EndColumn = endLine == span.EndLinePosition.Line - prepared.LineOffset ? span.EndLinePosition.Character : int.MaxValue,
                    IsError = d.Severity == DiagnosticSeverity.Error,
                    Id = d.Id,
                    Message = d.GetMessage(Language.Culture)
                });
            }

            // Errors over warnings where both lie in one place; the first ones the compiler reports first.
            return result.OrderByDescending(r => r.IsError).ThenBy(r => r.StartLine).ThenBy(r => r.StartColumn).ToList();
        }
    }
}
