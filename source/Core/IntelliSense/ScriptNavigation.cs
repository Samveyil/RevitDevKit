using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Linq;
using System.Threading;

namespace RevitDevKit.Core.IntelliSense
{
    public sealed class SymbolInfoText
    {
        // Like VS quick info: "(local variable) List<Wall> walls".
        public string Signature { get; set; }
        public string Documentation { get; set; }
        public string Returns { get; set; }

        // 1-based line, 0-based columns.
        public int Line { get; set; }
        public int StartColumn { get; set; }
        public int EndColumn { get; set; }

        // 0 when the name comes from an assembly, nothing to go to.
        public int DefinitionLine { get; set; }
        public int DefinitionColumn { get; set; }
        public int DefinitionLength { get; set; }

        public bool HasDefinition => DefinitionLine > 0;
    }

    public static class ScriptNavigation
    {
        private static readonly SymbolDisplayFormat Format = DisplayFormat(SymbolDisplayTypeQualificationStyle.NameOnly);

        private static readonly SymbolDisplayFormat TypeFormat =
            DisplayFormat(SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces);

        private static SymbolDisplayFormat DisplayFormat(SymbolDisplayTypeQualificationStyle qualification) => new SymbolDisplayFormat(
            globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
            typeQualificationStyle: qualification,
            genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters | SymbolDisplayGenericsOptions.IncludeVariance,
            memberOptions: SymbolDisplayMemberOptions.IncludeParameters | SymbolDisplayMemberOptions.IncludeType
                           | SymbolDisplayMemberOptions.IncludeContainingType | SymbolDisplayMemberOptions.IncludeConstantValue
                           | SymbolDisplayMemberOptions.IncludeRef,
            delegateStyle: SymbolDisplayDelegateStyle.NameAndSignature,
            extensionMethodStyle: SymbolDisplayExtensionMethodStyle.StaticMethod,
            parameterOptions: SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeName
                              | SymbolDisplayParameterOptions.IncludeDefaultValue | SymbolDisplayParameterOptions.IncludeParamsRefOut
                              | SymbolDisplayParameterOptions.IncludeExtensionThis,
            propertyStyle: SymbolDisplayPropertyStyle.ShowReadWriteDescriptor,
            localOptions: SymbolDisplayLocalOptions.IncludeType,
            kindOptions: SymbolDisplayKindOptions.IncludeTypeKeyword,
            miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes | SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers
                                  | SymbolDisplayMiscellaneousOptions.UseErrorTypeSymbolName);

        // line is 1-based, column 0-based. The name right before the caret counts too.
        public static SymbolInfoText Get(string userCode, int line, int column, CancellationToken token)
        {
            var lineText = ScriptCompletion.LineAt(userCode, line);
            if (lineText == null || column > lineText.Length)
                return null;

            var script = ScriptCompletion.Analyze(userCode, line, lineText, token);
            if (script == null)
                return null;

            var position = script.LineStart + column;
            var nameToken = NameAt(script.Root, position);
            if (nameToken == default)
                return null;

            var symbol = SymbolOf(script.Model, nameToken, token, out var overloads);
            if (symbol == null)
                return null;

            var nameLine = script.Text.Lines.GetLinePosition(nameToken.SpanStart);
            var info = new SymbolInfoText
            {
                Signature = Describe(symbol, overloads),
                Documentation = SymbolDocumentation.Summary(symbol, token),
                Returns = SymbolDocumentation.Returns(symbol, token),
                Line = nameLine.Line - script.Prepared.LineOffset + 1,
                StartColumn = nameLine.Character,
                EndColumn = nameLine.Character + nameToken.Span.Length
            };

            // In the user's lines, not the fragment wrapper.
            var location = symbol.Locations.FirstOrDefault(l => l.IsInSource && l.SourceTree == script.Root.SyntaxTree);
            if (location != null)
            {
                var start = location.GetLineSpan().StartLinePosition;
                var userLine = start.Line - script.Prepared.LineOffset + 1;
                if (userLine >= 1)
                {
                    info.DefinitionLine = userLine;
                    info.DefinitionColumn = start.Character;
                    info.DefinitionLength = location.SourceSpan.Length;
                }
            }

            return info;
        }

        private static SyntaxToken NameAt(SyntaxNode root, int position)
        {
            foreach (var at in new[] { position, position - 1 })
            {
                if (at < 0) continue;
                var token = root.FindToken(at);
                if (token.Span.Contains(at) && IsName(token)) return token;
            }
            return default;
        }

        private static bool IsName(SyntaxToken token) =>
            token.IsKind(SyntaxKind.IdentifierToken) || token.IsKind(SyntaxKind.ThisKeyword) || token.IsKind(SyntaxKind.BaseKeyword)
            || SyntaxFacts.IsPredefinedType(token.Kind());

        private static ISymbol SymbolOf(SemanticModel model, SyntaxToken token, CancellationToken token2, out int overloads)
        {
            overloads = 0;
            var node = token.Parent;

            var declared = model.GetDeclaredSymbol(node, token2);
            if (declared != null && Identifier(node) == token)
                return declared;

            // "new Wall(...)" points at the constructor, like in VS.
            var info = model.GetSymbolInfo(node, token2);
            var symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
            if (symbol == null && node is PredefinedTypeSyntax)
                symbol = model.GetTypeInfo(node, token2).Type;
            if (symbol == null)
                return null;

            if (symbol is IMethodSymbol method && method.MethodKind != MethodKind.Constructor && node is ExpressionSyntax expression)
                overloads = model.GetMemberGroup(expression, token2).Length - 1;

            return symbol;
        }

        private static SyntaxToken Identifier(SyntaxNode node)
        {
            switch (node)
            {
                case VariableDeclaratorSyntax variable: return variable.Identifier;
                case ParameterSyntax parameter: return parameter.Identifier;
                case MethodDeclarationSyntax method: return method.Identifier;
                case LocalFunctionStatementSyntax function: return function.Identifier;
                case BaseTypeDeclarationSyntax type: return type.Identifier;
                case PropertyDeclarationSyntax property: return property.Identifier;
                case ForEachStatementSyntax loop: return loop.Identifier;
                case SingleVariableDesignationSyntax designation: return designation.Identifier;
                case CatchDeclarationSyntax exception: return exception.Identifier;
                case EnumMemberDeclarationSyntax member: return member.Identifier;
                case TypeParameterSyntax typeParameter: return typeParameter.Identifier;
                case DelegateDeclarationSyntax @delegate: return @delegate.Identifier;
                case EventDeclarationSyntax @event: return @event.Identifier;
                case ConstructorDeclarationSyntax constructor: return constructor.Identifier;
                default: return default;
            }
        }

        private static string Describe(ISymbol symbol, int overloads)
        {
            string text;
            switch (symbol)
            {
                case ILocalSymbol local:
                    text = (local.IsConst ? "(constant) " : "(local variable) ") + local.ToDisplayString(Format);
                    break;
                case IParameterSymbol parameter:
                    text = "(parameter) " + parameter.ToDisplayString(Format);
                    break;
                case IRangeVariableSymbol range:
                    text = "(range variable) " + range.ToDisplayString(Format);
                    break;
                case IFieldSymbol field when field.ContainingType?.TypeKind == TypeKind.Enum:
                    text = field.ToDisplayString(Format);
                    break;
                case IFieldSymbol field:
                    text = (field.IsConst ? "(constant) " : "(field) ") + field.ToDisplayString(Format);
                    break;
                case IMethodSymbol method when method.ReducedFrom != null || method.IsExtensionMethod:
                    text = "(extension) " + (method.ReducedFrom ?? method).ToDisplayString(Format);
                    break;
                case INamedTypeSymbol type:
                    text = type.ToDisplayString(TypeFormat);
                    break;
                case INamespaceSymbol ns:
                    text = "namespace " + ns.ToDisplayString();
                    break;
                default:
                    text = symbol.ToDisplayString(Format);
                    break;
            }

            if (overloads > 0)
                text += string.Format(Localization.ScriptEditorStrings.QuickInfoOverloads, overloads);
            return text;
        }
    }
}
