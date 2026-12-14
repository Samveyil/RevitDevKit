using BIMPlugins.ExtStorage.Extensions;
using RevitDevKit.Core.Output;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Threading;
using RevitDevKit.Localization;

namespace RevitDevKit.Core.Running
{
    // Attaches an open VS through DTE; with several, the one whose solution has the file.
    public static class DebugLaunch
    {
        // Tests: returns null when attached, otherwise the reason.
        public static Func<string, string> Attach { get; set; } = AttachDebugger;

        // Tests see the message instead of a dialog.
        public static Action<string> Tell { get; set; } = text =>
            System.Windows.MessageBox.Show(text, "DevKit", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);

        // false: the user has been told why.
        public static bool TryAttach(string hintPath = null)
        {
            string problem;
            try
            {
                problem = Attach(hintPath);
            }
            catch (Exception ex)
            {
                problem = string.Format(CoreStrings.AttachFailed, ex.Message);
            }

            if (problem == null) return true;

            ConsoleOutput.Warning(problem);
            Tell(problem);
            return false;
        }

        private static string AttachDebugger(string hintPath)
        {
            if (Debugger.IsAttached) return null;

            var running = VisualStudio.Running();
            if (running.Count == 0)
                return CoreStrings.OpenVisualStudio;

            var studio = VisualStudio.Choose(hintPath, running, VisualStudio.IsDebugging);
            if (studio == null)
                return CoreStrings.AllStudiosBusy;

            if (!VisualStudio.AttachTo(studio.Item1, Process.GetCurrentProcess().Id))
                return CoreStrings.AttachByHand;

            // VS attaches in its own process, the runtime notices a bit later.
            for (var i = 0; i < 100 && !Debugger.IsAttached; i++) Thread.Sleep(100);
            if (!Debugger.IsAttached)
                return CoreStrings.AttachByHand;

            ConsoleOutput.Info(studio.Item2.IsNullOrEmpty() ? CoreStrings.StudioAttached : string.Format(CoreStrings.StudioAttachedWith, Path.GetFileName(studio.Item2)));
            return null;
        }

        // Late bound, we don't reference VS assemblies.
        internal static class VisualStudio
        {
            [DllImport("ole32.dll")]
            private static extern int GetRunningObjectTable(int reserved, out IRunningObjectTable table);

            [DllImport("ole32.dll")]
            private static extern int CreateBindCtx(int reserved, out IBindCtx context);

            public static List<Tuple<object, string>> Running()
            {
                var result = new List<Tuple<object, string>>();
                if (GetRunningObjectTable(0, out var table) != 0 || table == null) return result;

                table.EnumRunning(out var monikers);
                var one = new IMoniker[1];
                while (monikers.Next(1, one, IntPtr.Zero) == 0)
                {
                    try
                    {
                        CreateBindCtx(0, out var context);
                        one[0].GetDisplayName(context, null, out var name);
                        if (name == null || !name.StartsWith("!VisualStudio.DTE.", StringComparison.OrdinalIgnoreCase)) continue;

                        table.GetObject(one[0], out var dte);
                        if (dte == null) continue;

                        string solution = null;
                        try { solution = Get(Get(dte, "Solution"), "FullName") as string; }
                        catch { }

                        result.Add(Tuple.Create(dte, solution));
                    }
                    catch
                    {
                        // Busy or closing.
                    }
                }

                return result;
            }

            // Deepest solution folder containing the path first, else the first one not debugging.
            internal static Tuple<object, string> Choose(string hintPath, IEnumerable<Tuple<object, string>> studios, Func<object, bool> isDebugging)
            {
                var running = studios.Where(s => !isDebugging(s.Item1)).ToList();
                if (running.Count == 0) return null;

                if (!hintPath.IsNullOrEmpty())
                {
                    var match = running
                        .Where(s => !s.Item2.IsNullOrEmpty())
                        .Select(s => new { Studio = s, Folder = Path.GetDirectoryName(s.Item2) })
                        .Where(s => s.Folder != null && hintPath.StartsWith(s.Folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(s => s.Folder.Length)
                        .Select(s => s.Studio)
                        .FirstOrDefault();
                    if (match != null) return match;
                }

                return running[0];
            }

            // dbgDesignMode = 1
            public static bool IsDebugging(object dte)
            {
                try { return Convert.ToInt32(Get(Get(dte, "Debugger"), "CurrentMode")) != 1; }
                catch { return true; }
            }

            public static bool AttachTo(object dte, int processId)
            {
                // VS rejects calls while busy.
                for (var attempt = 0; attempt < 5; attempt++)
                {
                    try
                    {
                        var processes = Get(Get(dte, "Debugger"), "LocalProcesses");
                        var count = Convert.ToInt32(Get(processes, "Count"));
                        for (var i = 1; i <= count; i++)
                        {
                            var process = Call(processes, "Item", i);
                            if (Convert.ToInt32(Get(process, "ProcessID")) != processId) continue;

                            // Managed engine for the runtime Revit runs on.
                            var engine = Environment.Version.Major >= 5 ? "Managed (.NET Core, .NET 5+)" : "Managed (.NET Framework 4.x)";
                            try { Call(process, "Attach2", engine); }
                            catch { Call(process, "Attach"); }
                            return true;
                        }

                        return false;
                    }
                    catch (COMException)
                    {
                        Thread.Sleep(300);
                    }
                    catch (TargetInvocationException ex) when (ex.InnerException is COMException)
                    {
                        Thread.Sleep(300);
                    }
                }

                return false;
            }

            private static object Get(object target, string name) =>
                target.GetType().InvokeMember(name, BindingFlags.GetProperty, null, target, null);

            private static object Call(object target, string name, params object[] args) =>
                target.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, target, args);
        }
    }
}
