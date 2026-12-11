using RevitDevKit.Core.Running;
using RevitDevKit.UI.Shared;
using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace RevitDevKit.UI.ScriptEditor
{
    public partial class ScriptEditorWindow : Window
    {
        private static readonly SingleWindow<ScriptEditorWindow> Single = new SingleWindow<ScriptEditorWindow>();

        private readonly ScriptEditorVM _vm;
        private readonly ProgressOverlay _overlay = new ProgressOverlay();

        // A new language: the window opens again in it, with the same tabs, editors and console output. What the view
        // model puts into words (the samples, the status bar's document) is read again by the new window.
        static ScriptEditorWindow()
        {
            Localization.Language.Changed += () => Single.Reopen(old =>
            {
                var window = new ScriptEditorWindow(old._vm);
                window.OutputConsole.TakeOutputFrom(old.OutputConsole);
                return window;
            });
        }

        public ScriptEditorWindow(ScriptEditorVM vm)
        {
            InitializeComponent();
            DevKitTheme.Attach(this);

            _vm = vm;
            DataContext = vm;

            // A script run from here draws this window while it works, and only this window takes input then.
            SourceInitialized += (s, e) => ScriptProgress.HostWindow = new WindowInteropHelper(this).Handle;
            ScriptProgress.Changed += OnProgressChanged;
            Closed += (s, e) =>
            {
                ScriptProgress.Changed -= OnProgressChanged;
                _overlay.Close();
                if (ScriptProgress.HostWindow == new WindowInteropHelper(this).Handle) ScriptProgress.HostWindow = IntPtr.Zero;
            };
            PreviewKeyDown += OnPreviewKeyDownWhileLive;
        }

        // Every pump of a running script: the status bar, and the overlay that keeps it moving between pumps.
        private void OnProgressChanged()
        {
            _vm.OnProgressChanged();

            if (ScriptProgress.IsLive && ScriptProgress.Current != null) ShowOverlay();
            else _overlay.Close();
        }

        private void ShowOverlay()
        {
            if (_overlay.IsShown || !IsVisible || WindowState == WindowState.Minimized) return;

            try
            {
                // The whole status bar, the document's name with it: a long name would run into the progress.
                UpdateLayout();
                if (StatusPanel.ActualWidth < 1 || StatusPanel.ActualHeight < 1) return;

                var topLeft = StatusPanel.PointToScreen(new Point(0, 0));
                var bottomRight = StatusPanel.PointToScreen(new Point(StatusPanel.ActualWidth, StatusPanel.ActualHeight));
                var bounds = new Int32Rect((int)Math.Round(topLeft.X), (int)Math.Round(topLeft.Y),
                    (int)Math.Round(bottomRight.X - topLeft.X), (int)Math.Round(bottomRight.Y - topLeft.Y));

                _overlay.Show(new WindowInteropHelper(this).Handle, bounds, SolidColor(StatusPanel, Background), SolidColor(StatusPanel.Foreground));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("DevKit progress overlay: " + ex.Message);
            }
        }

        // The colour the status bar shows: its own background if it has one, else the window's.
        private static System.Windows.Media.Color SolidColor(System.Windows.Controls.Control control, System.Windows.Media.Brush fallback) =>
            control.Background is System.Windows.Media.SolidColorBrush own && own.Color.A == 255 ? own.Color : SolidColor(fallback);

        private static System.Windows.Media.Color SolidColor(System.Windows.Media.Brush brush) =>
            brush is System.Windows.Media.SolidColorBrush solid ? solid.Color : System.Windows.Media.Colors.Gray;

        // The script runs inside this window's messages: closing it then would pull the console from under the script.
        protected override void OnClosing(CancelEventArgs e)
        {
            if (ScriptProgress.IsLive) e.Cancel = true;
            base.OnClosing(e);
        }

        // While a script draws the window: Esc cancels it; the window's shortcuts (run, open, new tab, save) wait for it
        // to end. Copying from the console and moving in it still work.
        private void OnPreviewKeyDownWhileLive(object sender, KeyEventArgs e)
        {
            if (!ScriptProgress.IsLive) return;

            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape)
            {
                if (_vm.CancelRunCommand.CanExecute(null)) _vm.CancelRunCommand.Execute(null);
                e.Handled = true;
                return;
            }

            var control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (key >= Key.F1 && key <= Key.F24 || control && key != Key.C && key != Key.A && key != Key.Insert
                || (Keyboard.Modifiers & ModifierKeys.Alt) != 0)
                e.Handled = true;
        }

        public static void ShowSingleton() =>
            Single.Show(() => new ScriptEditorWindow(new ScriptEditorVM()), w => w._vm.RefreshContext());

        public static void CloseIfOpen() => Single.Close();

        // The AI list stays open on a click inside it, so that its Подробная checkbox can be ticked; its items close it.
        private void AiMenuItem_Click(object sender, RoutedEventArgs e) => AiPopup.IsPopupOpen = false;
    }
}
