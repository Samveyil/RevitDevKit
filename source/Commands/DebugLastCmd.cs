using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitDevKit.Core.Output;
using RevitDevKit.Core.Running;
using RevitDevKit.Localization;

namespace RevitDevKit.Commands
{
    // DLL commands only: a script maps its lines to its file only when compiled under the debugger.
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class DebugLastCmd : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var request = ExecutePendingCmd.Last;
            if (request == null)
            {
                TaskDialog.Show("DevKit", RibbonStrings.NothingToDebug);
                return Result.Cancelled;
            }

            if (request.SourceDll == null)
            {
                TaskDialog.Show("DevKit", RibbonStrings.LastWasScript);
                return Result.Cancelled;
            }

            // No debugger, no run: the user was told to open Visual Studio.
            if (!DebugLaunch.TryAttach(request.SourceDll))
                return Result.Cancelled;

            if (ConsoleOptions.ClearOnRun) ConsoleOutput.Clear();
            RevitTaskRunner.RunOne(request, commandData);
            return Result.Succeeded;
        }
    }
}
