namespace Installer;

public sealed record Manifest
{
    public required string ProductName { get; init; }

    // Windows Installer compares only major.minor.build.
    public required Version ProductVersion { get; init; }

    // Same value: upgrades in place. New value: installs side by side.
    public required Guid UpgradeCode { get; init; }

    // Goes into the package file name.
    public required string ReleaseVersion { get; init; }

    public required string OutputDirectory { get; init; }

    public required IReadOnlyList<AddinContent> Content { get; init; }

    public sealed record AddinContent
    {
        // Four-digit Revit year.
        public required int RevitVersion { get; init; }

        // Installed in the order their roles first appear.
        public required IReadOnlyList<FileSet> Files { get; init; }
    }

    public sealed record FileSet
    {
        // Roles install in declaration order. Files an app picks up at runtime go in a later role than what they depend on.
        public required string Role { get; init; }

        // Relative to the manifest. A directory installs with all subfolders.
        public required string Source { get; init; }

        // Relative to the Revit version folder.
        public string TargetPath { get; init; } = string.Empty;
    }
}
