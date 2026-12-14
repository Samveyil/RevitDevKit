using System;

namespace RevitDevKit.Core.Running
{
    // User cancelled a Pick/Ask/Confirm/Choose: the run stops and rolls back without an error.
    public sealed class ScriptCancelledException : OperationCanceledException
    {
        public ScriptCancelledException() : base(Localization.ConsoleStrings.RunCancelledByUser) { }

        // Ours or Revit's: Esc in a script's own PickObject throws OperationCanceledException.
        internal static bool Is(Exception ex) =>
            ex is ScriptCancelledException || ex is Autodesk.Revit.Exceptions.OperationCanceledException;
    }
}
