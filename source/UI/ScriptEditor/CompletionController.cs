using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using RevitDevKit.Core.IntelliSense;
using RevitDevKit.Core.Output;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using RevitDevKit.Localization;

namespace RevitDevKit.UI.ScriptEditor
{
    // IntelliSense: completion list on '.', first letter or Ctrl+Space; overloads on '(' and ','; types after '<' of a generic.
    internal sealed class CompletionController
    {
        private static int _warmed;

        private readonly TextEditor _editor;
        private readonly BracketController _brackets;
        private CompletionWindow _window;
        private OverloadInsightWindow _insight;
        private CancellationTokenSource _pending;
        private CancellationTokenSource _pendingSignatures;
        private readonly System.Windows.Threading.DispatcherTimer _followCaret;

        private CompletionController(TextEditor editor)
        {
            _editor = editor;
            editor.TextArea.TextEntering += (s, e) => EditorGuard.Run(() => OnTextEntering(e));
            editor.TextArea.TextEntered += (s, e) => EditorGuard.Run(() => OnTextEntered(e));
            editor.TextArea.PreviewKeyDown += (s, e) => EditorGuard.Run(() => OnPreviewKeyDown(e));

            // After the handlers above, so an open list takes its name before ')' is stepped over.
            _brackets = BracketController.Attach(editor);

            // Overloads follow the caret inside the call and close outside it.
            _followCaret = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background, editor.Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(150)
            };
            _followCaret.Tick += (s, e) =>
            {
                _followCaret.Stop();
                if (_insight != null) EditorGuard.Run(() => RequestSignatures(withList: false));
            };
            editor.TextArea.Caret.PositionChanged += (s, e) =>
            {
                if (_insight == null) return;
                _followCaret.Stop();
                _followCaret.Start();
            };
        }

        public static void Attach(TextEditor editor)
        {
            new CompletionController(editor);

            if (Interlocked.Exchange(ref _warmed, 1) == 0)
                Task.Run(() => Safe(ScriptCompletion.Warm));
        }

        // A name picked in box selection would go into one line only.
        private bool InBoxSelection => BracketController.IsBoxSelection(_editor.TextArea);

        private void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (e.Key != Key.Space || InBoxSelection)
                return;

            if (Keyboard.Modifiers == ModifierKeys.Control)
                Request(true);
            else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
                RequestSignatures();
            else
                return;

            e.Handled = true;
        }

        private void OnTextEntered(TextCompositionEventArgs e)
        {
            if (e.Text.Length != 1 || InBoxSelection)
                return;

            var c = e.Text[0];
            // ',' shows overloads only, the list waits for the space: "Show(wall, ".
            if (c == ',')
            {
                RequestSignatures(withList: false);
                return;
            }

            if (c == '(' || c == ' ' && AfterArgumentStart())
            {
                RequestSignatures();
                return;
            }

            if (c == ')')
                _insight?.Close();

            if (_window != null)
                return;

            // Generic or comparison? Only binding the name before '<' tells.
            if (c == '<')
            {
                Request(true, afterAngle: true);
                return;
            }

            var caret = _editor.TextArea.Caret.Offset;
            var firstLetter = (char.IsLetter(c) || c == '_') && (caret < 2 || !IsIdentifierChar(_editor.Document.GetCharAt(caret - 2)));

            if (c == '.' || firstLetter)
                Request(false);
        }

        // '.', '(', '<', '>' accept the selection like in VS; anything else just closes the list.
        private void OnTextEntering(TextCompositionEventArgs e)
        {
            if (_window == null || e.Text.Length == 0 || IsIdentifierChar(e.Text[0]))
                return;

            if (".(<>".IndexOf(e.Text[0]) >= 0 && SelectionMatchesTypedText())
                _window.CompletionList.RequestInsertion(e);
            else
                _window.Close();
        }

        // Qualified enum (ElementExtensions.LocationType) or enum value (LocationType.StartPoint).
        private static CompletionEntry Qualified(string name, IList<CompletionEntry> entries)
        {
            var last = name.Substring(name.LastIndexOf('.') + 1);
            var type = entries.FirstOrDefault(e => e.Name == last && e.Kind == CompletionKind.Enum);
            if (type != null)
                return new CompletionEntry { Name = name, Kind = CompletionKind.Enum, Description = type.Description };

            return new CompletionEntry
            {
                Name = name,
                Kind = name.Contains('.') ? CompletionKind.EnumMember : CompletionKind.Local
            };
        }

        private bool AfterArgumentStart()
        {
            var document = _editor.Document;
            var offset = _editor.TextArea.Caret.Offset - 1;
            while (offset >= 0 && document.GetCharAt(offset) == ' ')
                offset--;

            return offset >= 0 && (document.GetCharAt(offset) == ',' || document.GetCharAt(offset) == '(');
        }

        private bool SelectionMatchesTypedText()
        {
            var selected = _window.CompletionList.SelectedItem;
            var typedLength = _window.EndOffset - _window.StartOffset;
            if (selected == null || typedLength <= 0)
                return false;

            var typed = _editor.Document.GetText(_window.StartOffset, typedLength);
            return selected.Text.StartsWith(typed, StringComparison.OrdinalIgnoreCase);
        }

        private async void Request(bool explicitRequest, bool afterAngle = false)
        {
            _pending?.Cancel();
            var pending = _pending = new CancellationTokenSource();

            var document = _editor.Document;
            var caret = _editor.TextArea.Caret.Offset;
            var line = document.GetLineByOffset(caret);
            var code = document.Text;
            var lineNumber = line.LineNumber;
            var column = caret - line.Offset;

            ScriptCompletionList list;
            try
            {
                list = await Task.Run(() => ScriptCompletion.Get(code, lineNumber, column, explicitRequest, pending.Token), pending.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                ConsoleOutput.Debug(string.Format(ScriptEditorStrings.CompletionFailed, ex.Message));
                return;
            }

            // Not every caller has a WPF sync context.
            _ = _editor.Dispatcher.BeginInvoke(new Action(() => EditorGuard.Run(() => Show(list, pending, line, afterAngle))));
        }

        private void Show(ScriptCompletionList list, CancellationTokenSource pending, DocumentLine line, bool afterAngle)
        {
            if (pending != _pending || list == null || _window != null || InBoxSelection)
                return;

            // For a comparison the request returns the plain scope.
            if (afterAngle && !list.IsTypeArguments)
                return;

            // User may have kept typing.
            var document = _editor.Document;
            var wordStart = line.Offset + list.WordStart;
            var caretNow = _editor.TextArea.Caret.Offset;
            if (line.IsDeleted || caretNow < wordStart || caretNow > line.EndOffset)
                return;

            var typed = document.GetText(wordStart, caretNow - wordStart);
            foreach (var c in typed)
            {
                if (!IsIdentifierChar(c))
                    return;
            }

            if (afterAngle)
            {
                var next = caretNow < document.TextLength ? document.GetCharAt(caretNow) : '\n';
                if (next != '>' && (next == '(' || BracketController.ClosesHere(next)))
                    _brackets.Close('>');
            }

            ShowWindow(list.Entries, wordStart, typed, list.Suggestions.Count > 0 ? list.Suggestions : null);
        }

        private void ShowWindow(IList<CompletionEntry> entries, int wordStart, string typed, IList<string> suggested = null)
        {
            var window = new CompletionListWindow(_editor.TextArea, OwnWindowInFront) { Width = 320 };
            Shared.DevKitTheme.ApplyToPopup(window);
            window.StartOffset = wordStart;

            var data = window.CompletionList.CompletionData;
            if (suggested != null)
            {
                foreach (var name in suggested)
                {
                    var entry = entries.FirstOrDefault(e => e.Name == name) ?? Qualified(name, entries);
                    data.Add(new CompletionItem(entry, 1));
                }
            }

            foreach (var entry in entries)
            {
                if (suggested == null || !suggested.Contains(entry.Name))
                    data.Add(new CompletionItem(entry, 0));
            }

            window.Closed += (s, e) =>
            {
                if (_window == window)
                    _window = null;
            };

            _window = window;
            window.Show();

            if (typed.Length > 0)
                window.CompletionList.SelectItem(typed);
            else if (suggested != null && data.Count > 0)
                window.CompletionList.SelectedItem = data[0];
        }

        private async void RequestSignatures(bool withList = true)
        {
            _pendingSignatures?.Cancel();
            var pending = _pendingSignatures = new CancellationTokenSource();

            var document = _editor.Document;
            var caret = _editor.TextArea.Caret.Offset;
            var line = document.GetLineByOffset(caret);
            var code = document.Text;
            var lineNumber = line.LineNumber;
            var column = caret - line.Offset;

            ScriptSignatures signatures;
            ScriptCompletionList list;
            try
            {
                (signatures, list) = await Task.Run(() =>
                {
                    var found = ScriptSignatureHelp.Get(code, lineNumber, column, pending.Token);
                    var scope = withList && found != null && found.Suggestions.Count > 0
                        ? ScriptCompletion.Get(code, lineNumber, column, true, pending.Token)
                        : null;
                    return (found, scope);
                }, pending.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                ConsoleOutput.Debug(string.Format(ScriptEditorStrings.SignatureHelpFailed, ex.Message));
                return;
            }

            _ = _editor.Dispatcher.BeginInvoke(new Action(() => EditorGuard.Run(() => ShowSignatures(signatures, list, pending))));
        }

        private void ShowSignatures(ScriptSignatures signatures, ScriptCompletionList list, CancellationTokenSource pending)
        {
            if (pending != _pendingSignatures || InBoxSelection)
                return;

            if (signatures == null)
            {
                _insight?.Close();
                return;
            }

            int start, end;
            try
            {
                start = _editor.Document.GetOffset(signatures.StartLine, signatures.StartColumn + 1);
                end = Math.Max(_editor.Document.GetOffset(signatures.EndLine, signatures.EndColumn + 1), _editor.TextArea.Caret.Offset);
            }
            catch (ArgumentOutOfRangeException)
            {
                return; // the text changed under the request
            }

            var caret = _editor.TextArea.Caret.Offset;
            if (caret < start || caret > end)
                return;

            var provider = new SignatureProvider(signatures);
            if (_insight != null)
            {
                // Keep the overload picked with the arrows.
                if (_insight.StartOffset == start && _insight.Provider is SignatureProvider old && old.PickedByUser &&
                    old.Count == provider.Count && provider.Takes(old.SelectedIndex, signatures.ArgumentIndex))
                    provider.SelectedIndex = old.SelectedIndex;

                _insight.Provider = provider;
                _insight.StartOffset = start;
                _insight.EndOffset = end;
            }
            else
            {
                var insight = new OverloadsWindow(_editor.TextArea, OwnWindowInFront)
                {
                    Provider = provider,
                    StartOffset = start,
                    EndOffset = end
                };
                Shared.DevKitTheme.ApplyToPopup(insight);
                insight.Closed += (s, e) =>
                {
                    if (_insight == insight)
                        _insight = null;
                };

                _insight = insight;
                insight.Show();
                ReturnFocusAfterClick(insight);
                KeepAboveLine(insight);
            }

            // After the overloads, so the list gets Up/Down first.
            if (list != null && _window == null)
                ShowWindow(list.Entries, caret, string.Empty, signatures.Suggestions);
        }

        // AvalonEdit puts overloads below the caret and moves them back on scroll; we want them above.
        private void ReturnFocusAfterClick(Window window)
        {
            window.AddHandler(Mouse.MouseUpEvent, new MouseButtonEventHandler((s, e) =>
                _editor.Dispatcher.BeginInvoke(new Action(() => EditorGuard.Run(() =>
                {
                    Window.GetWindow(_editor)?.Activate();
                    _editor.TextArea.Focus();
                })), System.Windows.Threading.DispatcherPriority.Input)), handledEventsToo: true);
        }

        private void KeepAboveLine(Window window)
        {
            void Place()
            {
                var textView = _editor.TextArea.TextView;
                var source = PresentationSource.FromVisual(textView);
                if (source?.CompositionTarget == null || !window.IsVisible)
                    return;

                var lineTop = textView.GetVisualPosition(_editor.TextArea.Caret.Position, VisualYPosition.LineTop) - textView.ScrollOffset;
                var screen = source.CompositionTarget.TransformFromDevice.Transform(textView.PointToScreen(lineTop));
                var top = screen.Y - window.ActualHeight;
                if (top >= SystemParameters.VirtualScreenTop && Math.Abs(window.Top - top) > 0.5)
                    window.Top = top;
            }

            window.SizeChanged += (s, e) => EditorGuard.Run(Place);
            window.LocationChanged += (s, e) => EditorGuard.Run(Place);
            Place();
        }

        private static void Safe(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                ConsoleOutput.Debug(string.Format(ScriptEditorStrings.CompletionWarmUpFailed, ex.Message));
            }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        // During a click none of our windows may be active for a moment, so check which window is in front.
        private bool OwnWindowInFront()
        {
            var front = GetForegroundWindow();
            return new Window[] { Window.GetWindow(_editor), _window, _insight }
                .Any(w => w != null && new WindowInteropHelper(w).Handle == front);
        }

        private static bool IsIdentifierChar(char c) => char.IsLetterOrDigit(c) || c == '_';
    }

    // AvalonEdit closes these when neither they nor the editor are active, which happens for a moment on a click.
    internal sealed class CompletionListWindow : CompletionWindow
    {
        private readonly Func<bool> _keepOpen;

        public CompletionListWindow(TextArea textArea, Func<bool> keepOpen) : base(textArea)
        {
            _keepOpen = keepOpen;
        }

        protected override bool CloseOnFocusLost => base.CloseOnFocusLost && !_keepOpen();
    }

    internal sealed class OverloadsWindow : OverloadInsightWindow
    {
        private readonly Func<bool> _keepOpen;

        public OverloadsWindow(TextArea textArea, Func<bool> keepOpen) : base(textArea)
        {
            _keepOpen = keepOpen;
        }

        protected override bool CloseOnFocusLost => base.CloseOnFocusLost && !_keepOpen();
    }

    internal sealed class CompletionItem : ICompletionData
    {
        private readonly CompletionEntry _entry;

        public CompletionItem(CompletionEntry entry, double priority)
        {
            _entry = entry;
            Priority = priority;
        }

        public ImageSource Image => CompletionIcons.For(_entry.Kind);

        // "Sta" finds LocationType.StartPoint like in VS.
        public string Text => _entry.Kind == CompletionKind.EnumMember
            ? _entry.Name.Substring(_entry.Name.LastIndexOf('.') + 1)
            : _entry.Name;

        public object Content => _entry.Name;
        public object Description => _entry.Description;
        public double Priority { get; }

        public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
        {
            textArea.Document.Replace(completionSegment, _entry.Name);
        }
    }

    // Drawn instead of images to avoid resources.
    internal static class CompletionIcons
    {
        private static readonly Dictionary<CompletionKind, ImageSource> Cache = new Dictionary<CompletionKind, ImageSource>();

        public static ImageSource For(CompletionKind kind)
        {
            if (kind == CompletionKind.Keyword)
                return null;

            if (!Cache.TryGetValue(kind, out var image))
                Cache[kind] = image = Draw(kind);

            return image;
        }

        private static ImageSource Draw(CompletionKind kind)
        {
            Glyph(kind, out var letter, out var color);

            var text = new FormattedText(letter, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                letter.Length > 1 ? 7 : 10, Brushes.White, 1);

            var group = new DrawingGroup();
            group.Children.Add(new GeometryDrawing(new SolidColorBrush(color), null, new RectangleGeometry(new Rect(0, 0, 16, 16), 3, 3)));
            group.Children.Add(new GeometryDrawing(Brushes.White, null,
                text.BuildGeometry(new Point((16 - text.Width) / 2, (16 - text.Height) / 2))));

            var image = new DrawingImage(group);
            image.Freeze();
            return image;
        }

        private static void Glyph(CompletionKind kind, out string letter, out Color color)
        {
            switch (kind)
            {
                case CompletionKind.Namespace: letter = "N"; color = Rgb(0x7F, 0x8C, 0x8D); break;
                case CompletionKind.Class: letter = "C"; color = Rgb(0xE6, 0x7E, 0x22); break;
                case CompletionKind.Struct: letter = "S"; color = Rgb(0xCA, 0x6F, 0x1E); break;
                case CompletionKind.Interface: letter = "I"; color = Rgb(0x34, 0x98, 0xDB); break;
                case CompletionKind.Enum: letter = "E"; color = Rgb(0xB7, 0x95, 0x0B); break;
                case CompletionKind.EnumMember: letter = "e"; color = Rgb(0xB7, 0x95, 0x0B); break;
                case CompletionKind.Delegate: letter = "D"; color = Rgb(0xA9, 0x32, 0x26); break;
                case CompletionKind.Method: letter = "M"; color = Rgb(0x8E, 0x44, 0xAD); break;
                case CompletionKind.Property: letter = "P"; color = Rgb(0x2E, 0x86, 0xC1); break;
                case CompletionKind.Field: letter = "F"; color = Rgb(0x17, 0xA5, 0x89); break;
                case CompletionKind.Event: letter = "Ev"; color = Rgb(0xD6, 0x89, 0x10); break;
                default: letter = "L"; color = Rgb(0x5D, 0x6D, 0x7E); break;
            }
        }

        private static Color Rgb(byte r, byte g, byte b) => Color.FromRgb(r, g, b);
    }
}
