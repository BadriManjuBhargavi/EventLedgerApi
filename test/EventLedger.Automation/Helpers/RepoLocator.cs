namespace EventLedger.Automation.Helpers;

/// <summary>Locates files relative to the repository root (walks up from the test binary directory).</summary>
public static class RepoLocator
{
    public static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "docker-compose.yml")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        return AppContext.BaseDirectory;
    }

    public static string FindFile(string relativeOrAbsolute)
    {
        var path = Path.IsPathRooted(relativeOrAbsolute) ? relativeOrAbsolute : Path.Combine(Root, relativeOrAbsolute);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Could not find '{relativeOrAbsolute}' (looked in '{path}').");
        }
        return path;
    }

    /// <summary>Resolves a possibly relative path against the repository root without requiring it to exist.</summary>
    public static string Resolve(string relativeOrAbsolute) =>
        Path.IsPathRooted(relativeOrAbsolute) ? relativeOrAbsolute : Path.Combine(Root, relativeOrAbsolute);
}
