using RevitDevKit.Core.Output;
using RevitDevKit.Localization;
using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace RevitDevKit.Core
{
    // DevKit's settings kept between Revit sessions in %AppData%\RevitDevKit\settings.json: the language, the theme, the console's
    // options, Автотранзакция and the detailed AI instructions of Script Editor, and the folder for scripts. Read once at start-up, written on every change.
    // A setting missing from the file, or a file that cannot be read, keeps its default.
    public static class DevKitSettings
    {
        private static bool _loading;
        private static bool _autoTransaction;
        private static bool _aiDetailed;
        private static string _language = Localization.Language.Auto;
        private static string _theme = UI.Shared.DevKitTheme.Auto;
        private static string _scriptFolder;
        private static string _lastScriptFolder;
        private static string _lastCsvFolder;

        private static string FilePath => Path.Combine(App.DataDirectory, "settings.json");

        // DevKit's language: "auto" follows Revit's, "en" and "ru" set it. Written to the file from the first start,
        // so the option is there to edit; the settings menu of DevKit's windows sets it too. Setting it only saves it:
        // Language.Change switches the text.
        public static string LanguageSetting
        {
            get => _language;
            set
            {
                value = string.IsNullOrWhiteSpace(value) ? Localization.Language.Auto : value.Trim().ToLowerInvariant();
                if (_language == value) return;
                _language = value;
                Save();
            }
        }

        // DevKit's windows: "auto" follows Revit's theme (dark from Revit 2024 on), "light" and "dark" set it.
        // Setting it only saves it: DevKitTheme.Refresh applies it.
        public static string ThemeSetting
        {
            get => _theme;
            set
            {
                value = string.IsNullOrWhiteSpace(value) ? UI.Shared.DevKitTheme.Auto : value.Trim().ToLowerInvariant();
                if (_theme == value) return;
                _theme = value;
                Save();
            }
        }

        // Script Editor's Автотранзакция.
        public static bool AutoTransaction
        {
            get => _autoTransaction;
            set
            {
                if (_autoTransaction == value) return;
                _autoTransaction = value;
                Save();
            }
        }

        // The detailed AI instructions: all of BIMPlugins.ExtStorage with signatures.
        public static bool AiDetailed
        {
            get => _aiDetailed;
            set
            {
                if (_aiDetailed == value) return;
                _aiDetailed = value;
                Save();
            }
        }

        // The folder for scripts the user set in the settings menu: Save As and Open start there when nothing was saved yet.
        // Empty: none set.
        public static string ScriptFolder
        {
            get => _scriptFolder;
            set
            {
                value = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
                if (_scriptFolder == value) return;
                _scriptFolder = value;
                Save();
            }
        }

        // DevKit's own folder for scripts, %AppData%\RevitDevKit\Scripts: where scripts go while no folder is set.
        public static string DefaultScriptFolder => Path.Combine(App.DataDirectory, "Scripts");

        // The folders a script and a CSV table were last saved to, in this Revit session only: the next dialog of the
        // same kind starts there. Not written to the file.
        public static string LastScriptFolder => _lastScriptFolder;
        public static string LastCsvFolder => _lastCsvFolder;

        // Where a script dialog starts: the folder last saved to first, then the one set in the settings, then the
        // dialog's own. A folder that no longer exists is skipped.
        public static string ScriptFolderOr(string fallback) => Existing(_lastScriptFolder) ?? Existing(_scriptFolder) ?? fallback;

        // Where Save as CSV starts: the folder a table was last saved to, else the dialog's own (null).
        public static string CsvFolder => Existing(_lastCsvFolder);

        public static void RememberScriptSaved(string path)
        {
            var folder = FolderOf(path);
            if (folder != null) _lastScriptFolder = folder;
        }

        public static void RememberCsvSaved(string path)
        {
            var folder = FolderOf(path);
            if (folder != null) _lastCsvFolder = folder;
        }

        private static string Existing(string folder) => !string.IsNullOrEmpty(folder) && Directory.Exists(folder) ? folder : null;

        private static string FolderOf(string path)
        {
            try { return Path.GetDirectoryName(path); }
            catch (ArgumentException) { return null; }
        }

        public static void Load()
        {
            ConsoleOptions.Changed -= OnConsoleOptionsChanged;
            ConsoleOptions.Changed += OnConsoleOptionsChanged;

            if (!File.Exists(FilePath))
            {
                Save();
                return;
            }

            var complete = false;
            _loading = true;
            try
            {
                SettingsFile file;
                using (var stream = File.OpenRead(FilePath))
                    file = (SettingsFile)new DataContractJsonSerializer(typeof(SettingsFile)).ReadObject(stream);

                complete = !string.IsNullOrWhiteSpace(file.Language) && !string.IsNullOrWhiteSpace(file.Theme);

                if (file.ClearOnRun is bool clearOnRun) ConsoleOptions.ClearOnRun = clearOnRun;
                if (file.ClearShownOnRun is bool clearShownOnRun) ConsoleOptions.ClearShownOnRun = clearShownOnRun;
                if (file.HideWarnings is bool hideWarnings) ConsoleOptions.HideWarnings = hideWarnings;
                if (file.AutoScroll is bool autoScroll) ConsoleOptions.AutoScroll = autoScroll;
                if (file.Timestamps is bool timestamps) ConsoleOptions.Timestamps = timestamps;
                if (file.ShowDebug is bool showDebug) ConsoleOptions.ShowDebug = showDebug;
                if (Enum.TryParse(file.OpenPane, out ConsolePaneOpening openPane)) ConsoleOptions.OpenPane = openPane;
                if (file.AutoTransaction is bool autoTransaction) _autoTransaction = autoTransaction;
                if (file.AiDetailed is bool aiDetailed) _aiDetailed = aiDetailed;
                if (!string.IsNullOrWhiteSpace(file.Language)) _language = file.Language.Trim().ToLowerInvariant();
                if (!string.IsNullOrWhiteSpace(file.Theme)) _theme = file.Theme.Trim().ToLowerInvariant();
                if (!string.IsNullOrWhiteSpace(file.ScriptFolder)) _scriptFolder = file.ScriptFolder.Trim();
            }
            catch (Exception ex)
            {
                // The broken file stays as it is, for the user to fix or delete.
                ConsoleOutput.Warning(string.Format(CoreStrings.SettingsReadFailed, ex.Message));
                complete = true;
            }
            finally
            {
                _loading = false;
            }

            // A file from before the language or the theme setting gets it.
            if (!complete) Save();
        }

        private static void OnConsoleOptionsChanged(string name) => Save();

        private static void Save()
        {
            if (_loading) return;

            var file = new SettingsFile
            {
                Language = _language,
                Theme = _theme,
                ClearOnRun = ConsoleOptions.ClearOnRun,
                ClearShownOnRun = ConsoleOptions.ClearShownOnRun,
                HideWarnings = ConsoleOptions.HideWarnings,
                AutoScroll = ConsoleOptions.AutoScroll,
                Timestamps = ConsoleOptions.Timestamps,
                ShowDebug = ConsoleOptions.ShowDebug,
                OpenPane = ConsoleOptions.OpenPane.ToString(),
                AutoTransaction = _autoTransaction,
                AiDetailed = _aiDetailed,
                ScriptFolder = _scriptFolder
            };

            try
            {
                // Written next to the file and then moved over it, so Revit closing mid-write never leaves half a file.
                var temp = FilePath + ".tmp";
                using (var stream = File.Create(temp))
                using (var writer = JsonReaderWriterFactory.CreateJsonWriter(stream, Encoding.UTF8, false, true, "  "))
                    new DataContractJsonSerializer(typeof(SettingsFile)).WriteObject(writer, file);

                if (File.Exists(FilePath)) File.Replace(temp, FilePath, null);
                else File.Move(temp, FilePath);
            }
            catch (Exception ex)
            {
                ConsoleOutput.Debug(string.Format(CoreStrings.SettingsSaveFailed, ex.Message));
            }
        }

        [DataContract]
        private sealed class SettingsFile
        {
            // No Order: members without one come first.
            [DataMember(Name = "language", EmitDefaultValue = false)] public string Language { get; set; }
            [DataMember(Name = "theme", EmitDefaultValue = false)] public string Theme { get; set; }
            [DataMember(Name = "clearOnRun", Order = 0, EmitDefaultValue = false)] public bool? ClearOnRun { get; set; }
            [DataMember(Name = "clearShownOnRun", Order = 1, EmitDefaultValue = false)] public bool? ClearShownOnRun { get; set; }
            [DataMember(Name = "hideWarnings", Order = 2, EmitDefaultValue = false)] public bool? HideWarnings { get; set; }
            [DataMember(Name = "autoScroll", Order = 3, EmitDefaultValue = false)] public bool? AutoScroll { get; set; }
            [DataMember(Name = "timestamps", Order = 4, EmitDefaultValue = false)] public bool? Timestamps { get; set; }
            [DataMember(Name = "showDebug", Order = 5, EmitDefaultValue = false)] public bool? ShowDebug { get; set; }
            [DataMember(Name = "openPane", Order = 6, EmitDefaultValue = false)] public string OpenPane { get; set; }
            [DataMember(Name = "autoTransaction", Order = 7, EmitDefaultValue = false)] public bool? AutoTransaction { get; set; }
            [DataMember(Name = "aiDetailed", Order = 8, EmitDefaultValue = false)] public bool? AiDetailed { get; set; }
            [DataMember(Name = "scriptFolder", Order = 9, EmitDefaultValue = false)] public string ScriptFolder { get; set; }
        }
    }
}
