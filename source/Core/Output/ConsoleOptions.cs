using System;

namespace RevitDevKit.Core.Output
{
    // When an Add-in Explorer run opens the console pane (a failed run always does). Names are stored in settings.json.
    public enum ConsolePaneOpening
    {
        OnProblems,

        OnOutput,

        Always,

        Never
    }

    // Shared by all consoles: Script Editor's and the dockable pane show the same output the same way.
    public static class ConsoleOptions
    {
        private static bool _clearOnRun = true;
        private static bool _clearShownOnRun = true;
        private static bool _hideWarnings;
        private static bool _autoScroll = true;
        private static bool _timestamps;
        private static bool _showDebug = true;
        private static ConsolePaneOpening _openPane = ConsolePaneOpening.OnProblems;

        public static event Action<string> Changed;

        public static bool ClearOnRun { get => _clearOnRun; set => Set(ref _clearOnRun, value, nameof(ClearOnRun)); }

        // Off: keep it to compare with the next run, which uses the next palette colours.
        public static bool ClearShownOnRun { get => _clearShownOnRun; set => Set(ref _clearShownOnRun, value, nameof(ClearShownOnRun)); }

        // No Revit warning dialogs during a run.
        public static bool HideWarnings { get => _hideWarnings; set => Set(ref _hideWarnings, value, nameof(HideWarnings)); }

        public static bool AutoScroll { get => _autoScroll; set => Set(ref _autoScroll, value, nameof(AutoScroll)); }

        public static bool Timestamps { get => _timestamps; set => Set(ref _timestamps, value, nameof(Timestamps)); }

        public static bool ShowDebug { get => _showDebug; set => Set(ref _showDebug, value, nameof(ShowDebug)); }

        public static ConsolePaneOpening OpenPane
        {
            get => _openPane;
            set
            {
                if (_openPane == value) return;
                _openPane = value;
                Changed?.Invoke(nameof(OpenPane));
            }
        }

        // A failed run always opens it, otherwise the command would seem to do nothing.
        public static bool ShouldOpenPane(bool failed, bool hasProblems, bool hasOutput)
        {
            if (failed) return true;

            switch (_openPane)
            {
                case ConsolePaneOpening.Always: return true;
                case ConsolePaneOpening.Never: return false;
                case ConsolePaneOpening.OnOutput: return hasProblems || hasOutput;
                default: return hasProblems;
            }
        }

        private static void Set(ref bool field, bool value, string name)
        {
            if (field == value) return;
            field = value;
            Changed?.Invoke(name);
        }
    }
}
