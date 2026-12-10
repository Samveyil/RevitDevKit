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
            ScriptProgress.Changed += _vm.OnProgressChanged;
            Closed += (s, e) =>
            {
                ScriptProgress.Changed -= _vm.OnProgressChanged;
                if (ScriptProgress.HostWindow == new WindowInteropHelper(this).Handle) ScriptProgress.HostWindow = IntPtr.Zero;
            };
            PreviewKeyDown += OnPreviewKeyDownWhileLive;
        }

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
