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
#if NETFRAMEWORK
        private static readonly FieldInfo Handlers =
            typeof(AppDomain).GetField("_AssemblyResolve", BindingFlags.Instance | BindingFlags.NonPublic);
        private static object Owner => AppDomain.CurrentDomain;
#else
        // On .NET 8 AppDomain.AssemblyResolve is stored in a static event of AssemblyLoadContext.
        private static readonly FieldInfo Handlers =
            typeof(System.Runtime.Loader.AssemblyLoadContext).GetField("AssemblyResolve", BindingFlags.Static | BindingFlags.NonPublic);
        private static object Owner => null;
#endif

        // Called at startup and before Roslyn work, an add-in may subscribe later.
        public static void PutDevKitFirst()
        {
            try
            {
                if (Handlers == null) return;

                var list = (Handlers.GetValue(Owner) as ResolveEventHandler)?.GetInvocationList();
                if (list == null || list.Length < 2) return;

                var ours = list.Where(IsDevKit).ToArray();
                if (ours.Length == 0 || list.Take(ours.Length).All(IsDevKit)) return;

                Handlers.SetValue(Owner, (ResolveEventHandler)Delegate.Combine(ours.Concat(list.Where(d => !IsDevKit(d))).ToArray()));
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
