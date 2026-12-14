using BIMPlugins.ExtStorage.Extensions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RevitDevKit.Core.Addins;
using RevitDevKit.Core.Output;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Data;
using RevitDevKit.Localization;

namespace RevitDevKit.UI.DllRunner
{
    public sealed partial class AddinItemVM : ObservableObject
    {
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(FilePath), nameof(IsEnabled), nameof(CanChange), nameof(IsLocked), nameof(HasProblem), nameof(Details), nameof(ToolTip))]
        private AddinManifest _manifest;

        public AddinItemVM(AddinManifest manifest) => _manifest = manifest;

        public string Name => Manifest.Name;
        public string FilePath => Manifest.FilePath;
        public AddinScope Scope => Manifest.Scope;
        public bool IsAllUsers => Scope == AddinScope.AllUsers;

        public bool IsEnabled => Manifest.IsEnabled;
        public bool CanChange => Manifest.CanChange && !Manifest.HasTwin;
        public bool IsLocked => !Manifest.CanChange;

        public bool HasProblem => Manifest.Error != null || Manifest.HasTwin || Manifest.MissingAssemblies.Count > 0;

        public string GroupTitle => StartupListVM.GroupTitle(Scope);

        // Problems first, then why it can't be changed, then contents.
        public string Details
        {
            get
            {
                var m = Manifest;
                if (m.Error != null) return string.Format(ExplorerStrings.Unreadable, m.Error);
                if (m.HasTwin) return string.Format(ExplorerStrings.Twin, m.Name + AddinManifests.Extension, m.Name + AddinManifests.DisabledExtension);
                if (m.MissingAssemblies.Count > 0) return string.Format(ExplorerStrings.DllNotFound, m.MissingAssemblies[0]);
                if (IsLocked) return ExplorerStrings.ReadOnly;
                if (!m.IsEnabled) return string.Format(ExplorerStrings.Disabled, Path.GetFileName(m.FilePath));
                return Contents(m) + (m.Assemblies.Count == 0 ? string.Empty : " · " + string.Join(", ", m.Assemblies.Select(Path.GetFileName)));
            }
        }

        public string ToolTip => FilePath;

        private static string Contents(AddinManifest m)
        {
            var parts = new List<string>();
            if (m.Applications > 0) parts.Add(Language.Count(m.Applications, ExplorerStrings.ApplicationsOne, ExplorerStrings.ApplicationsFew, ExplorerStrings.ApplicationsMany));
            if (m.Commands > 0) parts.Add(Language.Count(m.Commands, ExplorerStrings.CommandsOne, ExplorerStrings.CommandsFew, ExplorerStrings.CommandsMany));
            return parts.Count == 0 ? ExplorerStrings.Empty : string.Join(", ", parts);
        }

        // Rename failed: put the checkbox back.
        internal void Resync() => OnPropertyChanged(nameof(IsEnabled));
    }

    // .addin files of this Revit version. Unchecking renames to .addin.disable, like Addin Manager.
    public sealed partial class StartupListVM : ObservableObject
    {
        // As Revit loaded them, so the note shows only real changes.
        private Dictionary<string, bool> _atStartup;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(RevealInExplorerCommand))]
        [NotifyCanExecuteChangedFor(nameof(OpenFileCommand))]
        private AddinItemVM _selectedItem;

        [ObservableProperty] private bool _isRestartNeeded;

        public ObservableCollection<AddinItemVM> Items { get; } = [];

        public ICollectionView View { get; }

        // Tests answer it without a message box.
        public Func<bool> ConfirmDisableDevKit { get; set; } = AskDisableDevKit;

        public StartupListVM()
        {
            View = new ListCollectionView(Items);
            View.GroupDescriptions.Add(new PropertyGroupDescription(nameof(AddinItemVM.GroupTitle)));
        }

        internal static string GroupTitle(AddinScope scope) => scope == AddinScope.CurrentUser
            ? string.Format(ExplorerStrings.ForCurrentUser, Short(AddinManifests.CurrentUserFolder, Environment.SpecialFolder.ApplicationData, "%AppData%"))
            : string.Format(ExplorerStrings.ForAllUsers, Short(AddinManifests.AllUsersFolder, Environment.SpecialFolder.CommonApplicationData, "%ProgramData%"));

        // Shortened to fit the narrow window.
        private static string Short(string folder, Environment.SpecialFolder root, string variable)
        {
            if (folder.IsNullOrEmpty()) return ExplorerStrings.FolderNotFound;

            var rootPath = Environment.GetFolderPath(root).TrimEnd('\\');
            if (!folder.StartsWith(rootPath + "\\", StringComparison.OrdinalIgnoreCase)) return folder;

            var parts = folder.Substring(rootPath.Length + 1).Split('\\');
            return parts.Length <= 2 ? variable + "\\" + string.Join("\\", parts) : variable + "\\…\\" + string.Join("\\", parts.Skip(parts.Length - 2));
        }

        [RelayCommand]
        public void Refresh()
        {
            var selected = SelectedItem?.FilePath;
            List<AddinManifest> manifests;
            try
            {
                manifests = AddinManifests.Scan();
            }
            catch (Exception ex)
            {
                ConsoleOutput.Exception(ex, ExplorerStrings.AddinFoldersReadFailed);
                return;
            }

            Items.Clear();
            foreach (var manifest in manifests)
                Items.Add(new AddinItemVM(manifest));

            _atStartup ??= Items.GroupBy(Key).ToDictionary(g => g.Key, g => g.Any(i => i.IsEnabled));
            SelectedItem = Items.FirstOrDefault(i => string.Equals(i.FilePath, selected, StringComparison.OrdinalIgnoreCase));
            UpdateRestartNote();
        }

        [RelayCommand]
        private void Toggle(AddinItemVM item)
        {
            if (item == null) return;

            var enable = !item.IsEnabled;
            if (!enable && item.Manifest.IsDevKit && !ConfirmDisableDevKit())
            {
                item.Resync();
                return;
            }

            try
            {
                item.Manifest = AddinManifests.SetEnabled(item.Manifest, enable);
            }
            catch (Exception ex)
            {
                ConsoleOutput.Error(string.Format(enable ? ExplorerStrings.EnableFailed : ExplorerStrings.DisableFailed, item.Name, ex.Message));
                item.Resync();
            }

            RevealInExplorerCommand.NotifyCanExecuteChanged();
            OpenFileCommand.NotifyCanExecuteChanged();
            UpdateRestartNote();
        }

        private bool HasFile(AddinItemVM item) => (item ?? SelectedItem) != null;

        [RelayCommand(CanExecute = nameof(HasFile))]
        private void RevealInExplorer(AddinItemVM item)
        {
            item ??= SelectedItem;
            if (item == null || !File.Exists(item.FilePath)) return;
            Process.Start("explorer.exe", "/select,\"" + item.FilePath + "\"");
        }

        [RelayCommand(CanExecute = nameof(HasFile))]
        private void OpenFile(AddinItemVM item)
        {
            item ??= SelectedItem;
            if (item == null || !File.Exists(item.FilePath)) return;
            Process.Start("notepad.exe", "\"" + item.FilePath + "\"");
        }

        private void UpdateRestartNote() =>
            IsRestartNeeded = _atStartup != null && Items.GroupBy(Key)
                .Any(g => _atStartup.TryGetValue(g.Key, out var was) && was != g.Any(i => i.IsEnabled));

        private static string Key(AddinItemVM item) => item.Scope + "|" + item.Name.ToLowerInvariant();

        private static bool AskDisableDevKit() =>
            MessageBox.Show(
                ExplorerStrings.DisableDevKit,
                "DevKit", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
    }
}
