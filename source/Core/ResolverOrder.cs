using RevitDevKit.Core.Output;
using System;
using System.Linq;
using System.Reflection;

namespace RevitDevKit.Core
{
    // Some add-ins hand out their own copy whatever version is asked (Unsafe 4.0.4.1 for 5.0 in Revit 2019).
    // Ours only answer for DevKit's assemblies, so going first affects nobody else.
    internal static class ResolverOrder
    {
        private static readonly FieldInfo Handlers =
            typeof(AppDomain).GetField("_AssemblyResolve", BindingFlags.Instance | BindingFlags.NonPublic);

        // Called at startup and before Roslyn work, an add-in may subscribe later.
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
