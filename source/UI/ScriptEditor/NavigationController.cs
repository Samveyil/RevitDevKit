using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using RevitDevKit.Core.IntelliSense;
using RevitDevKit.Core.Output;
using RevitDevKit.Localization;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace RevitDevKit.UI.ScriptEditor
{
    // Finding one's way in a script, as in Visual Studio:
    // - the mouse over a name shows what it is: "(local variable) List<Wall> walls", a method with its parameters and
    //   overloads, with the description from the XML docs, and the errors underlined there (DiagnosticsController);
    // - F12 or Ctrl+click goes to where a name of the script is declared. A name from an assembly (Revit API, ExtStorage,
    //   DevKit's Doc and Print) has no source here: its description shows at the caret instead.
    internal sealed class NavigationController
    {
        // Lighter than the lines under the code: the tooltip's background is grey, and the underline colours are
        // too dark on it.
        private static readonly Brush ErrorBrush = Frozen(Color.FromRgb(0xFF, 0x80, 0x80));
        private static readonly Brush WarningBrush = Frozen(Color.FromRgb(0x56, 0xD3, 0x64));

        private readonly TextEditor _editor;
        private ToolTip _toolTip;
        private CancellationTokenSource _pending;
        private int _hoverOffset = -1;

        private NavigationController(TextEditor editor)
        {
            _editor = editor;
            var view = editor.TextArea.TextView;
            view.MouseHover += (s, e) => EditorGuard.Run(() => OnMouseHover(e));
            view.MouseHoverStopped += (s, e) => { _hoverOffset = -1; Close(); };
            view.VisualLinesChanged += (s, e) => Close();
            editor.TextArea.PreviewKeyDown += (s, e) => EditorGuard.Run(() => OnPreviewKeyDown(e));
            editor.TextArea.PreviewMouseLeftButtonDown += (s, e) => EditorGuard.Run(() => OnMouseDown(e));
            editor.TextArea.LostKeyboardFocus += (s, e) => Close();
            editor.Document.Changed += (s, e) => Close();
        }

        public static void Attach(TextEditor editor) => new NavigationController(editor);

        private void OnMouseHover(MouseEventArgs e)
        {
            var offset = OffsetAt(e);
            if (offset < 0) return;
            _hoverOffset = offset;

            // The errors at once; what the name is follows when the compiler has it.
            var errors = DiagnosticsController.MessagesAt(_editor, offset);
            if (errors.Count > 0) Show(errors, null, null);

            Lookup(offset, info =>
            {
                if (_hoverOffset != offset) return;
                if (info != null || errors.Count > 0) Show(errors, info, null);
            });
            e.Handled = true;
        }

        private void OnPreviewKeyDown(KeyEventArgs e)
        {
            Close();
            if (e.Key == Key.F12 && Keyboard.Modifiers == ModifierKeys.None)
            {
                GoToDefinition(_editor.TextArea.Caret.Offset);
                e.Handled = true;
            }
        }

        private void OnMouseDown(MouseButtonEventArgs e)
        {
            Close();
            if (Keyboard.Modifiers != ModifierKeys.Control) return;

            var offset = OffsetAt(e);
            if (offset < 0) return;

            _editor.TextArea.Caret.Offset = offset;
            GoToDefinition(offset);
            e.Handled = true;
        }

        private void GoToDefinition(int offset)
        {
            Lookup(offset, info =>
            {
                if (info == null) return;

                if (info.HasDefinition)
                {
                    try
                    {
                        var start = _editor.Document.GetOffset(info.DefinitionLine, info.DefinitionColumn + 1);
                        _editor.Select(start, info.DefinitionLength);
                        _editor.TextArea.Caret.Offset = start + info.DefinitionLength;
                        _editor.ScrollToLine(info.DefinitionLine);
                        _editor.TextArea.Focus();
                    }
                    catch (ArgumentOutOfRangeException) { } // the text changed meanwhile
                    return;
                }

                // From an assembly: nothing to open, so its description at the caret, as Peek Definition would show it.
                Show(new List<(bool, string)>(), info, string.Format(ScriptEditorStrings.NoSourceDefinition, NameOf(info)), atCaret: true);
            });
        }

        // The quick info of the name at an offset, off the UI thread; back on it for the answer. A newer request cancels it.
        private void Lookup(int offset, Action<SymbolInfoText> done)
        {
            _pending?.Cancel();
            var pending = _pending = new CancellationTokenSource();

            var document = _editor.Document;
            var location = document.GetLocation(offset);
            var code = document.Text;

            Task.Run(() => ScriptNavigation.Get(code, location.Line, location.Column - 1, pending.Token), pending.Token)
                .ContinueWith(task =>
                {
                    if (pending.IsCancellationRequested || task.IsCanceled) return;
                    if (task.IsFaulted)
                    {
                        ConsoleOutput.Debug(string.Format(ScriptEditorStrings.QuickInfoFailed, task.Exception?.GetBaseException().Message));
                        return;
                    }
                    EditorGuard.Run(() => done(task.Result));
                }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        private string NameOf(SymbolInfoText info)
        {
            try
            {
                var start = _editor.Document.GetOffset(info.Line, info.StartColumn + 1);
                return _editor.Document.GetText(start, info.EndColumn - info.StartColumn);
            }
            catch (ArgumentOutOfRangeException) { return string.Empty; }
        }

        private int OffsetAt(MouseEventArgs e)
        {
            var view = _editor.TextArea.TextView;
            var position = view.GetPosition(e.GetPosition(view) + view.ScrollOffset);
            return position == null ? -1 : _editor.Document.GetOffset(position.Value.Location);
        }

        private void Show(IList<(bool IsError, string Text)> errors, SymbolInfoText info, string note, bool atCaret = false)
        {
            var panel = new StackPanel { MaxWidth = 640 };

            // The message in the tooltip's own colour, readable on light and dark; a red or green mark says which it is,
            // as the line under the code does.
            foreach (var (isError, message) in errors)
            {
                var mark = new MaterialDesignThemes.Wpf.PackIcon
                {
                    Kind = isError ? MaterialDesignThemes.Wpf.PackIconKind.CloseCircle : MaterialDesignThemes.Wpf.PackIconKind.Alert,
                    Foreground = isError ? ErrorBrush : WarningBrush,
                    Width = 14,
                    Height = 14,
                    Margin = new Thickness(0, 1, 6, 0),
                    VerticalAlignment = VerticalAlignment.Top
                };
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
                DockPanel.SetDock(mark, Dock.Left);
                row.Children.Add(mark);
                row.Children.Add(Text(message));
                panel.Children.Add(row);
            }

            if (info != null)
            {
                if (errors.Count > 0) panel.Children.Add(new Separator { Margin = new Thickness(0, 4, 0, 4), Opacity = 0.4 });

                var signature = Text(info.Signature);
                signature.FontFamily = new FontFamily("Consolas");
                panel.Children.Add(signature);
                if (!string.IsNullOrEmpty(info.Documentation))
                    panel.Children.Add(Text(info.Documentation, margin: 4));
                if (!string.IsNullOrEmpty(info.Returns))
                    panel.Children.Add(Text(ScriptEditorStrings.QuickInfoReturns + info.Returns, margin: 2));
            }

            if (note != null)
            {
                var hint = Text(note, margin: 6);
                hint.FontStyle = FontStyles.Italic;
                hint.Opacity = 0.75;
                panel.Children.Add(hint);
            }

            Close();
            var view = _editor.TextArea.TextView;
            _toolTip = new ToolTip { Content = panel, PlacementTarget = view };
            if (atCaret)
            {
                var caret = _editor.TextArea.Caret.CalculateCaretRectangle();
                _toolTip.Placement = PlacementMode.Relative;
                _toolTip.HorizontalOffset = caret.Left - view.ScrollOffset.X;
                _toolTip.VerticalOffset = caret.Bottom - view.ScrollOffset.Y + 2;
            }
            else
            {
                _toolTip.Placement = PlacementMode.Mouse;
            }
            _toolTip.IsOpen = true;
        }

        private static TextBlock Text(string text, Brush foreground = null, double margin = 0)
        {
            var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, margin, 0, 0) };
            if (foreground != null) block.Foreground = foreground;
            return block;
        }

        private void Close()
        {
            if (_toolTip == null) return;
            _toolTip.IsOpen = false;
            _toolTip = null;
        }

        private static Brush Frozen(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
    }
}
