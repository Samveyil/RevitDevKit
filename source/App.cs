using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BIMPlugins.UI;
using RevitDevKit.Commands;
using RevitDevKit.Core;
using RevitDevKit.Core.Addins;
using RevitDevKit.Core.Compiler;
using RevitDevKit.Core.Output;
using RevitDevKit.Core.Ribbon;
using RevitDevKit.Core.Running;
using RevitDevKit.Core.Show;
using RevitDevKit.Localization;
using System;
using System.IO;
using System.Reflection;

namespace RevitDevKit
{
    public class App : IExternalApplication
    {
        internal const string PanelName = "DevKit";

        public static string PluginDirectory
        {
            get { return Path.GetDirectoryName(typeof(App).Assembly.Location); }
        }

        public static string DataDirectory
        {
            get
            {
                var dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "RevitDevKit"
                );
                
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public Result OnStartup(UIControlledApplication application)
        {
            try
            {
                // Must go before ours: fresh builds resolve their own dependencies.
                RibbonPreview.Initialize(application);
                AppDomain.CurrentDomain.AssemblyResolve += ResolveFromPluginFolder;
                ResolverOrder.PutDevKitFirst();

                ConsoleOutput.Install();

                // Revit's language first, so settings.json errors show in it.
                var revitIsRussian = application.ControlledApplication.Language == Autodesk.Revit.ApplicationServices.LanguageType.Russian;
                Language.Apply(revitIsRussian, Language.Auto);
                DevKitSettings.Load();
                Language.Apply(revitIsRussian, DevKitSettings.LanguageSetting);
#if !NETFRAMEWORK
                TraceShow.HookDebug();
#endif
                UI.Shared.DevKitTheme.Initialize(application);

                RevitTaskRunner.Initialize();
                ShownGeometryServer.Register();
                LocateAddinFolders(application);

                BuildRibbon(application);
                RegisterConsolePane(application);

                ConsoleOutput.System(string.Format(RibbonStrings.Loaded, application.ControlledApplication.VersionNumber));
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                TaskDialog.Show("DevKit", RibbonStrings.LoadFailed + "\n\n" + ex);
                return Result.Failed;
            }
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            UI.ScriptEditor.ScriptEditorWindow.CloseIfOpen();
            UI.DllRunner.AssemblyRunnerWindow.CloseIfOpen();
            RibbonPreview.Shutdown();
            ShownGeometryServer.Unregister();
            ConsoleOutput.Uninstall();
            UI.Shared.DevKitTheme.Shutdown(application);
            AppDomain.CurrentDomain.AssemblyResolve -= ResolveFromPluginFolder;
            return Result.Succeeded;
        }

        private static void BuildRibbon(UIControlledApplication application)
        {
            var panel = application.CreateOrSelectPanel(PanelName);

            // BIMPlugins.UI swaps to the _dark images on a dark ribbon.
            var pullBtn = panel.CreatePulldownButton(PanelName)
                .SetLargeImage("DevKit_32_light.png")
                .SetImage("DevKit_16_light.png")
                .SetToolTip(RibbonStrings.PanelToolTip)
                .SetLongDescription(RibbonStrings.PanelDescription);

            // Button names stay English, tooltips are localized.
            pullBtn.CreatePushButton<OpenScriptEditorCmd>("Script Editor")
                .SetToolTip(RibbonStrings.ScriptEditorToolTip)
                .SetLongDescription(RibbonStrings.ScriptEditorDescription);

            // The internal name comes from the command class, so renaming the text keeps users' shortcuts.
            pullBtn.CreatePushButton<OpenAssemblyRunnerCmd, AlwaysAvailable>("Add-in Explorer")
                .SetToolTip(RibbonStrings.ExplorerToolTip)
                .SetLongDescription(RibbonStrings.ExplorerDescription);

            pullBtn.CreatePushButton<ExecutePendingCmd, AlwaysAvailable>("Repeat Last")
                .SetToolTip(RibbonStrings.RepeatToolTip)
                .SetLongDescription(RibbonStrings.RepeatDescription);

            pullBtn.CreatePushButton<DebugLastCmd, AlwaysAvailable>("Repeat Last: Debug")
                .SetToolTip(RibbonStrings.DebugToolTip)
                .SetLongDescription(RibbonStrings.DebugDescription);

            pullBtn.AddSeparator();

            pullBtn.CreatePushButton<ShowConsolePaneCmd>("Console")
                .SetToolTip(RibbonStrings.ConsoleToolTip)
                .SetLongDescription(RibbonStrings.ConsoleDescription);
        }

        private static void LocateAddinFolders(UIControlledApplication application)
        {
            var revit = application.ControlledApplication;
            try
            {
                AddinManifests.Locate(revit.CurrentUserAddinsLocation, revit.AllUsersAddinsLocation, revit.VersionNumber);
            }
            catch (Exception ex)
            {
                ConsoleOutput.Debug(string.Format(RibbonStrings.AddinFoldersFailed, ex.Message));
                AddinManifests.Locate(null, null, revit.VersionNumber);
            }
        }

        private static void RegisterConsolePane(UIControlledApplication application)
        {
            try
            {
                UI.Console.ConsolePane.Register(application);
            }
            catch (Exception ex)
            {
                ConsoleOutput.Exception(ex, RibbonStrings.ConsolePaneRegisterFailed);
            }
        }

        // Our copy if the loader can't find one, but never an older one (MissingMethodException later).
        private static Assembly ResolveFromPluginFolder(object sender, ResolveEventArgs args)
        {
            try
            {
                var requester = RequesterOf(args.RequestingAssembly);
                var requested = new AssemblyName(args.Name);
                if (requester == Requester.Foreign && !IsXamlLibrary(requested, args.RequestingAssembly)) return null;

                var candidate = Path.Combine(PluginDirectory ?? ".", requested.Name + ".dll");

                if (!File.Exists(candidate)) return null;

                var found = AssemblyName.GetAssemblyName(candidate);

                if (requested.Version != null && found.Version != null && found.Version < requested.Version)
                {
                    if (requester == Requester.DevKit)
                        ConsoleOutput.Error(string.Format(RibbonStrings.OlderAssembly, requested.Name, found.Version, requested.Version));
                    return null;
                }

                return Assembly.LoadFrom(candidate);
            }
            catch
            {
                return null;
            }
        }

        // On .NET 8 WPF itself asks for libraries used in our XAML
        private static bool IsXamlLibrary(AssemblyName requested, Assembly requester) =>
            requester == typeof(System.Windows.Window).Assembly &&
            requested.Name.StartsWith("BIMPlugins.", StringComparison.Ordinal);

        private enum Requester
        {
            DevKit,

            // Also DLLs Add-in Explorer loaded from bytes.
            Unknown,

            Foreign
        }

        private static Requester RequesterOf(Assembly assembly)
        {
            if (assembly == null || assembly.IsDynamic) return Requester.Unknown;

            if (ScriptAssemblyLoader.TryGetOrigin(assembly, out var origin))
                return string.IsNullOrEmpty(origin) ? Requester.DevKit : Requester.Unknown;

            var location = assembly.Location;
            if (string.IsNullOrEmpty(location)) return Requester.Unknown;

            return string.Equals(Path.GetDirectoryName(location), PluginDirectory, StringComparison.OrdinalIgnoreCase)
                ? Requester.DevKit
                : Requester.Foreign;
        }
    }

    public class AlwaysAvailable : IExternalCommandAvailability
    {
        public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories) => applicationData != null;
    }
}
