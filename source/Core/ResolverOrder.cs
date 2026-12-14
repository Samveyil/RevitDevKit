using RevitDevKit.Core.Output;
using System;
using System.Linq;
using System.Reflection;

namespace RevitDevKit.Core
{
    // DevKit's AssemblyResolve handlers ahead of those of add-ins loaded before it.
    //
    // The first handler that returns an assembly wins. Some add-ins answer any request for a name they carry with their
    // own copy, whatever version was asked for: in Revit 2019 one handed Roslyn its System.Runtime.CompilerServices.Unsafe
    // 4.0.4.1 for 5.0.0.0, and formatting failed with MissingMethodException on Unsafe.AsRef. DevKit's handlers answer
    // only DevKit's own assemblies (App.ResolveFromPluginFolder), so going first changes nothing for anybody else.
    internal static class ResolverOrder
    {
        private static readonly FieldInfo Handlers =
            typeof(AppDomain).GetField("_AssemblyResolve", BindingFlags.Instance | BindingFlags.NonPublic);

        // Cheap: a look at the list, rewritten only when a foreign handler stands ahead. Called at startup and again
        // before Roslyn work, as an add-in may subscribe later.
        public static void PutDevKitFirst()
        {
            try
            {
                if (Handlers == null) return;

                var domain = AppDomain.CurrentDomain;
                var list = (Handlers.GetValue(domain) as ResolveEventHandler)?.GetInvocationList();
                if (list == null || list.Length < 2) return;

                var ours = list.Where(IsDevKit).ToArray();
                if (ours.Length == 0 || list.Take(ours.Length).All(IsDevKit)) return;

                Handlers.SetValue(domain, (ResolveEventHandler)Delegate.Combine(ours.Concat(list.Where(d => !IsDevKit(d))).ToArray()));
            }
            catch (Exception ex)
            {
                ConsoleOutput.Debug("AssemblyResolve order: " + ex.Message);
            }
        }

        private static bool IsDevKit(Delegate handler) =>
            handler.Method.DeclaringType?.Assembly == typeof(ResolverOrder).Assembly;
    }
}
