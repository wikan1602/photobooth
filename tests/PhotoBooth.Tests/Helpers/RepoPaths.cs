namespace PhotoBooth.Tests.Helpers;

/// <summary>Finds files and folders of the repository from the test output directory.</summary>
public static class RepoPaths
{
    public static string FindFile(params string[] segments) => Find(segments, File.Exists);

    public static string FindDirectory(params string[] segments) => Find(segments, Directory.Exists);

    public static string Templates => FindDirectory("templates");

    private static string Find(string[] segments, Func<string, bool> exists)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine([dir.FullName, .. segments]);
            if (exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not find {Path.Combine(segments)} above {AppContext.BaseDirectory}");
    }
}
