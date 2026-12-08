using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Xml;

namespace RevitDevKit.UI.ScriptEditor
{
    // AvalonEdit's C# highlighting marks a name as a method call only when '(' follows it, so a generic call such as
    // .Cast<Element>() or All<Wall>() stays plain. The editor uses its own copy of that definition with one more rule
    // for "Name<...>(": AvalonEdit's registered definition is left as it is.
    // Its colours are for a white background. The dark theme has a copy of its own in colours close to Visual Studio's
    // dark theme, the same rules with other colours; bold stays where AvalonEdit has it.
    internal static class CSharpHighlighting
    {
        private const string Resource = "ICSharpCode.AvalonEdit.Highlighting.Resources.CSharp-Mode.xshd";

        // A name, then a type argument list (three levels of nesting at most) and '('. Inside <...> only what type
        // arguments are made of, so a comparison like "a < b && c > (d)" is not taken for one.
        private const string TypeArguments = @"[\w\s.,\[\]?]*";
        private const string GenericCall =
            @"\b[\d\w_]+(?=\s*<" + TypeArguments + @"(?:<" + TypeArguments + @"(?:<" + TypeArguments + @">" + TypeArguments + @")*>" + TypeArguments + @")*>\s*\()";

        // The named colours of AvalonEdit's C# definition, on a dark background. A name missing here keeps its colour.
        private static readonly Dictionary<string, Color> DarkColors = new Dictionary<string, Color>
        {
            ["Comment"] = Rgb(0x57, 0xA6, 0x4A),
            ["String"] = Rgb(0xD6, 0x9D, 0x85),
            ["StringInterpolation"] = Rgb(0xDC, 0xDC, 0xDC),
            ["Char"] = Rgb(0xD6, 0x9D, 0x85),
            ["Preprocessor"] = Rgb(0x9B, 0x9B, 0x9B),
            ["ValueTypeKeywords"] = Rgb(0x56, 0x9C, 0xD6),
            ["ReferenceTypeKeywords"] = Rgb(0x56, 0x9C, 0xD6),
            ["MethodCall"] = Rgb(0xDC, 0xDC, 0xAA),
            ["NumberLiteral"] = Rgb(0xB5, 0xCE, 0xA8),
            ["Keywords"] = Rgb(0x56, 0x9C, 0xD6),
            ["GotoKeywords"] = Rgb(0xD8, 0xA0, 0xDF),
            ["ContextKeywords"] = Rgb(0xD8, 0xA0, 0xDF),
            ["ExceptionKeywords"] = Rgb(0xD8, 0xA0, 0xDF),
            ["CheckedKeyword"] = Rgb(0x9B, 0x9B, 0x9B),
            ["UnsafeKeywords"] = Rgb(0xD7, 0xBA, 0x7D),
            ["OperatorKeywords"] = Rgb(0xF4, 0x8F, 0xB1),
            ["ParameterModifiers"] = Rgb(0xF4, 0x8F, 0xB1),
            ["Modifiers"] = Rgb(0x56, 0x9C, 0xD6),
            ["Visibility"] = Rgb(0x56, 0x9C, 0xD6),
            ["NamespaceKeywords"] = Rgb(0x4E, 0xC9, 0xB0),
            ["GetSetAddRemove"] = Rgb(0xD7, 0xBA, 0x7D),
            ["TrueFalse"] = Rgb(0x4E, 0xC9, 0xB0),
            ["TypeKeywords"] = Rgb(0x4E, 0xC9, 0xB0),
            ["SemanticKeywords"] = Rgb(0x4E, 0xC9, 0xB0)
        };

        private static IHighlightingDefinition _light;
        private static IHighlightingDefinition _dark;

        public static IHighlightingDefinition For(bool dark) =>
            dark ? _dark ?? (_dark = Create(true) ?? Shared()) : _light ?? (_light = Create(false) ?? Shared());

        private static IHighlightingDefinition Create(bool dark)
        {
            IHighlightingDefinition definition;
            using (var stream = typeof(HighlightingManager).Assembly.GetManifestResourceStream(Resource))
            {
                if (stream == null)
                    return null;

                XshdSyntaxDefinition xshd;
                using (var reader = XmlReader.Create(stream))
                    xshd = HighlightingLoader.LoadXshd(reader);

                if (dark)
                {
                    foreach (var color in xshd.Elements.OfType<XshdColor>())
                        if (color.Name != null && DarkColors.TryGetValue(color.Name, out var value))
                            color.Foreground = new SimpleHighlightingBrush(value);
                }

                definition = HighlightingLoader.Load(xshd, HighlightingManager.Instance);
            }

            var methodCall = definition.GetNamedColor("MethodCall");
            if (methodCall == null)
                return null;

            definition.MainRuleSet.Rules.Add(new HighlightingRule
            {
                Regex = new Regex(GenericCall, RegexOptions.CultureInvariant),
                Color = methodCall
            });
            return definition;
        }

        private static IHighlightingDefinition Shared() => HighlightingManager.Instance.GetDefinition("C#");

        private static Color Rgb(byte r, byte g, byte b) => Color.FromRgb(r, g, b);
    }
}
