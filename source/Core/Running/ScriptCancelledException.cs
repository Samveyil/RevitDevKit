using System;

namespace RevitDevKit.Core.Running
{
    /// <summary>
    /// Thrown when the user cancels a Pick, Ask, Confirm or Choose of a script: the run stops, its transaction rolls back,
    /// and the console says it was cancelled, without an error.
    /// </summary>
    public sealed class ScriptCancelledException : OperationCanceledException
    {
        public ScriptCancelledException() : base(Localization.ConsoleStrings.RunCancelledByUser) { }

        // A cancel by the user, ours or Revit's own: a script may call Selection.PickObject itself, and Esc there
        // throws Autodesk.Revit.Exceptions.OperationCanceledException.
        internal static bool Is(Exception ex) =>
            ex is ScriptCancelledException || ex is Autodesk.Revit.Exceptions.OperationCanceledException;
    }
}
