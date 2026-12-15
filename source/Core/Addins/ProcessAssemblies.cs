using BIMPlugins.ExtStorage.Extensions;
using RevitDevKit.Core.Compiler;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using RevitDevKit.Localization;

namespace RevitDevKit.Core.Addins
{
    public enum AssemblySource
    {
        AddIn,
        // Our copies: DLL commands and fresh ribbon builds.
        DevKit,
        Other,
        Revit,
        Gac,
        Framework,
        // Dynamic or loaded from bytes by someone else.
        Memory
    }

    public sealed class ProcessAssembly
    {
        // Roughly the load order, kept when filtering.
        public int Number { get; set; }
        public string Name { get; set; }
        public Version Version { get; set; }
        public string FullName { get; set; }

        public string Location { get; set; }

        // Empty for a compiled script.
        public string Origin { get; set; }
        public bool IsScript { get; set; }

        public string FileVersion { get; set; }
        public string Owner { get; set; }
        public AssemblySource Source { get; set; }

        public int SameName { get; set; }

        public bool IsDuplicate => SameName > 1;
        public bool IsSystem => Source == AssemblySource.Revit || Source == AssemblySource.Gac
                                || Source == AssemblySource.Framework || Source == AssemblySource.Memory;

        public string FilePath => Location ?? (Origin.IsNullOrEmpty() ? null : Origin);
    }

    public static class ProcessAssemblies
    {
        // dotnet\shared, or Windows\Microsoft.NET on .NET Framework
        private static readonly string RuntimesFolder =
            Path.GetFullPath(Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location), "..", ".."));

        public static List<ProcessAssembly> Collect() =>
            Collect(AppDomain.CurrentDomain.GetAssemblies(), AddinManifests.Scan(), AddinDependencies.RevitFolderPath);

        public static List<ProcessAssembly> Collect(IList<Assembly> assemblies, IEnumerable<AddinManifest> manifests, string revitFolder)
        {
            var owners = Owners(manifests);
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var devKitTemp = Path.Combine(Path.GetTempPath(), "RevitDevKit");
            var list = new List<ProcessAssembly>();

            for (var i = 0; i < assemblies.Count; i++)
            {
                var assembly = assemblies[i];
                var item = new ProcessAssembly { Number = i + 1 };
                try
                {
                    var name = assembly.GetName();
                    item.Name = name.Name;
                    item.Version = name.Version;
                    item.FullName = assembly.FullName;
                }
                catch
                {
                    item.Name = assembly.ToString();
                }

                item.Location = LocationOf(assembly);
                if (item.Location != null)
                {
                    item.FileVersion = AddinDependencies.FileVersionOf(item.Location);
                    Classify(item, item.Location, owners, revitFolder, windows, devKitTemp);
                }
                else if (ScriptAssemblyLoader.TryGetOrigin(assembly, out var origin))
                {
                    item.Origin = origin;
                    item.IsScript = origin.Length == 0;
                    item.Source = AssemblySource.DevKit;
                    item.Owner = "RevitDevKit";
                }
                else
                {
                    item.Source = AssemblySource.Memory;
                }

                list.Add(item);
            }

            foreach (var sameName in list.GroupBy(a => a.Name, StringComparer.OrdinalIgnoreCase))
            {
                var count = sameName.Count();
                foreach (var item in sameName) item.SameName = count;
            }

            return list;
        }

        private static string LocationOf(Assembly assembly)
        {
            try
            {
                if (assembly.IsDynamic) return null;
                var location = assembly.Location;
                return location.IsNullOrEmpty() ? null : location;
            }
            catch
            {
                return null;
            }
        }

        // Deepest first so a nested add-in wins. In a shared Addins\<year> only main assemblies count.
        private static List<Tuple<string, string, bool>> Owners(IEnumerable<AddinManifest> manifests)
        {
            var enabled = manifests.Where(m => m.IsEnabled && m.Error == null).ToList();
            var shared = new HashSet<string>(enabled.Select(m => Path.GetDirectoryName(m.FilePath)).Where(f => f != null), StringComparer.OrdinalIgnoreCase);
            var result = new List<Tuple<string, string, bool>>();
            foreach (var manifest in enabled)
            foreach (var main in manifest.Assemblies)
            {
                string full;
                try { full = Path.GetFullPath(main); }
                catch { continue; }

                var folder = Path.GetDirectoryName(full);
                result.Add(Tuple.Create(full, manifest.Name, true));
                if (folder != null && !shared.Contains(folder) && Path.GetPathRoot(folder) != folder)
                    result.Add(Tuple.Create(folder, manifest.Name, false));
            }

            return result.OrderByDescending(o => o.Item1.Length).ToList();
        }

        private static void Classify(ProcessAssembly item, string path, List<Tuple<string, string, bool>> owners, string revitFolder,
            string windows, string devKitTemp)
        {
            var owner = owners.FirstOrDefault(o => o.Item3
                ? string.Equals(o.Item1, path, StringComparison.OrdinalIgnoreCase)
                : AddinDependencies.IsUnder(path, o.Item1));
            if (owner != null)
            {
                item.Source = AssemblySource.AddIn;
                item.Owner = owner.Item2;
            }
            else if (!revitFolder.IsNullOrEmpty() && AddinDependencies.IsUnder(path, revitFolder))
            {
                item.Source = AssemblySource.Revit;
                item.Owner = "Revit";
            }
            else if (AddinDependencies.IsUnder(path, RuntimesFolder))
            {
                item.Source = AssemblySource.Framework;
                item.Owner = ".NET";
            }
            else if (AddinDependencies.IsUnder(path, Path.Combine(windows, "assembly")))
            {
                item.Source = AssemblySource.Gac;
                item.Owner = "GAC";
            }
            else if (AddinDependencies.IsUnder(path, devKitTemp))
            {
                item.Source = AssemblySource.DevKit;
                item.Owner = "RevitDevKit";
            }
            else
            {
                item.Source = AssemblySource.Other;
            }
        }

        public static string Where(ProcessAssembly item) =>
            item.Location ?? (item.IsScript ? ExplorerStrings.InMemoryScript
                : item.Origin != null ? string.Format(ExplorerStrings.InMemoryCopy, item.Origin)
                : ExplorerStrings.InMemory);

        public static string ToMarkdown(IEnumerable<ProcessAssembly> items, int total)
        {
            var rows = items.ToList();
            var text = new StringBuilder();
            text.AppendLine("### Revit " + (AddinManifests.RevitVersion ?? "") + ": " + ExplorerStrings.ReportAssemblies + " (" + DateTime.Now.ToString("yyyy-MM-dd HH:mm")
                            + ", " + string.Format(ExplorerStrings.ReportShown, rows.Count, total) + ")");
            text.AppendLine();
            AddinDependencies.Table(text, new[] { "№", ExplorerStrings.ColumnAssembly, ExplorerStrings.ColumnVersion, ExplorerStrings.ColumnFileVersion, ExplorerStrings.ColumnOwner, ExplorerStrings.ColumnPath },
                rows.Select(a => new[] { a.Number.ToString(), Cell(a.Name) + (a.IsDuplicate ? " (x" + a.SameName + ")" : ""), Cell(a.Version?.ToString()),
                    Cell(a.FileVersion), Cell(a.Owner), Cell(Where(a)) }), 0);
            return text.ToString();
        }

        private static string Cell(string value) => value.IsNullOrEmpty() ? "-" : value.Replace("|", "\\|");
    }
}
