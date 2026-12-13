namespace PhotoTools.Core.Thumbnails;

/// <summary>Finds an executable on the PATH (used for the optional ffmpeg; nothing is bundled).</summary>
public static class ExecutableLocator
{
    public static string? Find(string name, string? pathVariable = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var path = pathVariable ?? Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        string[] candidates = OperatingSystem.IsWindows() && !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? [name + ".exe", name] : [name];
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (var candidate in candidates)
            {
                try
                {
                    var full = Path.Combine(directory.Trim('"'), candidate);
                    if (File.Exists(full))
                    {
                        return full;
                    }
                }
                catch (ArgumentException) { }
            }
        }

        return null;
    }
}
