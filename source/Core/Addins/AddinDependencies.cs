using BIMPlugins.ExtStorage.Extensions;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Threading;
using RevitDevKit.Localization;

namespace RevitDevKit.Core.Addins
{
    public sealed class DllInfo
    {
        public string Path { get; set; }
        public string FileName { get; set; }

        public string AssemblyName { get; set; }
        public Version AssemblyVersion { get; set; }

        // Satellite assembly.
        public string Culture { get; set; }

        // Strong-named: other versions load side by side.
        public bool IsSigned => PublicKeyToken != null;
        public string PublicKeyToken { get; set; }

        public string FileVersion { get; set; }

        public IList<AssemblyName> References { get; set; } = new List<AssemblyName>();

        public string Company { get; set; } = string.Empty;

        public bool IsManaged => AssemblyName != null;
    }

    public enum DependencyLevel
    {
        None,
        // Every add-in loads its own version.
        SideBySide,
        // One copy is shared, usually fine: same assembly version, a newer unsigned one, or redirected up.
        FileOnly,
        // May break: older than built against (unsigned and loaded first, or redirected down).
        Assembly
    }

    public enum CopyState
    {
        Fine,
        // Another file of the same version, or redirected up.
        Differs,
        Breaks
    }

    public sealed class DllCopy
    {
        public string Owner { get; set; }
        public DllInfo Dll { get; set; }
        public bool IsLoaded { get; set; }

        // User can't change its DLLs.
        public bool IsAutodesk { get; set; }

        // Load context of an isolated add-in, null for the shared one.
        public string Context { get; set; }

        // After Revit.exe.config redirects.
        public Version EffectiveVersion { get; set; }
        public CopyState State { get; set; }
    }

    public sealed class LoadedCopy
    {
        public string Path { get; set; }
        public string FileVersion { get; set; }
        public string Owner { get; set; }

        // False for copies in an isolated add-in's context.
        public bool IsShared { get; set; }
    }

    public sealed class VersionGroup
    {
        public string FileName { get; set; }
        public List<DllCopy> Copies { get; set; } = new List<DllCopy>();
        public DependencyLevel Level { get; set; }

        public string Reason { get; set; }
        public string Tip { get; set; }

        public Version RedirectedTo { get; set; }

        public List<LoadedCopy> Loaded { get; set; } = new List<LoadedCopy>();

        // Nothing the user could fix, so not a conflict.
        public bool OnlyAutodesk => Copies.All(c => c.IsAutodesk);

        public bool IsConflict => !OnlyAutodesk && (Level == DependencyLevel.Assembly || Level == DependencyLevel.FileOnly);
    }

    public sealed class DependencyReport
    {
        public string RevitVersion { get; set; }
        public DateTime CheckedAt { get; set; }
        public List<VersionGroup> Groups { get; set; } = new List<VersionGroup>();
    }

    // An add-in's DLLs are the ones next to its assembly; in a shared Addins\<year> only what it references.
    public static class AddinDependencies
    {
        public const string RevitOwner = "Revit";
        private const string RuntimeOwner = ".NET";
        private const string NoVersion = "—";

        // Tests point it elsewhere.
        public static string RevitFolder { get; set; }

        private static readonly ConcurrentDictionary<string, Tuple<DateTime, DllInfo>> Cache =
            new ConcurrentDictionary<string, Tuple<DateTime, DllInfo>>(StringComparer.OrdinalIgnoreCase);

        private static readonly Lazy<HashSet<string>> Cultures = new Lazy<HashSet<string>>(() =>
            new HashSet<string>(CultureInfo.GetCultures(CultureTypes.AllCultures).Select(c => c.Name).Where(n => n.Length > 0), StringComparer.OrdinalIgnoreCase));

        private sealed class Participant
        {
            public string Name;
            public List<string> Mains = new List<string>();
            public List<string> Folders = new List<string>();
            public Dictionary<string, string> Index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> Own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public bool Shared;
            public bool Autodesk;
            public string Context;
        }

        public static DependencyReport Scan(IEnumerable<AddinManifest> manifests, IList<Tuple<string, string, bool>> loadedAssemblies,
            IList<string> loadedModules, CancellationToken token)
        {
            var revitFolder = RevitFolderPath;
            var enabled = manifests.Where(m => m.IsEnabled && m.Error == null).ToList();

            var sharedFolders = new HashSet<string>(enabled.Select(m => Path.GetDirectoryName(m.FilePath)), StringComparer.OrdinalIgnoreCase) { revitFolder };
            var participants = new List<Participant>();
            foreach (var manifest in enabled)
            {
                var p = participants.FirstOrDefault(x => x.Name == manifest.Name);
                if (p == null) participants.Add(p = new Participant { Name = manifest.Name });
                p.Autodesk |= manifest.IsAutodesk;
                p.Context ??= manifest.Context;

                foreach (var main in manifest.Assemblies.Where(File.Exists))
                {
                    p.Mains.Add(main);
                    p.Own.Add(main);
                    var folder = Path.GetDirectoryName(main);
                    if (folder == null || p.Folders.Contains(folder, StringComparer.OrdinalIgnoreCase)) continue;
                    p.Folders.Add(folder);

                    // Shared folder: only what the assembly references.
                    if (IsShared(folder, sharedFolders, revitFolder))
                    {
                        p.Shared = true;
                        foreach (var file in Dlls(folder, recursive: false))
                            if (!p.Index.ContainsKey(Path.GetFileName(file))) p.Index[Path.GetFileName(file)] = file;
                    }
                    else
                    {
                        foreach (var file in Dlls(folder, recursive: true))
                            p.Own.Add(file);
                    }
                }
            }

            participants.RemoveAll(p => p.Mains.Count == 0);

            // Not every Autodesk add-in says ADSK in its .addin.
            foreach (var p in participants.Where(x => !x.Autodesk))
                p.Autodesk = p.Mains.Any(m => Read(m).Company.StartsWith("Autodesk", StringComparison.OrdinalIgnoreCase));

            foreach (var p in participants.Where(x => x.Shared))
            {
                var queue = new Queue<string>(p.Mains);
                while (queue.Count > 0)
                {
                    token.ThrowIfCancellationRequested();
                    foreach (var reference in Read(queue.Dequeue()).References)
                    {
                        if (p.Index.TryGetValue(reference.Name + ".dll", out var local) && p.Own.Add(local))
                            queue.Enqueue(local);
                    }
                }
            }

            token.ThrowIfCancellationRequested();

            var report = new DependencyReport { RevitVersion = AddinManifests.RevitVersion, CheckedAt = DateTime.Now };
            var loadedByName = loadedAssemblies
                .GroupBy(a => a.Item1, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

            string OwnerOf(string path)
            {
                if (path.IsNullOrEmpty()) return null;
                var owner = participants.FirstOrDefault(p => p.Own.Contains(path) || !p.Shared && p.Folders.Any(f => IsUnder(path, f)));
                if (owner != null) return owner.Name;
                if (string.Equals(Path.GetDirectoryName(path), revitFolder, StringComparison.OrdinalIgnoreCase)) return RevitOwner;
#if !NETFRAMEWORK
                if (RuntimeDlls.Value.Contains(path)) return RuntimeOwner;
#endif
                return path.Contains(@"\assembly\GAC", StringComparison.OrdinalIgnoreCase) ? "GAC" : null;
            }

            // One copy per add-in and name (x64\ and x86\ aren't a clash). .NET finds the nearest one first.
            var copies = new Dictionary<string, List<DllCopy>>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in participants)
            {
                token.ThrowIfCancellationRequested();
                foreach (var sameName in p.Own.Select(Read).Where(IsComparable).GroupBy(d => d.FileName, StringComparer.OrdinalIgnoreCase))
                {
                    var nearest = sameName.OrderBy(d => Depth(d.Path, p.Folders)).ThenBy(d => d.Path, StringComparer.OrdinalIgnoreCase).First();
                    Add(copies, new DllCopy { Owner = p.Name, Dll = nearest, IsAutodesk = p.Autodesk, Context = p.Context });
                }
            }

            foreach (var name in copies.Keys.ToList())
            {
                var revitCopy = Path.Combine(revitFolder, name);
                if (File.Exists(revitCopy) && IsComparable(Read(revitCopy)))
                    Add(copies, new DllCopy { Owner = RevitOwner, Dll = Read(revitCopy), IsAutodesk = true });
            }

#if NETFRAMEWORK
            var redirects = Redirects(Path.Combine(revitFolder, "Revit.exe.config"));
#else
            foreach (var path in RuntimeDlls.Value.Where(p => !IsUnder(p, revitFolder) && copies.ContainsKey(Path.GetFileName(p))))
            {
                if (Read(path).IsManaged)
                    Add(copies, new DllCopy { Owner = RuntimeOwner, Dll = Read(path), IsAutodesk = true });
            }
#endif
            var modules = new HashSet<string>(loadedModules ?? new string[0], StringComparer.OrdinalIgnoreCase);
            foreach (var list in copies.Values)
            {
                if (list.Select(c => c.Owner).Distinct().Count() < 2) continue;

                var group = new VersionGroup
                {
                    FileName = list[0].Dll.FileName,
                    Copies = list.OrderBy(c => c.Owner == RevitOwner || c.Owner == RuntimeOwner ? 0 : 1).ThenBy(c => c.Owner, StringComparer.OrdinalIgnoreCase).ToList()
                };
                var simpleName = list.FirstOrDefault(c => c.Dll.IsManaged)?.Dll.AssemblyName;
                var loadedPaths = simpleName != null && loadedByName.TryGetValue(simpleName, out var known) ? known
                    : modules.Where(m => string.Equals(Path.GetFileName(m), group.FileName, StringComparison.OrdinalIgnoreCase)).Select(m => Tuple.Create(simpleName, m, true)).ToList();
                foreach (var samePath in loadedPaths.GroupBy(l => l.Item2, StringComparer.OrdinalIgnoreCase))
                {
                    var path = samePath.Key;
                    group.Loaded.Add(new LoadedCopy { Path = path, IsShared = samePath.Any(l => l.Item3), FileVersion = File.Exists(path) ? Read(path).FileVersion : "?", Owner = OwnerOf(path) });
                    foreach (var copy in group.Copies.Where(c => string.Equals(c.Dll.Path, path, StringComparison.OrdinalIgnoreCase)))
                        copy.IsLoaded = true;
                }

#if NETFRAMEWORK
                Evaluate(group, simpleName != null && redirects.TryGetValue(simpleName, out var ranges) ? ranges : null);
#else
                Evaluate(group);
#endif
                report.Groups.Add(group);
            }

            report.Groups = report.Groups.OrderByDescending(g => g.Level).ThenBy(g => g.FileName, StringComparer.OrdinalIgnoreCase).ToList();
            return report;
        }

        private static DllInfo Newest(IEnumerable<DllInfo> dlls) =>
            dlls.OrderByDescending(d => d.AssemblyVersion).ThenByDescending(d => ParseVersion(d.FileVersion)).First();

#if !NETFRAMEWORK
        // The runtime's own DLLs, they win over any other copy.
        private static readonly Lazy<HashSet<string>> RuntimeDlls = new Lazy<HashSet<string>>(() =>
            new HashSet<string>(((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty).Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries),
                StringComparer.OrdinalIgnoreCase));

        // A context holds one version, signed or not: an older request gets it, a newer one fails.
        private static void Evaluate(VersionGroup group)
        {
            var copies = group.Copies;
            if (!copies.All(c => c.Dll.IsManaged))
            {
                var file = group.Loaded.Where(l => File.Exists(l.Path)).Select(l => Read(l.Path)).FirstOrDefault() ?? Newest(copies.Select(c => c.Dll));
                foreach (var copy in copies)
                    copy.State = copy.Dll.FileVersion != file.FileVersion ? CopyState.Differs : CopyState.Fine;

                var differs = copies.Any(c => c.State == CopyState.Differs);
                group.Level = differs ? DependencyLevel.FileOnly : DependencyLevel.None;
                group.Reason = differs ? ExplorerStrings.ReasonFileVersions : ExplorerStrings.ReasonSame;
                return;
            }

            var runtime = copies.FirstOrDefault(c => c.Owner == RuntimeOwner)?.Dll;
            foreach (var context in copies.GroupBy(c => c.Context, StringComparer.OrdinalIgnoreCase))
                EvaluateContext(group, context.ToList(), context.Key == null ? runtime : null);
            if (group.Level != DependencyLevel.None) return;

            if (copies.Any(c => c.Context != null) && copies.Select(c => Tuple.Create(c.Dll.AssemblyVersion, c.Dll.FileVersion)).Distinct().Count() > 1)
            {
                group.Level = DependencyLevel.SideBySide;
                group.Reason = ExplorerStrings.ReasonIsolated;
                group.Tip = ExplorerStrings.IsolatedTip;
            }
            else if (runtime != null)
            {
                group.Reason = string.Format(ExplorerStrings.ReasonRuntime, runtime.AssemblyVersion);
                group.Tip = ExplorerStrings.RuntimeTip;
            }
            else
            {
                group.Reason = ExplorerStrings.ReasonSame;
            }
        }

        // Keeps the worst context's verdict in the group.
        private static void EvaluateContext(VersionGroup group, List<DllCopy> copies, DllInfo runtime)
        {
            var loaded = group.Loaded.Where(l => File.Exists(l.Path) && (copies[0].Context == null ? l.IsShared
                : copies.Any(c => string.Equals(c.Dll.Path, l.Path, StringComparison.OrdinalIgnoreCase)))).Select(l => Read(l.Path)).FirstOrDefault();
            var reference = runtime ?? loaded ?? Newest(copies.Select(c => c.Dll));
            foreach (var copy in copies)
            {
                var breaks = copy.Dll.AssemblyVersion > reference.AssemblyVersion;
                copy.EffectiveVersion = breaks ? null : reference.AssemblyVersion;
                copy.State = breaks ? CopyState.Breaks
                    : runtime == null && (copy.Dll.AssemblyVersion != reference.AssemblyVersion || copy.Dll.FileVersion != reference.FileVersion) ? CopyState.Differs
                    : CopyState.Fine;
            }

            var level = copies.Any(c => c.State == CopyState.Breaks) ? DependencyLevel.Assembly
                : copies.Any(c => c.State == CopyState.Differs) ? DependencyLevel.FileOnly
                : DependencyLevel.None;
            if (level <= group.Level) return;

            var versionsDiffer = copies.Select(c => c.Dll.AssemblyVersion).Distinct().Count() > 1;
            group.Level = level;
            group.Reason = runtime != null ? string.Format(ExplorerStrings.ReasonRuntimeOlder, runtime.AssemblyVersion)
                : versionsDiffer ? ExplorerStrings.ReasonOneVersion
                : ExplorerStrings.ReasonSameAssemblyFiles;
            group.Tip = runtime != null ? ExplorerStrings.RuntimeOlderTip
                : versionsDiffer ? ExplorerStrings.OneVersionTip
                : ExplorerStrings.FileOnlyTip;
        }
#else
        private sealed class Redirect
        {
            public Version Low;
            public Version High;
            public Version To;
        }

        // Only versions in oldVersion are redirected: "0.0.0.0-11.0.0.0" leaves 12 and 13 alone.
        private static Dictionary<string, List<Redirect>> Redirects(string configPath)
        {
            var result = new Dictionary<string, List<Redirect>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(configPath)) return result;
                foreach (var dependent in System.Xml.Linq.XDocument.Load(configPath).Descendants().Where(e => e.Name.LocalName == "dependentAssembly"))
                {
                    var name = (string)dependent.Elements().FirstOrDefault(e => e.Name.LocalName == "assemblyIdentity")?.Attribute("name");
                    if (name.IsNullOrEmpty()) continue;

                    foreach (var redirect in dependent.Elements().Where(e => e.Name.LocalName == "bindingRedirect"))
                    {
                        var range = ((string)redirect.Attribute("oldVersion") ?? string.Empty).Split('-');
                        if (!Version.TryParse((string)redirect.Attribute("newVersion"), out var to)
                            || !Version.TryParse(range[0].Trim(), out var low)
                            || !Version.TryParse(range[range.Length - 1].Trim(), out var high))
                            continue;

                        if (!result.TryGetValue(name, out var list)) result[name] = list = new List<Redirect>();
                        list.Add(new Redirect { Low = low, High = high, To = to });
                    }
                }
            }
            catch (Exception)
            {
                // Unreadable config, no redirects.
            }

            return result;
        }

        // Unsigned: first loaded wins for everyone. Signed: each version loads separately. Native: by file version.
        private static void Evaluate(VersionGroup group, List<Redirect> redirects)
        {
            var copies = group.Copies;
            var loaded = group.Loaded.Where(l => File.Exists(l.Path)).Select(l => Read(l.Path)).ToList();

            if (!copies.All(c => c.Dll.IsManaged) || !copies.All(c => c.Dll.IsSigned))
            {
                // Load order decides who wins, so differing versions stay a conflict even if this session was fine.
                var native = !copies.All(c => c.Dll.IsManaged);
                var reference = loaded.FirstOrDefault() ?? Newest(copies.Select(c => c.Dll));
                foreach (var copy in copies)
                {
                    copy.EffectiveVersion = reference.AssemblyVersion;
                    copy.State = !native && copy.Dll.AssemblyVersion > reference.AssemblyVersion ? CopyState.Breaks
                        : !native && copy.Dll.AssemblyVersion < reference.AssemblyVersion ? CopyState.Differs
                        : copy.Dll.FileVersion != reference.FileVersion ? CopyState.Differs
                        : CopyState.Fine;
                }

                // Worst copy wins.
                var versionsDiffer = !native && copies.Select(c => c.Dll.AssemblyVersion).Distinct().Count() > 1;
                group.Level = copies.Any(c => c.State == CopyState.Breaks) ? DependencyLevel.Assembly
                    : versionsDiffer || copies.Any(c => c.State == CopyState.Differs) ? DependencyLevel.FileOnly
                    : DependencyLevel.None;
                group.Reason = versionsDiffer ? ExplorerStrings.ReasonUnsigned
                    : group.Level == DependencyLevel.FileOnly ? (native ? ExplorerStrings.ReasonFileVersions : ExplorerStrings.ReasonSameAssemblyFiles)
                    : ExplorerStrings.ReasonSame;
                return;
            }

            foreach (var copy in copies)
                copy.EffectiveVersion = redirects?.FirstOrDefault(r => copy.Dll.AssemblyVersion >= r.Low && copy.Dll.AssemblyVersion <= r.High)?.To
                                        ?? copy.Dll.AssemblyVersion;

            var versions = copies.GroupBy(c => c.EffectiveVersion).ToList();
            string filesDiffer = null;
            foreach (var version in versions)
            {
                var own = version.Where(c => c.Dll.AssemblyVersion == version.Key).Select(c => c.Dll).ToList();
                var reference = loaded.FirstOrDefault(l => l.AssemblyVersion == version.Key) ?? (own.Count > 0 ? Newest(own) : null);
                foreach (var copy in version)
                {
                    copy.State = copy.EffectiveVersion < copy.Dll.AssemblyVersion ? CopyState.Breaks
                        : copy.EffectiveVersion > copy.Dll.AssemblyVersion ? CopyState.Differs
                        : reference != null && copy.Dll.FileVersion != reference.FileVersion ? CopyState.Differs
                        : CopyState.Fine;
                    if (copy.State == CopyState.Differs && copy.EffectiveVersion == copy.Dll.AssemblyVersion) filesDiffer = version.Key.ToString();
                }
            }

            var redirected = copies.FirstOrDefault(c => c.EffectiveVersion != c.Dll.AssemblyVersion);
            group.RedirectedTo = redirected?.EffectiveVersion;

            if (copies.Any(c => c.State == CopyState.Breaks))
            {
                group.Level = DependencyLevel.Assembly;
                group.Reason = string.Format(ExplorerStrings.ReasonRedirectOlder, copies.First(c => c.State == CopyState.Breaks).EffectiveVersion);
            }
            else if (copies.Any(c => c.State == CopyState.Differs))
            {
                group.Level = DependencyLevel.FileOnly;
                group.Reason = filesDiffer == null ? string.Format(ExplorerStrings.ReasonRedirect, group.RedirectedTo)
                    : versions.Count > 1 ? string.Format(ExplorerStrings.ReasonVersionFiles, filesDiffer)
                    : ExplorerStrings.ReasonSameAssemblyFiles;
            }
            else if (versions.Count > 1)
            {
                group.Level = DependencyLevel.SideBySide;
                group.Reason = ExplorerStrings.ReasonSigned;
            }
            else
            {
                group.Level = DependencyLevel.None;
                group.Reason = ExplorerStrings.ReasonSame;
            }
        }

#endif

        private static Version ParseVersion(string text) => Version.TryParse(text, out var version) ? version : new Version(0, 0);

        public static string Reason(VersionGroup group) => group.Reason ?? string.Empty;

        // Resources aren't versions, and an unversioned native DLL has nothing to compare.
        private static bool IsComparable(DllInfo dll) =>
            !dll.FileName.EndsWith(".resources.dll", StringComparison.OrdinalIgnoreCase)
            && dll.Culture.IsNullOrEmpty()
            && (dll.IsManaged || dll.FileVersion != NoVersion);

        private static int Depth(string path, List<string> folders)
        {
            var folder = folders.FirstOrDefault(f => IsUnder(path, f));
            if (folder == null) return int.MaxValue;
            return path.Substring(folder.TrimEnd('\\').Length + 1).Count(c => c == '\\');
        }

        private static void Add(Dictionary<string, List<DllCopy>> copies, DllCopy copy)
        {
            if (!copies.TryGetValue(copy.Dll.FileName, out var list)) copies[copy.Dll.FileName] = list = new List<DllCopy>();
            if (!list.Any(c => c.Owner == copy.Owner))
                list.Add(copy);
        }

        // Manifest folders, Revit's folder and above are never one add-in's.
        private static bool IsShared(string folder, HashSet<string> sharedFolders, string revitFolder) =>
            sharedFolders.Contains(folder.TrimEnd('\\')) || IsUnder(revitFolder, folder) || Path.GetPathRoot(folder) == folder;

        internal static bool IsUnder(string path, string folder) =>
            path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) || string.Equals(path.TrimEnd('\\'), folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

        private static IEnumerable<string> Dlls(string folder, bool recursive)
        {
            var result = new List<string>();
            try
            {
                if (!Directory.Exists(folder)) return result;
                result.AddRange(Directory.GetFiles(folder, "*.dll"));
                if (recursive)
                {
                    foreach (var sub in Directory.GetDirectories(folder))
                        if (!Cultures.Value.Contains(Path.GetFileName(sub)))
                            result.AddRange(Dlls(sub, recursive: true));
                }
            }
            catch (Exception)
            {
                // No access, keep what we have.
            }

            return result;
        }

        // Cached per file version, hundreds of DLLs in Program Files.
        public static DllInfo Read(string path)
        {
            DateTime stamp;
            try { stamp = File.GetLastWriteTimeUtc(path); }
            catch { stamp = DateTime.MinValue; }

            if (Cache.TryGetValue(path, out var cached) && cached.Item1 == stamp)
                return cached.Item2;

            var info = new DllInfo { Path = path, FileName = Path.GetFileName(path), FileVersion = FileVersionOf(path, out var company), Company = company };
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var pe = new PEReader(stream))
                {
                    if (pe.HasMetadata)
                    {
                        var metadata = pe.GetMetadataReader();
                        if (metadata.IsAssembly)
                        {
                            var definition = metadata.GetAssemblyDefinition();
                            info.AssemblyName = metadata.GetString(definition.Name);
                            info.AssemblyVersion = definition.Version;
                            info.Culture = metadata.GetString(definition.Culture);
                            info.PublicKeyToken = TokenOf(metadata.GetBlobBytes(definition.PublicKey));
                        }

                        info.References = metadata.AssemblyReferences
                            .Select(h => metadata.GetAssemblyReference(h))
                            .Select(r => new AssemblyName { Name = metadata.GetString(r.Name), Version = r.Version })
                            .ToList();
                    }
                }
            }
            catch (Exception)
            {
                // Not a PE file or unreadable.
            }

            Cache[path] = Tuple.Create(stamp, info);
            return info;
        }

        // Last 8 bytes of the key's SHA-1, reversed.
        private static string TokenOf(byte[] publicKey)
        {
            if (publicKey == null || publicKey.Length == 0) return null;
            using (var sha1 = System.Security.Cryptography.SHA1.Create())
            {
                var hash = sha1.ComputeHash(publicKey);
                return string.Concat(hash.Skip(hash.Length - 8).Reverse().Select(b => b.ToString("x2")));
            }
        }

        internal static string FileVersionOf(string path) => FileVersionOf(path, out _);

        internal static string RevitFolderPath => (RevitFolder ?? AppDomain.CurrentDomain.BaseDirectory).TrimEnd('\\');

        // The Assemblies tab asks for ~600 DLLs on every refresh and version resources are slow to read.
        private static readonly Dictionary<string, (DateTime WriteTime, string Version, string Company)> FileVersions =
            new Dictionary<string, (DateTime, string, string)>(StringComparer.OrdinalIgnoreCase);

        private static string FileVersionOf(string path, out string company)
        {
            DateTime writeTime;
            try { writeTime = File.GetLastWriteTimeUtc(path); }
            catch { writeTime = DateTime.MinValue; }

            lock (FileVersions)
            {
                if (FileVersions.TryGetValue(path, out var known) && known.WriteTime == writeTime)
                {
                    company = known.Company;
                    return known.Version;
                }
            }

            var version = ReadFileVersion(path, out company);
            lock (FileVersions) FileVersions[path] = (writeTime, version, company);
            return version;
        }

        private static string ReadFileVersion(string path, out string company)
        {
            company = string.Empty;
            try
            {
                var version = FileVersionInfo.GetVersionInfo(path);
                company = version.CompanyName?.Trim() ?? string.Empty;
                if (version.FileMajorPart == 0 && version.FileMinorPart == 0 && version.FileBuildPart == 0 && version.FilePrivatePart == 0)
                    return version.FileVersion.IsNullOrWhiteSpace() ? NoVersion : version.FileVersion.Trim();
                return version.FileMajorPart + "." + version.FileMinorPart + "." + version.FileBuildPart;
            }
            catch
            {
                return "?";
            }
        }

        public static string ToMarkdown(DependencyReport report, bool onlyProblems)
        {
            var text = new StringBuilder();
            text.AppendLine("### Revit " + (report.RevitVersion ?? "") + ": " + ExplorerStrings.ReportDependencies + " (" + report.CheckedAt.ToString("yyyy-MM-dd HH:mm") + ")");
            text.AppendLine();

            var groups = report.Groups.Where(g => !onlyProblems || g.IsConflict).ToList();
            if (groups.Count == 0)
            {
                text.AppendLine(ExplorerStrings.ReportNoDifferences);
                return text.ToString();
            }

            var owners = groups.SelectMany(g => g.Copies.Select(c => c.Owner)).Distinct()
                .OrderBy(o => o == RevitOwner || o == RuntimeOwner ? 0 : 1).ThenBy(o => o, StringComparer.OrdinalIgnoreCase).ToList();
            var header = new[] { "DLL", ExplorerStrings.ReportWhy }.Concat(owners).Concat(new[] { ExplorerStrings.ReportLoaded }).ToArray();
            Table(text, header, groups.Select(g => new[] { g.FileName, Reason(g) }
                .Concat(owners.Select(o => g.Copies.FirstOrDefault(c => c.Owner == o)?.Dll.FileVersion ?? "-"))
                .Concat(new[] { g.Loaded.Count == 0 ? "-" : string.Join(", ", g.Loaded.Select(l => l.FileVersion + " (" + (l.Owner ?? l.Path) + ")")) })
                .ToArray()));
            return text.ToString();
        }

        // Padded so it reads as a table in plain text too.
        internal static void Table(StringBuilder text, string[] header, IEnumerable<string[]> rows, params int[] rightAligned)
        {
            var all = new[] { header }.Concat(rows).ToList();
            var widths = Enumerable.Range(0, header.Length).Select(i => all.Max(r => r[i].Length)).ToList();
            bool Right(int i) => rightAligned.Contains(i);
            string Line(string[] cells) => "| " + string.Join(" | ", cells.Select((c, i) => Right(i) ? c.PadLeft(widths[i]) : c.PadRight(widths[i]))) + " |";

            text.AppendLine(Line(header));
            text.AppendLine("|" + string.Join("|", widths.Select((w, i) => Right(i) ? new string('-', w + 1) + ":" : new string('-', w + 2))) + "|");
            foreach (var row in all.Skip(1))
                text.AppendLine(Line(row));
        }
    }
}
