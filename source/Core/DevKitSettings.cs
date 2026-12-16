using RevitDevKit.Core.Output;
using RevitDevKit.Localization;
using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;

namespace RevitDevKit.Core
{
    // %AppData%\RevitDevKit\settings.json, read once, written on every change.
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

        // "auto", "en" or "ru". Written from the first start so it's there to edit. Only saves; Language.Change switches.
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

        // "auto" (follows Revit, dark from 2024), "light" or "dark". Only saves; DevKitTheme.Refresh applies.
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

        // Empty when not set.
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

        public static string DefaultScriptFolder => Path.Combine(App.DataDirectory, "Scripts");

        // This Revit session only, not saved.
        public static string LastScriptFolder => _lastScriptFolder;
        public static string LastCsvFolder => _lastCsvFolder;

        // Last used, then the one from settings, then the dialog's own. Missing folders are skipped.
        public static string ScriptFolderOr(string fallback) => Existing(_lastScriptFolder) ?? Existing(_scriptFolder) ?? fallback;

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
                // Leave the broken file for the user to fix.
                ConsoleOutput.Warning(string.Format(CoreStrings.SettingsReadFailed, ex.Message));
                complete = true;
            }
            finally
            {
                _loading = false;
            }

            // Old file without the language or theme: add them.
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
                for (var attempt = 1; ; attempt++)
                {
                    try
                    {
                        Write(file);
                        return;
                    }
                    // An antivirus may hold the file for a moment
                    catch (IOException) when (attempt < 5)
                    {
                        Thread.Sleep(50);
                    }
                }
            }
            catch (Exception ex)
            {
                ConsoleOutput.Debug(string.Format(CoreStrings.SettingsSaveFailed, ex.Message));
            }
        }

        private static void Write(SettingsFile file)
        {
            // Write to a temp file and move, so Revit closing mid-write doesn't leave half a file.
            var temp = FilePath + ".tmp";
            using (var stream = File.Create(temp))
            using (var writer = JsonReaderWriterFactory.CreateJsonWriter(stream, Encoding.UTF8, false, true, "  "))
                new DataContractJsonSerializer(typeof(SettingsFile)).WriteObject(writer, file);

            if (File.Exists(FilePath)) File.Replace(temp, FilePath, null);
            else File.Move(temp, FilePath);
        }

        [DataContract]
        private sealed class SettingsFile
        {
            // Members without Order come first.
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
