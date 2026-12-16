using BIMPlugins.Nuke;
using Nuke.Common;
using Nuke.Common.ProjectModel;

public partial class Build : BIMPluginsBuild
{
    protected override int MajorVersion => 1;
    protected override int MinorVersion => 1;
    protected override int MaintenanceVersion => 1;


    [Solution("RevitDevKit.sln")]
    protected override Solution Solution { get; }

    [Parameter("Name of the project to build")]
    protected override string ProjectName { get; } = "RevitDevKit";

    public static int Main() => Execute<Build>(x => x.Compile);
}