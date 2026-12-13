namespace PhotoTools.Core.Tests;

/// <summary>Locates source files of the repository from the test output directory.</summary>
internal static class RepoFiles
{
    public static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PhotoTools.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Repository root (PhotoTools.slnx) not found above " + AppContext.BaseDirectory);
    }

    public static string Src(params string[] parts)
    {
        return Path.Combine([Root, "src", .. parts]);
    }
}
