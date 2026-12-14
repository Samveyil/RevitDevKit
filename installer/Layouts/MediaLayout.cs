using System.Xml.Linq;

namespace Installer.Layouts;

// One cabinet per role. Windows Installer copies cabinets in order, so manifest role order is install order.
public sealed class MediaLayout
{
    private readonly string[] _cabinets;
    private readonly string[] _roles;

    public MediaLayout(IReadOnlyList<Manifest.AddinContent> content)
    {
        _roles =
        [
            .. content
                .SelectMany(addin => addin.Files)
                .Select(fileSet => fileSet.Role)
                .Distinct(StringComparer.OrdinalIgnoreCase)
        ];

        _cabinets = [.. _roles.Select(role => $"{role}.cab")];
    }

    public int ResolveDiskId(string role)
    {
        var index = Array.FindIndex(_roles, candidate => string.Equals(candidate, role, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            throw new InvalidDataException($"The file set role belongs to no cabinet: {role}");
        }

        return index + 1;
    }

    // WixSharp models a single medium only, so the rest are written into the source.
    public void WriteToWixSource(XDocument document)
    {
        var package = document.Descendants().FirstOrDefault(element => element.Name.LocalName == "Package");
        if (package is null)
        {
            throw new InvalidDataException("The generated WiX source holds no package");
        }

        var wixNamespace = package.Name.Namespace;
        var generatedMedia = package.Elements(wixNamespace + "Media").ToList();
        var replacement = _cabinets
            .Select((cabinet, index) => new XElement(wixNamespace + "Media",
                new XAttribute("Id", index + 1),
                new XAttribute("Cabinet", cabinet),
                new XAttribute("EmbedCab", "yes")))
            .ToList();

        var anchor = generatedMedia.LastOrDefault() ?? package.Elements(wixNamespace + "SummaryInformation").LastOrDefault();
        if (anchor is null)
        {
            package.AddFirst(replacement);
        }
        else
        {
            anchor.AddAfterSelf(replacement);
        }

        foreach (var element in generatedMedia)
        {
            element.Remove();
        }
    }
}
