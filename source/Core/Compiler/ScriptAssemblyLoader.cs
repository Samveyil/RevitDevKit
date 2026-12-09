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
        private static readonly List<IDisposable> Contexts = new List<IDisposable>();
        private static readonly object Sync = new object();

        // What DevKit loaded from bytes: the DLL it is a copy of, or an empty string for a compiled script.
        // An assembly loaded from bytes has no location, so the Assemblies tab asks here where it came from.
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
            var context = new UnloadableContext(name);
            lock (Sync) Contexts.Add(context);

            using (var pe = new MemoryStream(peBytes))
            using (var pdb = pdbBytes != null && pdbBytes.Length > 0 ? new MemoryStream(pdbBytes) : null)
            {
                return Remember(context.LoadFromStream(pe, pdb), null);
            }
#endif
        }

        // Loads from a shadow copy so the original DLL stays unlocked and can be rebuilt.
        // .NET Framework (Revit 2024 and older) cannot unload it; .NET 8 uses a collectible context.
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
            lock (Sync) Contexts.Add(context);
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

        // Revit 2024 and older keep the first copy of a DLL found next to the one run: a run after it was rebuilt
        // says so. Nothing to tell from Revit 2025 on, where every load takes the siblings afresh.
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

            lock (Sync) Contexts.Remove(context);
            context.Dispose();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            return true;
#endif
        }

#if NETFRAMEWORK
        private static Assembly LoadBytes(string path)
        {
            var bytes = File.ReadAllBytes(path);
            var pdbPath = Path.ChangeExtension(path, ".pdb");
            return File.Exists(pdbPath)
                ? Assembly.Load(bytes, File.ReadAllBytes(pdbPath))
                : Assembly.Load(bytes);
        }

        // The folder a DLL was loaded from, and the copy of it in the temp folder that DevKit loads from.
        private sealed class SiblingFolder(string originalDir, string shadowDir)
        {
            public string OriginalDir { get; } = originalDir;
            public string ShadowDir { get; } = shadowDir;

            // What was loaded from this copy, by assembly name: asked again, the same one is given.
            public Dictionary<string, Assembly> Loaded { get; } = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
        }

        // A DLL loaded from bytes has no folder, so .NET cannot find the DLLs next to it: another project of the
        // solution, a NuGet package. They are looked for in the copy of its folder and loaded from bytes as well. Asked
        // last: Revit's folder, DevKit's copies (App's handler) and other add-ins come first, as before. Only a DLL
        // Add-in Explorer loaded, or one of its siblings, is answered.
        // .NET Framework asks for a name and version only once: a sibling rebuilt with the same version is not asked
        // for again, and the first copy stays until Revit restarts. A run after such a rebuild says so instead of
        // running the old code unseen. A new version is another assembly to .NET, asked for and loaded afresh.
        private static class Siblings
        {
            private static readonly ConditionalWeakTable<Assembly, SiblingFolder> Folders = new ConditionalWeakTable<Assembly, SiblingFolder>();

            // The siblings loaded so far: the DLL each came from and how it was then.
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

                    var name = new AssemblyName(args.Name).Name;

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

            // Before every run: the DLL run may be the cached one, rebuilt siblings or not.
            public static void WarnAboutRebuilt()
            {
                lock (Sync)
                {
                    foreach (var name in Taken.Keys.ToList())
                    {
                        var taken = Taken[name];
                        var file = new FileInfo(taken.Path);
                        if (!file.Exists || taken.Matches(file)) continue;

                        // Told once for each build; the version stays the loaded copy's until a new version is loaded.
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

                // The version of the copy loaded, not of later builds: a rebuild with it keeps the loaded copy.
                public Version Version { get; set; } = VersionOf(file.FullName);

                public bool Matches(FileInfo other) => other.LastWriteTimeUtc == _writeTime && other.Length == _length;
            }
        }
#endif

        private static void CopyWithSiblings(string sourceDir, string targetDir)
        {
            if (sourceDir.IsNullOrEmpty() || !Directory.Exists(sourceDir))
                return;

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
        private sealed class UnloadableContext : AssemblyLoadContext, IDisposable
        {
            private readonly AssemblyDependencyResolver _resolver;

            public UnloadableContext(string name, string probeDir = null)
                : base("RDK_" + name, isCollectible: true)
            {
                if (probeDir != null)
                {
                    var main = Path.Combine(probeDir, name + ".dll");
                    if (File.Exists(main)) _resolver = new AssemblyDependencyResolver(main);
                }
            }

            protected override Assembly Load(AssemblyName assemblyName)
            {
                if (_resolver == null) return null;

                var path = _resolver.ResolveAssemblyToPath(assemblyName);
                return path == null ? null : LoadFromAssemblyPath(path);
            }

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

    // Reloads a DLL only when the file on disk changed. On .NET Framework assemblies cannot be
    // unloaded, so reusing an unchanged one avoids leaking a copy into memory on every run.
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
