using BIMPlugins.ExtStorage.Comparers;
using BIMPlugins.ExtStorage.Extensions;
using Microsoft.Win32.SafeHandles;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using RevitDevKit.Localization;

namespace RevitDevKit.Core.Addins
{
    public enum AddinScope
    {
        CurrentUser,
        AllUsers
    }

    public sealed class AddinManifest
    {
        public string FilePath { get; set; }

        public string Name { get; set; }

        public AddinScope Scope { get; set; }

        // Revit loads only *.addin. *.addin.disable is how Addin Manager turns one off, we do the same.
        public bool IsEnabled { get; set; }

        // Renaming needs delete rights, often denied for installers' files in ProgramData.
        public bool CanChange { get; set; }

        public int Applications { get; set; }
        public int Commands { get; set; }

        public IList<string> Assemblies { get; set; } = new List<string>();
        public IList<string> MissingAssemblies { get; set; } = new List<string>();

        // Revit 2026+: load context of an isolated add-in, null for the shared one.
        public string Context { get; set; }

        public string Error { get; set; }

        // Both X.addin and X.addin.disable exist, renaming would overwrite one.
        public bool HasTwin { get; set; }

        public bool IsDevKit { get; set; }

        // VendorId ADSK.
        public bool IsAutodesk { get; set; }
    }

    public static class AddinManifests
    {
        public const string Extension = ".addin";
        public const string DisabledExtension = ".addin.disable";

        // Set from Revit at startup, otherwise the standard layout.
        public static string CurrentUserFolder { get; set; }
        public static string AllUsersFolder { get; set; }
        public static string RevitVersion { get; set; }

        public static void Locate(string currentUserFolder, string allUsersFolder, string revitVersion)
        {
            RevitVersion = revitVersion;
            CurrentUserFolder = currentUserFolder.IsNullOrEmpty()
                ? StandardFolder(Environment.SpecialFolder.ApplicationData, revitVersion)
                : currentUserFolder;
            AllUsersFolder = allUsersFolder.IsNullOrEmpty()
                ? StandardFolder(Environment.SpecialFolder.CommonApplicationData, revitVersion)
                : allUsersFolder;
        }

        private static string StandardFolder(Environment.SpecialFolder root, string revitVersion) =>
            revitVersion.IsNullOrEmpty()
                ? null
                : Path.Combine(Environment.GetFolderPath(root), "Autodesk", "Revit", "Addins", revitVersion);

        public static List<AddinManifest> Scan()
        {
            var result = new List<AddinManifest>();
            result.AddRange(Scan(CurrentUserFolder, AddinScope.CurrentUser));
            result.AddRange(Scan(AllUsersFolder, AddinScope.AllUsers));
            return result;
        }

        public static IEnumerable<AddinManifest> Scan(string folder, AddinScope scope)
        {
            if (folder.IsNullOrEmpty() || !Directory.Exists(folder))
                return Enumerable.Empty<AddinManifest>();

            var files = Directory.GetFiles(folder)
                .Where(f => IsEnabledFile(f) || IsDisabledFile(f))
                .ToList();

            var names = new HashSet<string>(files.Where(IsEnabledFile).Select(NameOf), StringComparer.OrdinalIgnoreCase);
            return files
                .Select(f => Read(f, scope, twin: !IsEnabledFile(f) && names.Contains(NameOf(f))
                                                || IsEnabledFile(f) && File.Exists(f + ".disable")))
                .OrderBy(m => m.Name, NaturalComparer.OrdinalIgnoreCase)
                .ThenBy(m => m.IsEnabled ? 0 : 1)
                .ToList();
        }

        private static bool IsEnabledFile(string path) => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

        private static bool IsDisabledFile(string path) => path.EndsWith(DisabledExtension, StringComparison.OrdinalIgnoreCase);

        private static string NameOf(string path)
        {
            var file = Path.GetFileName(path);
            var length = IsDisabledFile(path) ? DisabledExtension.Length : Extension.Length;
            return file.Substring(0, file.Length - length);
        }

        public static AddinManifest Read(string path, AddinScope scope, bool twin = false)
        {
            var manifest = new AddinManifest
            {
                FilePath = path,
                Name = NameOf(path),
                Scope = scope,
                IsEnabled = IsEnabledFile(path),
                CanChange = CanRename(path),
                HasTwin = twin
            };

            // .NET errors are in Windows' language otherwise
            var culture = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = Language.Culture;
            try
            {
                var folder = Path.GetDirectoryName(path);
                var root = XDocument.Load(path).Root;
                var addins = root?.Elements().Where(e => e.Name.LocalName == "AddIn").ToList()
                             ?? new List<XElement>();

                foreach (var addin in addins)
                {
                    var type = (string)addin.Attribute("Type") ?? string.Empty;
                    var vendor = addin.Elements().FirstOrDefault(e => e.Name.LocalName == "VendorId")?.Value.Trim();
                    if (string.Equals(vendor, "ADSK", StringComparison.OrdinalIgnoreCase))
                        manifest.IsAutodesk = true;
                    if (type.Equals("Command", StringComparison.OrdinalIgnoreCase))
                        manifest.Commands++;
                    else
                        manifest.Applications++;

                    var assembly = addin.Elements().FirstOrDefault(e => e.Name.LocalName == "Assembly")?.Value.Trim(' ', '\t', '\r', '\n', '"');
                    if (assembly.IsNullOrEmpty())
                        continue;

                    // Relative paths are from the .addin's folder. Dynamo quotes its path.
                    assembly = Environment.ExpandEnvironmentVariables(assembly).Replace('/', '\\');
                    var full = Path.IsPathRooted(assembly) ? assembly : Path.Combine(folder ?? string.Empty, assembly);
                    if (manifest.Assemblies.Contains(full, StringComparer.OrdinalIgnoreCase))
                        continue;

                    manifest.Assemblies.Add(full);
                    if (!File.Exists(full))
                        manifest.MissingAssemblies.Add(full);
                }

#if R2026_OR_GREATER
                manifest.Context = ContextOf(root, manifest);
#endif
            }
            catch (Exception ex)
            {
                manifest.Error = ex.Message;
            }
            finally
            {
                CultureInfo.CurrentUICulture = culture;
            }

            var devKit = typeof(AddinManifests).Assembly.Location;
            manifest.IsDevKit = manifest.Assemblies.Any(a => string.Equals(SafeFullPath(a), devKit, StringComparison.OrdinalIgnoreCase));
            return manifest;
        }

#if R2026_OR_GREATER
        // Unnamed context: Revit makes one per add-in folder.
        private static string ContextOf(XElement root, AddinManifest manifest)
        {
            var settings = root?.Elements().FirstOrDefault(e => e.Name.LocalName == "ManifestSettings");
            string Value(string name) => settings?.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim();

            if (!string.Equals(Value("UseRevitContext"), "false", StringComparison.OrdinalIgnoreCase)) return null;
            var contextName = Value("ContextName");
            return !contextName.IsNullOrEmpty() ? contextName
                : manifest.Assemblies.Count > 0 ? Path.GetDirectoryName(SafeFullPath(manifest.Assemblies[0]))
                : null;
        }
#endif

        private static string SafeFullPath(string path)
        {
            try { return Path.GetFullPath(path); }
            catch { return path; }
        }

        // Won't overwrite a file with the other name.
        public static AddinManifest SetEnabled(AddinManifest manifest, bool enabled)
        {
            if (manifest.IsEnabled == enabled)
                return manifest;

            var folder = Path.GetDirectoryName(manifest.FilePath) ?? string.Empty;
            var target = Path.Combine(folder, manifest.Name + (enabled ? Extension : DisabledExtension));
            if (File.Exists(target))
                throw new IOException(string.Format(ExplorerStrings.TwinExists, Path.GetFileName(target)));

            File.Move(manifest.FilePath, target);
            return Read(target, manifest.Scope);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string fileName, uint desiredAccess, FileShare shareMode,
            IntPtr securityAttributes, FileMode creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

        private const uint DeleteAccess = 0x00010000;

        // Checks delete rights without changing anything.
        private static bool CanRename(string path)
        {
            try
            {
                using (var handle = CreateFile(path, DeleteAccess, FileShare.ReadWrite | FileShare.Delete,
                           IntPtr.Zero, FileMode.Open, 0, IntPtr.Zero))
                    return !handle.IsInvalid;
            }
            catch
            {
                return false;
            }
        }
    }
}
