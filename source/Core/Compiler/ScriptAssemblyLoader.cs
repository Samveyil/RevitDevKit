using BIMPlugins.ExtStorage.Extensions;
using RevitDevKit.Core.Output;
using RevitDevKit.Localization;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

#if !NETFRAMEWORK
using System.Runtime.Loader;
#endif

namespace RevitDevKit.Core.Compiler
{
    public static class ScriptAssemblyLoader
    {
        private static readonly object Sync = new object();

        // Origin of what we loaded from bytes: the DLL path, or "" for a compiled script.
        // Assemblies loaded from bytes have no location, so remember where they came from ("" for scripts).
        private static readonly ConditionalWeakTable<Assembly, string> Origins = new ConditionalWeakTable<Assembly, string>();

        public static bool TryGetOrigin(Assembly assembly, out string originalPath) => Origins.TryGetValue(assembly, out originalPath);

        private static Assembly Remember(Assembly assembly, string originalPath)
        {
            try { Origins.Add(assembly, originalPath ?? string.Empty); }
            catch (ArgumentException) { }
            return assembly;
        }

        public static Assembly Load(string name, byte[] peBytes, byte[] pdbBytes)
        {
#if NETFRAMEWORK
            return Remember(pdbBytes != null && pdbBytes.Length > 0
                ? Assembly.Load(peBytes, pdbBytes)
                : Assembly.Load(peBytes), null);
#else
            WpfAssemblyCache.RemoveUnloadable();
            var context = new UnloadableContext(name);

            using (var pe = new MemoryStream(peBytes))
            using (var pdb = pdbBytes != null && pdbBytes.Length > 0 ? new MemoryStream(pdbBytes) : null)
            {
                var assembly = Remember(context.LoadFromStream(pe, pdb), null);
                // Takes effect once nothing uses the script. WPF timers keep the context itself alive
                context.Dispose();
                return assembly;
            }
#endif
        }

        // No ExtStorage here, resolving it calls this
        internal static bool IsSatellite(AssemblyName name) => !string.IsNullOrEmpty(name.CultureName);

        // "ru\MyAddin.resources" for a satellite
        internal static string RelativeName(AssemblyName name) => Path.Combine(name.CultureName ?? string.Empty, name.Name);

        // From a shadow copy so the original stays unlocked. .NET Framework can't unload it; .NET 8 uses a collectible context.
        public static LoadedAssembly LoadFromFile(string path)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException(CoreStrings.DllNotFound, path);

            var original = Path.GetFullPath(path);
            var sourceDir = Path.GetDirectoryName(original);
            var shadowDir = Path.Combine(
                Path.GetTempPath(),
                "RevitDevKit",
                Path.GetFileNameWithoutExtension(original) + "_" + DateTime.Now.ToString("HHmmss_fff")
            );

            Directory.CreateDirectory(shadowDir);

            var shadowPath = Path.Combine(shadowDir, Path.GetFileName(original));
            CopyWithSiblings(sourceDir, shadowDir);

            Assembly assembly;
            IDisposable owner = null;

#if NETFRAMEWORK
            assembly = LoadBytes(shadowPath);
            Siblings.Watch(assembly, new SiblingFolder(sourceDir, shadowDir));
#else
            var context = new UnloadableContext(Path.GetFileNameWithoutExtension(original), shadowDir);
            owner = context;
            assembly = context.LoadFromAssemblyPath(shadowPath);
#endif
            Remember(assembly, original);

            return new LoadedAssembly
            {
                Assembly = assembly,
                OriginalPath = original,
                Owner = owner
            };
        }

        // Revit 2024 and older keep the first copy of a sibling DLL, so warn after a rebuild. 2025+ reloads them.
        public static void WarnAboutRebuiltSiblings()
        {
#if NETFRAMEWORK
            Siblings.WarnAboutRebuilt();
#endif
        }

        public static bool TryUnload(LoadedAssembly loaded)
        {
#if NETFRAMEWORK
            return false;
#else
            var context = loaded == null ? null : loaded.Owner as UnloadableContext;
            if (context == null) return false;

            context.Dispose();
            return true;
#endif
        }

        // A context unloads only after its finalizer, so it takes several passes
        public static void CollectUnloaded()
        {
#if !NETFRAMEWORK
            WpfAssemblyCache.RemoveUnloadable();
            for (var i = 0; i < 3 && AnyCollectible(); i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
#endif
        }

#if !NETFRAMEWORK
        // Not inlined, or the caller's stack would keep the assemblies
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool AnyCollectible() => AppDomain.CurrentDomain.GetAssemblies().Any(a => a.IsCollectible);
#endif

#if NETFRAMEWORK
        private static Assembly LoadBytes(string path)
        {
            var bytes = File.ReadAllBytes(path);
            var pdbPath = Path.ChangeExtension(path, ".pdb");
            return File.Exists(pdbPath)
                ? Assembly.Load(bytes, File.ReadAllBytes(pdbPath))
                : Assembly.Load(bytes);
        }

        private sealed class SiblingFolder(string originalDir, string shadowDir)
        {
            public string OriginalDir { get; } = originalDir;
            public string ShadowDir { get; } = shadowDir;

            public Dictionary<string, Assembly> Loaded { get; } = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
        }

        // A DLL loaded from bytes has no folder, so .NET can't find its siblings. Look in the copy of its folder
        // A DLL loaded from bytes has no folder, so .NET can't find its siblings: load them from the copy of its folder.
        // .NET Framework asks for a name/version once, so a sibling rebuilt with the same version stays old until restart.
        private static class Siblings
        {
            private static readonly ConditionalWeakTable<Assembly, SiblingFolder> Folders = new ConditionalWeakTable<Assembly, SiblingFolder>();

            private static readonly Dictionary<string, FileStamp> Taken = new Dictionary<string, FileStamp>(StringComparer.OrdinalIgnoreCase);
            private static bool _subscribed;

            public static void Watch(Assembly assembly, SiblingFolder folder)
            {
                lock (Sync)
                {
                    try { Folders.Add(assembly, folder); }
                    catch (ArgumentException) { }

                    if (_subscribed) return;
                    _subscribed = true;
                    AppDomain.CurrentDomain.AssemblyResolve += Resolve;
                }
            }

            private static Assembly Resolve(object sender, ResolveEventArgs args)
            {
                try
                {
                    var requester = args.RequestingAssembly;
                    if (requester == null || !Folders.TryGetValue(requester, out var folder)) return null;

                    var name = RelativeName(new AssemblyName(args.Name));

                    lock (Sync)
                    {
                        if (folder.Loaded.TryGetValue(name, out var loaded)) return loaded;

                        var path = Path.Combine(folder.ShadowDir, name + ".dll");
                        if (!File.Exists(path)) return null;

                        var assembly = LoadBytes(path);
                        folder.Loaded[name] = assembly;
                        var original = Path.Combine(folder.OriginalDir, name + ".dll");
                        Taken[name] = new FileStamp(original, File.Exists(original) ? new FileInfo(original) : new FileInfo(path));
                        Remember(assembly, Path.Combine(folder.OriginalDir, name + ".dll"));
                        try { Folders.Add(assembly, folder); }
                        catch (ArgumentException) { }

                        ConsoleOutput.Debug(string.Format(CoreStrings.SiblingLoaded, name + ".dll"));
                        return assembly;
                    }
                }
                catch
                {
                    return null;
                }
            }

            public static void WarnAboutRebuilt()
            {
                lock (Sync)
                {
                    foreach (var name in Taken.Keys.ToList())
                    {
                        var taken = Taken[name];
                        var file = new FileInfo(taken.Path);
                        if (!file.Exists || taken.Matches(file)) continue;

                        // Once per build.
                        Taken[name] = new FileStamp(taken.Path, file) { Version = taken.Version };
                        if (VersionOf(file.FullName) != taken.Version) continue;

                        ConsoleOutput.Warning(string.Format(CoreStrings.SiblingRebuilt, name + ".dll"));
                    }
                }
            }

            private static Version VersionOf(string path)
            {
                try { return AssemblyName.GetAssemblyName(path).Version; }
                catch { return null; }
            }

            private sealed class FileStamp(string path, FileInfo file)
            {
                private readonly DateTime _writeTime = file.LastWriteTimeUtc;
                private readonly long _length = file.Length;

                public string Path { get; } = path;

                // The loaded copy's version, a rebuild with the same version keeps it.
                public Version Version { get; set; } = VersionOf(file.FullName);

                public bool Matches(FileInfo other) => other.LastWriteTimeUtc == _writeTime && other.Length == _length;
            }
        }
#endif

        private static void CopySatellites(string sourceDir, string targetDir)
        {
            foreach (var dir in Directory.GetDirectories(sourceDir))
            {
                try
                {
                    var files = Directory.GetFiles(dir, "*.resources.dll");
                    if (files.Length == 0) continue;

                    var target = Path.Combine(targetDir, Path.GetFileName(dir));
                    Directory.CreateDirectory(target);
                    foreach (var file in files) File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
                }
                catch { }
            }
        }

        private static void CopyWithSiblings(string sourceDir, string targetDir)
        {
            if (sourceDir.IsNullOrEmpty() || !Directory.Exists(sourceDir))
                return;

            CopySatellites(sourceDir, targetDir);

            foreach (var file in Directory.GetFiles(sourceDir))
            {
                var ext = Path.GetExtension(file);
                if (!ext.Equals(".dll", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".pdb", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".json", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".config", StringComparison.OrdinalIgnoreCase))
                    continue;

                try
                {
                    File.Copy(file, Path.Combine(targetDir, Path.GetFileName(file)), true);
                }
                catch { }
            }
        }

#if !NETFRAMEWORK
        // Same order as on .NET Framework: what DevKit or Revit already loaded, then the DLL's own folder.
        private sealed class UnloadableContext : AssemblyLoadContext, IDisposable
        {
            // Revit may load DevKit into its own context, then the default one doesn't know DevKit and its packages.
            private static readonly AssemblyLoadContext Host = GetLoadContext(typeof(ScriptAssemblyLoader).Assembly) ?? Default;

            private readonly AssemblyDependencyResolver _resolver;
            private readonly string _probeDir;

            public UnloadableContext(string name, string probeDir = null)
                : base("RDK_" + name, isCollectible: true)
            {
                _probeDir = probeDir;
                if (probeDir != null)
                {
                    var main = Path.Combine(probeDir, name + ".dll");
                    if (File.Exists(main)) _resolver = new AssemblyDependencyResolver(main);
                }
            }

            protected override Assembly Load(AssemblyName assemblyName)
            {
                if (IsSatellite(assemblyName))
                {
                    var satellite = _probeDir == null ? null : Path.Combine(_probeDir, RelativeName(assemblyName) + ".dll");
                    return File.Exists(satellite) ? LoadFromAssemblyPath(satellite) : null;
                }

                var shared = Loaded(Host, assemblyName) ?? Loaded(Default, assemblyName);
                if (shared != null) return shared;

                if (Host != Default)
                {
                    try { return Host.LoadFromAssemblyName(assemblyName); }
                    catch { }
                }

                var path = _resolver?.ResolveAssemblyToPath(assemblyName);
                if (path == null && _probeDir != null)
                {
                    var sibling = Path.Combine(_probeDir, assemblyName.Name + ".dll");
                    if (File.Exists(sibling)) path = sibling;
                }

                // null lets the default context and AssemblyResolve try.
                return path == null ? null : LoadFromAssemblyPath(path);
            }

            private static Assembly Loaded(AssemblyLoadContext context, AssemblyName name) =>
                context.Assemblies.FirstOrDefault(a => AssemblyName.ReferenceMatchesDefinition(name, a.GetName()));

            public void Dispose()
            {
                try { Unload(); } catch { }
            }
        }
#endif
    }

    public sealed class LoadedAssembly
    {
        public Assembly Assembly { get; set; }
        public string OriginalPath { get; set; }
        internal IDisposable Owner { get; set; }

        public string DisplayName => System.IO.Path.GetFileName(OriginalPath);
    }

    // Assemblies can't be unloaded on .NET Framework, so reuse an unchanged one instead of leaking a copy per run.
    public static class CachedAssemblyLoader
    {
        private static readonly Dictionary<string, Entry> Cache =
            new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

        private static readonly object Sync = new object();

        public static LoadedAssembly Load(string path)
        {
            var file = new FileInfo(Path.GetFullPath(path));
            if (!file.Exists)
                throw new FileNotFoundException(CoreStrings.DllNotFound, file.FullName);

            ScriptAssemblyLoader.WarnAboutRebuiltSiblings();

            lock (Sync)
            {
                if (Cache.TryGetValue(file.FullName, out var cached) &&
                    cached.WriteTime == file.LastWriteTimeUtc && cached.Length == file.Length)
                    return cached.Loaded;

                var loaded = ScriptAssemblyLoader.LoadFromFile(file.FullName);

                if (cached != null)
                {
                    ConsoleOutput.Debug(ScriptAssemblyLoader.TryUnload(cached.Loaded)
                        ? string.Format(CoreStrings.PreviousUnloaded, loaded.DisplayName)
                        : string.Format(CoreStrings.NewVersionLoaded, loaded.DisplayName));
                }

                Cache[file.FullName] = new Entry(loaded, file.LastWriteTimeUtc, file.Length);
                return loaded;
            }
        }

        public static void Forget(string path)
        {
            var key = Path.GetFullPath(path);

            lock (Sync)
            {
                if (!Cache.TryGetValue(key, out var cached)) return;

                Cache.Remove(key);
                ScriptAssemblyLoader.TryUnload(cached.Loaded);
            }
        }

        private sealed class Entry
        {
            public Entry(LoadedAssembly loaded, DateTime writeTime, long length)
            {
                Loaded = loaded;
                WriteTime = writeTime;
                Length = length;
            }

            public LoadedAssembly Loaded { get; }
            public DateTime WriteTime { get; }
            public long Length { get; }
        }
    }
}
