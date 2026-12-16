using BIMPlugins.ExtStorage;
using BIMPlugins.ExtStorage.Extensions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ICSharpCode.AvalonEdit.Document;
using RevitDevKit.Core;
using RevitDevKit.Core.Ai;
using RevitDevKit.Core.Compiler;
using RevitDevKit.Core.Output;
using RevitDevKit.Core.Running;
using RevitDevKit.ScriptApi;
using RevitDevKit.UI.Console;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using RevitDevKit.Localization;

namespace RevitDevKit.UI.ScriptEditor
{
    public partial class ScriptEditorVM : ObservableObject
    {
        private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;

        [ObservableProperty] private bool _isAutoTransaction = DevKitSettings.AutoTransaction;

        partial void OnIsAutoTransactionChanged(bool value) => DevKitSettings.AutoTransaction = value;

        // The tab's own undo history, so the buttons and the keys undo the same steps.
        private bool CanUndo() => SelectedTab?.Document.UndoStack.CanUndo == true;
        private bool CanRedo() => SelectedTab?.Document.UndoStack.CanRedo == true;

        [RelayCommand(CanExecute = nameof(CanUndo))]
        private void Undo() => SelectedTab.Document.UndoStack.Undo();

        [RelayCommand(CanExecute = nameof(CanRedo))]
        private void Redo() => SelectedTab.Document.UndoStack.Redo();

        // Same as Ctrl+K, Ctrl+D: whole document, one undo step.
        [RelayCommand]
        private void Format()
        {
            if (SelectedTab == null) return;
            TxtStatus = CodeFormatting.Apply(SelectedTab.Document) ? ScriptEditorStrings.Formatted : ScriptEditorStrings.FormattedNothing;
        }

        partial void OnSelectedTabChanged(ScriptTabVM oldValue, ScriptTabVM newValue)
        {
            if (oldValue != null) oldValue.Document.UndoStack.PropertyChanged -= OnUndoStackChanged;
            if (newValue != null) newValue.Document.UndoStack.PropertyChanged += OnUndoStackChanged;
            OnUndoStackChanged(null, null);
        }

        private void OnUndoStackChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            UndoCommand.NotifyCanExecuteChanged();
            RedoCommand.NotifyCanExecuteChanged();
        }

        [ObservableProperty] private ScriptTabVM _selectedTab;

        [ObservableProperty] private string _txtStatus = ScriptEditorStrings.Ready;
        // Kept raw and formatted on display, so a window reopened in another language doesn't have to ask Revit.
        private string _contextDocument;
        private bool _contextUnavailable;

        public string ContextText => _contextUnavailable ? ScriptEditorStrings.ContextUnavailable
            : _contextDocument == null ? ScriptEditorStrings.NoDocument
            : string.Format(ScriptEditorStrings.DocumentContext, _contextDocument);

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(RunCommand))]
        [NotifyCanExecuteChangedFor(nameof(RunWithDebuggerCommand))]
        private bool _isRunning;

        // While a script from here runs live: editor locked, progress and Cancel in the status bar.
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsEditable))]
        private bool _isLive;

        public bool IsEditable => !IsLive;

        [ObservableProperty] private bool _hasProgress;
        [ObservableProperty] private string _progressText;
        [ObservableProperty] private double _progressRatio;
        [ObservableProperty] private bool _isProgressIndeterminate;
        [ObservableProperty] private string _progressCount;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(CancelRunCommand))]
        private bool _isCancelling;

        private bool CanCancelRun() => IsLive && !IsCancelling;

        [RelayCommand(CanExecute = nameof(CanCancelRun))]
        private void CancelRun()
        {
            ScriptProgress.Cancel();
            IsCancelling = true;
            TxtStatus = ScriptEditorStrings.Cancelling;
        }

        partial void OnIsLiveChanged(bool value) => CancelRunCommand.NotifyCanExecuteChanged();

        public void OnProgressChanged()
        {
            IsLive = ScriptProgress.IsLive;
            if (!IsLive) IsCancelling = false;
            else if (ScriptProgress.IsCancelRequested && !IsCancelling)
            {
                // Esc pressed in Revit's window.
                IsCancelling = true;
                TxtStatus = ScriptEditorStrings.Cancelling;
            }

            var progress = IsLive ? ScriptProgress.Current : null;
            HasProgress = progress != null;
            if (progress == null) return;

            // No count: full pale bar. An animated one would freeze, the script holds the thread.
            ProgressText = progress.Text;
            IsProgressIndeterminate = progress.IsIndeterminate;
            ProgressRatio = progress.IsIndeterminate ? 1 : Math.Max(0, Math.Min(1, progress.Value / progress.Maximum));

            var count = progress.IsIndeterminate
                ? (progress.Value > 0 ? progress.Value.ToString("N0") : null)
                : progress.Value.ToString("N0") + " / " + progress.Maximum.ToString("N0");
            var time = Time(progress.Elapsed);
            ProgressCount = count == null ? time : count + " \u00B7 " + time;
        }

        private static string Time(TimeSpan time) =>
            time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");

        private int _untitledCounter;

        public ObservableCollection<ScriptTabVM> Tabs { get; } = [];

        // Recomputed so a reopened window gets titles in the new language.
        public List<string> CodeSamples => Samples.All.Select(s => s.Title).ToList();

        public ConsoleVM Output { get; } = new ConsoleVM();

        public ScriptEditorVM()
        {
            Output.StatusReported += text => TxtStatus = text;
            NewTab(Samples.Starter, ScriptEditorStrings.NewScript);
        }

        public void RefreshContext()
        {
            try
            {
                _contextDocument = RevitAPI.Document?.Title;
                _contextUnavailable = false;
            }
            catch (Exception ex)
            {
                _contextUnavailable = true;
                ConsoleOutput.Debug(string.Format(ScriptEditorStrings.ContextReadFailed, ex.Message));
            }

            OnPropertyChanged(nameof(ContextText));
        }

        [RelayCommand]
        private void NewTab() => NewTab(Samples.Starter, string.Format(ScriptEditorStrings.ScriptNumber, _untitledCounter + 1));

        [RelayCommand]
        private void OpenFile()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = ScriptEditorStrings.OpenFilter,
                InitialDirectory = DevKitSettings.ScriptFolderOr(ScriptsFolder())
            };

            if (dialog.ShowDialog() != true)
                return;

            try
            {
                var text = File.ReadAllText(dialog.FileName);
                NewTab(text, Path.GetFileName(dialog.FileName), dialog.FileName);

                TxtStatus = string.Format(ScriptEditorStrings.Opened, dialog.FileName);
            }
            catch (Exception ex)
            {
                ConsoleOutput.Exception(ex, ScriptEditorStrings.OpenFailed);
            }
        }

        [RelayCommand]
        private void SaveFile()
        {
            if (SelectedTab != null)
                Save(SelectedTab);
        }

        private bool Save(ScriptTabVM tab)
        {
            var path = tab.FilePath.IsNullOrEmpty() ? AskPath(tab) : tab.FilePath;
            return path != null && Save(tab, path);
        }

        // Always asks, starting from the tab's file. The tab follows the copy.
        [RelayCommand]
        private void SaveFileAs(ScriptTabVM tab)
        {
            tab ??= SelectedTab;
            if (tab == null)
                return;

            var path = AskPath(tab);
            if (path != null)
                Save(tab, path);
        }

        // Tests answer the dialog themselves.
        internal Func<ScriptTabVM, string> AskPath { get; set; } = AskPathInDialog;

        private static string AskPathInDialog(ScriptTabVM tab)
        {
            var hasFile = !tab.FilePath.IsNullOrEmpty();
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Filter = ScriptEditorStrings.SaveFilter,
                InitialDirectory = hasFile ? Path.GetDirectoryName(tab.FilePath) : DevKitSettings.ScriptFolderOr(ScriptsFolder()),
                FileName = hasFile ? Path.GetFileName(tab.FilePath) : tab.Title + ".cs"
            };

            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        private bool Save(ScriptTabVM tab, string path)
        {
            try
            {
                File.WriteAllText(path, tab.Document.Text);
                DevKitSettings.RememberScriptSaved(path);
                tab.FilePath = path;
                tab.Title = Path.GetFileName(path);
                tab.Document.UndoStack.MarkAsOriginalFile();
                tab.IsDirty = false;

                TxtStatus = string.Format(ScriptEditorStrings.Saved, path);
                return true;
            }
            catch (Exception ex)
            {
                ConsoleOutput.Exception(ex, ScriptEditorStrings.SaveFailed);
                return false;
            }
        }

        [RelayCommand]
        private void SampleSelected(string value)
        {
            var sample = Samples.All.FirstOrDefault(s => s.Title == value);
            if (sample == null)
                return;

            var tab = Tabs.FirstOrDefault(t => t.FilePath == null && t.Title == value);
            if (tab == null)
                NewTab(sample.Code, value);
            else
                SelectedTab = tab;
        }

        [RelayCommand]
        private void CloseTab(ScriptTabVM tab)
        {
            tab ??= SelectedTab;
            if (tab == null) return;

            if (!OfferToSave(new[] { tab })) return;

            var index = Tabs.IndexOf(tab);
            Tabs.Remove(tab);

            if (Tabs.Count == 0)
                NewTab(Samples.Starter, ScriptEditorStrings.NewScript);
            else if (SelectedTab == null || SelectedTab == tab)
                SelectedTab = Tabs[Math.Min(index, Tabs.Count - 1)];
        }

        public bool OfferToSave() => OfferToSave(Tabs);

        // False: stay open
        private bool OfferToSave(IEnumerable<ScriptTabVM> tabs)
        {
            var unsaved = tabs.Where(t => t.IsDirty).ToList();
            if (unsaved.Count == 0) return true;

            var text = unsaved.Count == 1
                ? string.Format(ScriptEditorStrings.UnsavedTab, unsaved[0].Title)
                : string.Format(ScriptEditorStrings.UnsavedTabs, string.Join("\n", unsaved.Select(t => "    " + t.Title)));
            var answer = MessageBox.Show(text, "Script Editor", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return answer == MessageBoxResult.No;

            foreach (var tab in unsaved)
            {
                if (!tab.HasFile) SelectedTab = tab;
                if (!Save(tab)) return false;
            }

            return true;
        }

        [RelayCommand]
        private void RevealInExplorer(ScriptTabVM tab)
        {
            tab ??= SelectedTab;
            if (tab == null || tab.FilePath.IsNullOrEmpty() || !File.Exists(tab.FilePath)) return;
            Process.Start("explorer.exe", "/select,\"" + tab.FilePath + "\"");
        }

        private ScriptTabVM NewTab(string code, string title, string filePath = null)
        {
            _untitledCounter++;

            var tab = new ScriptTabVM(code, title, filePath);
            Tabs.Add(tab);
            SelectedTab = tab;

            return tab;
        }

        private static string ScriptsFolder()
        {
            var dir = DevKitSettings.DefaultScriptFolder;
            Directory.CreateDirectory(dir);
            return dir;
        }

        private bool CanRun() => !IsRunning;

        [RelayCommand(CanExecute = nameof(CanRun))]
        private Task RunAsync() => RunCoreAsync(debug: false);

        [RelayCommand(CanExecute = nameof(CanRun))]
        private Task RunWithDebuggerAsync() => RunCoreAsync(debug: true);

        // The tab's file if saved as is, otherwise a snapshot.
        private static string DebugFile(ScriptTabVM tab, string code)
        {
            if (tab.HasFile && !tab.IsDirty && File.Exists(tab.FilePath))
                return tab.FilePath;

            var dir = Path.Combine(Path.GetTempPath(), "RevitDevKit", "Debug");
            Directory.CreateDirectory(dir);
            var name = string.Concat((tab.Title ?? ScriptEditorStrings.DefaultScriptName).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            if (!name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) name += ".cs";

            var path = Path.Combine(dir, name);
            File.WriteAllText(path, code, System.Text.Encoding.UTF8);
            return path;
        }

        private async Task RunCoreAsync(bool debug)
        {
            var tab = SelectedTab;
            if (tab == null) return;

            var code = tab.Document.Text;
            if (code.IsNullOrWhiteSpace())
            {
                TxtStatus = ScriptEditorStrings.EmptyScript;
                return;
            }

            if (ConsoleOptions.ClearOnRun) ConsoleOutput.Clear();

            // No debugger, no run: the user was told to open Visual Studio.
            string debugFile = null;
            if (debug)
            {
                if (!DebugLaunch.TryAttach(tab.FilePath))
                {
                    TxtStatus = ScriptEditorStrings.DebuggerNotAttached;
                    return;
                }

                debugFile = DebugFile(tab, code);
                ConsoleOutput.Info(string.Format(ScriptEditorStrings.DebugStop, debugFile));
            }

            IsRunning = true;
            TxtStatus = ScriptEditorStrings.Compiling;

            var title = tab.Title;
            var autoTransaction = IsAutoTransaction;

            // An exception from an async command would reach Revit's dispatcher.
            CompileResult result;
            try
            {
                result = await Task.Run(() => ScriptCompiler.Compile(code, debugFile));
            }
            catch (Exception ex)
            {
                ConsoleOutput.Exception(ex, ScriptEditorStrings.CompilerCrashed);
                Finish(ScriptEditorStrings.CompileError);
                return;
            }

            // Kept for the AI instructions with the script.
            tab.LastProblems.Clear();
            foreach (var message in result.Messages)
            {
                var level = message.IsError ? LogLevel.Error : LogLevel.Warning;
                ConsoleOutput.WriteLine(message.ToString(), level);
                tab.LastProblems.Add(message.ToString());
            }

            if (!result.Success)
            {
                var count = result.Errors.Count();
                ConsoleOutput.Error(string.Format(ScriptEditorStrings.CompileFailed, Language.Count(count, ScriptEditorStrings.ErrorsOne, ScriptEditorStrings.ErrorsFew, ScriptEditorStrings.ErrorsMany)));
                Finish(ScriptEditorStrings.CompileError);

                var first = result.Errors.FirstOrDefault(m => m.Line > 0);
                if (first != null) tab.NavigateTo(first.Line, first.Column);
                return;
            }

            var target = EntryPointResolver.ResolveScriptEntry(result.Assembly);
            if (target == null)
            {
                ConsoleOutput.Error(ScriptEditorStrings.NoEntryPoint);
                tab.LastProblems.Add(ScriptEditorStrings.NoEntryPointProblem);
                Finish(ScriptEditorStrings.NoEntryPointStatus);
                return;
            }

            ConsoleOutput.Debug(string.Format(ScriptEditorStrings.Compiled, result.ElapsedMs, target.Details));
            TxtStatus = ScriptEditorStrings.Running;

            RunRequest request = null;
            request = new RunRequest
            {
                Title = title,
                AutoTransaction = autoTransaction,
                HideWarnings = ConsoleOptions.HideWarnings,
                Live = true,
                TransactionName = "DevKit: " + title,
                Body = () => target.Invoke(),
                Completed = error => _dispatcher.Invoke(() =>
                {
                    if (error != null) tab.LastProblems.Add(DescribeFailure(error));
                    Finish(error != null ? ScriptEditorStrings.FinishedWithError
                        : request.Cancelled ? ScriptEditorStrings.Cancelled
                        : ScriptEditorStrings.Done);
                    RefreshContext();
                })
            };

            try
            {
                RevitTaskRunner.Run(request, target.Kind == RunTargetKind.ExternalCommand);
            }
            catch (Exception ex)
            {
                ConsoleOutput.Exception(ex, ScriptEditorStrings.HandOverFailed);
                Finish(ScriptEditorStrings.RunError);
            }
        }

        private void Finish(string status)
        {
            IsRunning = false;
            TxtStatus = status;
        }

        // The script's own exception, not its wrappers.
        private static string DescribeFailure(Exception error)
        {
            while ((error is System.Reflection.TargetInvocationException || error is AggregateException) && error.InnerException != null)
                error = error.InnerException;

            var inScript = (error.StackTrace ?? string.Empty)
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(l => l.Contains("RevitDevKit.UserScripts"))
                .Select(l => l.Trim())
                .Take(3)
                .ToList();

            return string.Format(ScriptEditorStrings.RunException, error.GetType().Name, error.Message)
                   + (inScript.Count == 0 ? string.Empty : " (" + string.Join("; ", inScript) + ")");
        }

        // The AI button repeats the last choice from its menu.
        private static bool _lastAiWithScript;

        public bool IsLastAiWithScript
        {
            get => _lastAiWithScript;
            private set
            {
                if (_lastAiWithScript == value) return;
                _lastAiWithScript = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(AiButtonIcon));
                OnPropertyChanged(nameof(AiButtonToolTip));
            }
        }

        // All of ExtStorage with signatures, about 3x the tokens.
        public bool IsAiDetailed
        {
            get => DevKitSettings.AiDetailed;
            set
            {
                if (DevKitSettings.AiDetailed == value) return;
                DevKitSettings.AiDetailed = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(AiButtonToolTip));
            }
        }

        public MaterialDesignThemes.Wpf.PackIconKind AiButtonIcon =>
            IsLastAiWithScript ? MaterialDesignThemes.Wpf.PackIconKind.AutoFix : MaterialDesignThemes.Wpf.PackIconKind.CreationOutline;

        public string AiButtonToolTip =>
            (IsLastAiWithScript ? ScriptEditorStrings.AiCopyScript : ScriptEditorStrings.AiCopy) +
            (IsAiDetailed ? ScriptEditorStrings.AiDetailedSuffix : "");

        [RelayCommand]
        private void RepeatAiCopy()
        {
            if (IsLastAiWithScript) CopyAiInstructionsWithScript();
            else CopyAiInstructions();
        }

        [RelayCommand]
        private void CopyAiInstructions()
        {
            IsLastAiWithScript = false;
            CopyToClipboard(AiInstructions.Build(IsAutoTransaction, IsAiDetailed), ScriptEditorStrings.AiCopied);
        }

        [RelayCommand]
        private void CopyAiInstructionsWithScript()
        {
            IsLastAiWithScript = true;
            var tab = SelectedTab;
            if (tab == null) return;

            CopyToClipboard(AiInstructions.BuildWithScript(IsAutoTransaction, tab.Title, tab.Document.Text, tab.LastProblems, IsAiDetailed),
                ScriptEditorStrings.AiScriptCopied);
        }

        private void CopyToClipboard(string text, string status)
        {
            try
            {
                Clipboard.SetText(text);
                TxtStatus = status;
            }
            catch (Exception ex)
            {
                ConsoleOutput.Warning(string.Format(ScriptEditorStrings.ClipboardFailed, ex.Message));
            }
        }
    }

    public partial class ScriptTabVM : ObservableObject
    {
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Header))]
        private string _title;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasFile))]
        private string _filePath;

        public bool HasFile => !FilePath.IsNullOrEmpty();

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Header))]
        private bool _isDirty;

        public TextDocument Document { get; }

        public List<string> LastProblems { get; } = new List<string>();

        public string Header { get => IsDirty ? Title + " *" : Title; }

        public event Action<int, int> NavigateRequested;

        public ScriptTabVM(string code, string title, string filePath = null)
        {
            // Via the constructor so the initial text isn't an undo step.
            Document = new TextDocument(code ?? string.Empty);
            _title = title;
            _filePath = filePath;

            // Undoing every edit takes the mark off.
            Document.UndoStack.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(UndoStack.IsOriginalFile))
                    IsDirty = !Document.UndoStack.IsOriginalFile;
            };
        }

        public void NavigateTo(int line, int column)
        {
            line = Math.Max(1, Math.Min(line, Document.LineCount));
            NavigateRequested?.Invoke(line, Math.Max(1, column));
        }
    }
}
