using RevitDevKit.Core.Output;
using System;
using RevitDevKit.Localization;

namespace RevitDevKit.UI.ScriptEditor
{
    // Handlers run on Revit's UI thread, an escaping exception would crash Revit. Log it instead.
    internal static class EditorGuard
    {
        public static void Run(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                ConsoleOutput.Warning(string.Format(ScriptEditorStrings.EditorError, ex.GetType().Name, ex.Message));
            }
        }
    }
}
