#if !NETFRAMEWORK
using System;
using System.Collections;
using System.Linq;
using System.Reflection;

namespace RevitDevKit.Core.Compiler
{
    // WPF remembers every assembly loaded while it reads XAML and never lets it go
    internal static class WpfAssemblyCache
    {
        private static readonly Type[] Holders = new[]
        {
            typeof(System.Windows.UIElement).Assembly.GetType("MS.Internal.PresentationCore.SafeSecurityHelper"),
            typeof(System.Windows.DependencyObject).Assembly.GetType("MS.Internal.WindowsBase.SafeSecurityHelper"),
            typeof(System.Xaml.XamlReader).Assembly.GetType("System.Xaml.SafeSecurityHelper")
        }.Where(t => t != null).ToArray();

        public static void RemoveUnloadable()
        {
            foreach (var holder in Holders)
            {
                var sync = Value(holder, "syncObject");
                if (sync == null) continue;

                lock (sync)
                {
                    if (!(Value(holder, "_assemblies") is IDictionary assemblies)) continue;
                    foreach (var assembly in assemblies.Keys.OfType<Assembly>().Where(a => a.IsCollectible).ToList())
                        assemblies.Remove(assembly);
                }
            }
        }

        private static object Value(Type type, string field) =>
            type.GetField(field, BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null);
    }
}
#endif
