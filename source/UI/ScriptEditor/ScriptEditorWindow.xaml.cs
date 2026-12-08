using RevitDevKit.UI.Shared;
using System.Windows;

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
        }

        public static void ShowSingleton() =>
            Single.Show(() => new ScriptEditorWindow(new ScriptEditorVM()), w => w._vm.RefreshContext());

        public static void CloseIfOpen() => Single.Close();

        // The AI list stays open on a click inside it, so that its Подробная checkbox can be ticked; its items close it.
        private void AiMenuItem_Click(object sender, RoutedEventArgs e) => AiPopup.IsPopupOpen = false;
    }
}
