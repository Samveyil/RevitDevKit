using System.Text.Json;

namespace Installer;

public static class ManifestReader
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static Manifest ReadManifest(this FileInfo file)
    {
        if (!file.Exists)
        {
            throw new FileNotFoundException("The installer manifest was not found", file.FullName);
        }

        using var stream = file.OpenRead();
        var manifest = JsonSerializer.Deserialize<Manifest>(stream, SerializerOptions);
        if (manifest is null)
        {
            throw new InvalidDataException($"The installer manifest holds no content: {file.FullName}");
        }

        return manifest;
    }
}
