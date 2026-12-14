using BIMPlugins.ExtStorage.Extensions;
using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace RevitDevKit.Core.Addins
{
    // Reports go to a temp text file shown in Explorer, easier to attach to an issue than the clipboard.
    public static class ReportFiles
    {
        // Tests point it at their own folder.
        public static string Folder { get; set; } = Path.Combine(Path.GetTempPath(), "RevitDevKit", "Reports");
        public static Action<string> Reveal { get; set; } = RevealInExplorer;

        public static string Save(string name, string text)
        {
            Directory.CreateDirectory(Folder);
            var version = AddinManifests.RevitVersion.IsNullOrEmpty() ? string.Empty : "-Revit" + AddinManifests.RevitVersion;
            var path = Path.Combine(Folder, name + version + "-" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + ".txt");
            File.WriteAllText(path, text, new UTF8Encoding(true));
            Reveal(path);
            return path;
        }

        public static void RevealInExplorer(string path)
        {
            if (!File.Exists(path)) return;
            Process.Start("explorer.exe", "/select,\"" + path + "\"");
        }
    }
}
