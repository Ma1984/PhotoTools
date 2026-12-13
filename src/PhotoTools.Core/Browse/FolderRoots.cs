using PhotoTools.Core.Files;

namespace PhotoTools.Core.Browse;

/// <summary>What a top-level entry of the folder tree is.</summary>
public enum FolderRootKind
{
    Favorite,
    UserFolder,
    Drive,
}

/// <summary>A top-level entry of the folder tree.</summary>
public sealed record FolderRoot(string Path, string Name, FolderRootKind Kind);

/// <summary>
/// The top of the folder tree, like the file manager: pinned favorites first, then the user's folders (Pictures, Videos,
/// OneDrive, Desktop, home) and the drives. A root folder no longer has to be chosen.
/// </summary>
public static class FolderRoots
{
    /// <summary>Favorites (in the given order, missing folders left out), user folders and drives.</summary>
    /// <param name="favorites">Pinned folders from the settings.</param>
    /// <param name="directoryExists">Injectable for tests.</param>
    /// <param name="drives">Injectable for tests; default: the ready drives of this machine.</param>
    public static IReadOnlyList<FolderRoot> Build(
        IEnumerable<string> favorites,
        Func<string, bool>? directoryExists = null,
        IEnumerable<string>? drives = null)
    {
        ArgumentNullException.ThrowIfNull(favorites);
        directoryExists ??= Directory.Exists;
        var seen = new HashSet<string>(PathUtil.Comparer);
        var roots = new List<FolderRoot>();

        void Add(string? path, string? name, FolderRootKind kind)
        {
            if (string.IsNullOrWhiteSpace(path) || !directoryExists(path))
            {
                return;
            }

            var normalized = PathUtil.Normalize(path);
            // A favorite may also be a user folder; it is listed once, as a favorite. Drives are always listed.
            if (kind != FolderRootKind.Drive && !seen.Add(normalized))
            {
                return;
            }

            roots.Add(new FolderRoot(normalized, name ?? DisplayName(normalized), kind));
        }

        foreach (var favorite in favorites)
        {
            Add(favorite, null, FolderRootKind.Favorite);
        }

        foreach (var (path, name) in UserFolders())
        {
            Add(path, name, FolderRootKind.UserFolder);
        }

        foreach (var drive in drives ?? ReadyDrives())
        {
            Add(drive, drive, FolderRootKind.Drive);
        }

        return roots;
    }

    /// <summary>The last path component, or the path itself for a drive root.</summary>
    public static string DisplayName(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        return string.IsNullOrEmpty(name) ? path : name;
    }

    private static IEnumerable<(string? Path, string? Name)> UserFolders()
    {
        yield return (Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), null);
        yield return (Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), null);
        if (OperatingSystem.IsWindows())
        {
            yield return (Environment.GetEnvironmentVariable("OneDrive"), "OneDrive");
            yield return (Environment.GetEnvironmentVariable("OneDriveCommercial"), null);
        }

        yield return (Environment.GetFolderPath(Environment.SpecialFolder.Desktop), null);
        yield return (Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), null);
    }

    private static IEnumerable<string> ReadyDrives()
    {
        DriveInfo[] drives;
        try
        {
            drives = DriveInfo.GetDrives();
        }
        catch (IOException) { yield break; }
        catch (UnauthorizedAccessException) { yield break; }

        foreach (var drive in drives)
        {
            bool include;
            try
            {
                include = drive.IsReady && (OperatingSystem.IsWindows()
                    ? drive.DriveType is DriveType.Fixed or DriveType.Removable or DriveType.Network or DriveType.CDRom
                    : IsUserMount(drive.Name));
            }
            catch (IOException) { include = false; }
            catch (UnauthorizedAccessException) { include = false; }

            if (include)
            {
                yield return drive.Name;
            }
        }
    }

    /// <summary>On Linux only "/" and removable/user mounts are interesting, not /proc, /sys, /run, snaps…</summary>
    private static bool IsUserMount(string mount)
    {
        return mount == "/"
            || mount.StartsWith("/media/", StringComparison.Ordinal)
            || mount.StartsWith("/mnt/", StringComparison.Ordinal)
            || mount.StartsWith("/run/media/", StringComparison.Ordinal);
    }
}
