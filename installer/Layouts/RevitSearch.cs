using System.Xml.Linq;

namespace Installer.Layouts;

// Looks in the default Revit folder only; a Revit installed elsewhere has to be checked by hand.
public sealed class RevitSearch(IReadOnlyList<Manifest.AddinContent> content)
{
    public static string PropertyName(int revitVersion) => $"REVIT{revitVersion}";

    public void WriteToWixSource(XDocument document)
    {
        var package = document.Descendants().FirstOrDefault(element => element.Name.LocalName == "Package");
        if (package is null)
        {
            throw new InvalidDataException("The generated WiX source holds no package");
        }

        var wixNamespace = package.Name.Namespace;
        foreach (var revitVersion in content.Select(addin => addin.RevitVersion).Distinct())
        {
            package.Add(new XElement(wixNamespace + "Property",
                new XAttribute("Id", PropertyName(revitVersion)),
                new XElement(wixNamespace + "DirectorySearch",
                    new XAttribute("Id", $"RevitFolder{revitVersion}"),
                    new XAttribute("Path", $@"[ProgramFiles64Folder]Autodesk\Revit {revitVersion}"),
                    new XAttribute("Depth", 0),
                    new XElement(wixNamespace + "FileSearch",
                        new XAttribute("Id", $"RevitExe{revitVersion}"),
                        new XAttribute("Name", "Revit.exe")))));
        }
    }
}
