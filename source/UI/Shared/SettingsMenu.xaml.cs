using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RevitDevKit.Core;
using RevitDevKit.Localization;
using System;
using System.Windows.Controls;
using System.Windows.Threading;

namespace RevitDevKit.UI.Shared
{
    // The settings menu on the toolbars of Script Editor and Add-in Explorer. Its own view model, so it fits any window.
    public partial class SettingsMenu : UserControl
    {
        public SettingsMenu()
        {
            InitializeComponent();

            var vm = new SettingsMenuVM();
            Panel.DataContext = vm;

            // Two windows may show the menu: a choice in one shows in the other.
            Loaded += (s, e) => SettingsMenuVM.Changed += vm.Refresh;
            Unloaded += (s, e) => SettingsMenuVM.Changed -= vm.Refresh;
        }
    }

    internal sealed partial class SettingsMenuVM : ObservableObject
    {
        public static event Action Changed;

        public bool IsThemeAuto { get => Theme != DevKitTheme.Light && Theme != DevKitTheme.Dark; set => PickTheme(DevKitTheme.Auto, value); }
        public bool IsThemeLight { get => Theme == DevKitTheme.Light; set => PickTheme(DevKitTheme.Light, value); }
        public bool IsThemeDark { get => Theme == DevKitTheme.Dark; set => PickTheme(DevKitTheme.Dark, value); }

        public bool IsLanguageAuto { get => Lang != Language.English && Lang != Language.Russian; set => PickLanguage(Language.Auto, value); }
        public bool IsLanguageEnglish { get => Lang == Language.English; set => PickLanguage(Language.English, value); }
        public bool IsLanguageRussian { get => Lang == Language.Russian; set => PickLanguage(Language.Russian, value); }

        // Script Editor's folder for scripts: Save As and Open start there until a script is saved elsewhere.
        // Without one set, DevKit's own folder is shown: the one the dialogs open then.
        public string SaveFolder => DevKitSettings.ScriptFolder ?? DevKitSettings.DefaultScriptFolder;
        public string SaveFolderText => SaveFolder;
        public bool HasSaveFolder => DevKitSettings.ScriptFolder != null;

        [RelayCommand]
        private void PickSaveFolder()
        {
            var start = SaveFolder;
            var folder = FolderPicker.Pick(ActiveWindow(), SettingsStrings.SaveFolderPickTitle, start);
            if (folder == null) return;

            DevKitSettings.ScriptFolder = folder;
            Changed?.Invoke();
        }

        [RelayCommand(CanExecute = nameof(HasSaveFolder))]
        private void ClearSaveFolder()
        {
            DevKitSettings.ScriptFolder = null;
            Changed?.Invoke();
        }

        private static System.Windows.Window ActiveWindow()
        {
            var handle = GetActiveWindow();
            return handle == IntPtr.Zero ? null : System.Windows.Interop.HwndSource.FromHwnd(handle)?.RootVisual as System.Windows.Window;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetActiveWindow();

        private static string Theme => DevKitSettings.ThemeSetting;
        private static string Lang => DevKitSettings.LanguageSetting;

        public void Refresh()
        {
            OnPropertyChanged(string.Empty);
            ClearSaveFolderCommand.NotifyCanExecuteChanged();
        }

        private static void PickTheme(string theme, bool picked)
        {
            if (!picked) return;

            DevKitSettings.ThemeSetting = theme;
            DevKitTheme.Refresh();
            Changed?.Invoke();
        }

        // The windows open again in the new language: after the click is done with, not while the old window
        // still handles it.
        private static void PickLanguage(string language, bool picked)
        {
            if (!picked) return;

            DevKitSettings.LanguageSetting = language;
            Changed?.Invoke();
            Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => Language.Change(language)), DispatcherPriority.Background);
        }
    }
}
