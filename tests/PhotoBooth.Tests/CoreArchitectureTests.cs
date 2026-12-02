using System.Xml.Linq;
using PhotoBooth.Core.Session;

namespace PhotoBooth.Tests;

/// <summary>Guards the rule that Core has no UI, imaging, database, or hardware dependencies.</summary>
public class CoreArchitectureTests
{
    private static readonly string[] ForbiddenPrefixes =
    [
        "PresentationFramework", "PresentationCore", "WindowsBase", "System.Windows", "System.Xaml",
        "System.Printing", "ReachFramework", "System.Drawing",
        "OpenCvSharp", "SkiaSharp", "Microsoft.EntityFrameworkCore", "Microsoft.Data.Sqlite", "Serilog",
        "CommunityToolkit",
    ];

    [Fact]
    public void Core_assembly_references_no_ui_or_hardware_assemblies()
    {
        var references = typeof(SessionController).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();

        Assert.DoesNotContain(references, name => ForbiddenPrefixes.Any(p => name.StartsWith(p, StringComparison.Ordinal)));
    }

    [Fact]
    public void Core_project_file_only_allows_logging_abstractions_and_no_project_references()
    {
        var csproj = FindRepoFile("src", "PhotoBooth.Core", "PhotoBooth.Core.csproj");
        var doc = XDocument.Load(csproj);

        var packages = doc.Descendants("PackageReference").Select(e => (string?)e.Attribute("Include")).ToList();
        var projects = doc.Descendants("ProjectReference").ToList();

        Assert.Equal(["Microsoft.Extensions.Logging.Abstractions"], packages);
        Assert.Empty(projects);
        Assert.StartsWith("net8.0", doc.Descendants("TargetFramework").Single().Value);
        Assert.DoesNotContain("windows", doc.Descendants("TargetFramework").Single().Value);
    }

    private static string FindRepoFile(params string[] segments)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine([dir.FullName, .. segments]);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not find {Path.Combine(segments)} above {AppContext.BaseDirectory}");
    }
}
