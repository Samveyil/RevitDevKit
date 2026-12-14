using WixSharp;
using File = WixSharp.File;

namespace Installer.Layouts;

public static class FeatureLayout
{
    private const string AddinsRoot = @"%AppDataFolder%\Autodesk\Revit\Addins";

    public static Dir[] CreateFeatureLayout(this IReadOnlyList<Manifest.AddinContent> content, DirectoryInfo contentRoot, MediaLayout installOrder)
    {
        var versionDirectories = content
            .Select(addin => CreateVersionDirectory(addin, contentRoot, installOrder))
            .Cast<WixEntity>()
            .ToArray();

        return [new Dir(AddinsRoot, versionDirectories)];
    }

    // Checked by default when RevitSearch finds that Revit.
    private static Dir CreateVersionDirectory(Manifest.AddinContent addin, DirectoryInfo contentRoot, MediaLayout installOrder)
    {
        var revitVersion = addin.RevitVersion.ToString();
        var feature = new Feature($"Revit {revitVersion}", $"Install add-in for Revit {revitVersion}", false)
        {
            Id = $"R{revitVersion}",
            Condition = new FeatureCondition(RevitSearch.PropertyName(addin.RevitVersion), 1)
        };

        var fileSets = addin.Files
            .Select(fileSet => CreateFiles(fileSet, feature, contentRoot, installOrder))
            .ToArray();

        return new Dir(feature, revitVersion, fileSets);
    }

    private static WixEntity CreateFiles(Manifest.FileSet fileSet, Feature feature, DirectoryInfo contentRoot, MediaLayout installOrder)
    {
        var source = Path.GetFullPath(Path.Combine(contentRoot.FullName, fileSet.Source));
        var diskId = $"DiskId={installOrder.ResolveDiskId(fileSet.Role)}";

        WixEntity files;
        if (Directory.Exists(source))
        {
            files = new Files(feature, Path.Combine(source, "*.*")) { OnProcess = file => file.AttributesDefinition = diskId };
        }
        else if (System.IO.File.Exists(source))
        {
            files = new File(feature, source) { AttributesDefinition = diskId };
        }
        else
        {
            throw new FileNotFoundException($"The {fileSet.Role} file set points to a missing source", source);
        }

        return fileSet.TargetPath.Length == 0 ? files : new Dir(feature, fileSet.TargetPath, files);
    }
}
