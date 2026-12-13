using System.Globalization;
using System.Runtime.Versioning;

namespace PhotoTools.Core.Platform;

/// <summary>
/// Moves files to the recycle bin (Windows) or the desktop trash (Linux, freedesktop.org trash spec), so a deleted file
/// can still be brought back.
/// </summary>
public static class Trash
{
    /// <param name="path">The file to move.</param>
    /// <param name="trashRoot">Linux only: the trash folder; default $XDG_DATA_HOME/Trash or ~/.local/share/Trash.</param>
    public static void MoveToTrash(string path, string? trashRoot = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (OperatingSystem.IsWindows() && trashRoot is null)
        {
            RecycleOnWindows(path);
            return;
        }

        trashRoot ??= DefaultTrashRoot();
        var files = Path.Combine(trashRoot, "files");
        var info = Path.Combine(trashRoot, "info");
        Directory.CreateDirectory(files);
        Directory.CreateDirectory(info);

        var name = Path.GetFileName(path);
        var target = name;
        for (var i = 2; File.Exists(Path.Combine(files, target)) || File.Exists(Path.Combine(info, target + ".trashinfo")); i++)
        {
            target = $"{Path.GetFileNameWithoutExtension(name)}.{i}{Path.GetExtension(name)}";
        }

        var full = Path.GetFullPath(path);
        var encoded = string.Join('/', full.Split('/').Select(Uri.EscapeDataString));
        File.WriteAllText(
            Path.Combine(info, target + ".trashinfo"),
            $"[Trash Info]\nPath={encoded}\nDeletionDate={DateTime.Now.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)}\n");
        File.Move(full, Path.Combine(files, target));
    }

    public static string DefaultTrashRoot()
    {
        var data = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (string.IsNullOrWhiteSpace(data))
        {
            data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        }

        return Path.Combine(data, "Trash");
    }

    [SupportedOSPlatform("windows")]
    private static void RecycleOnWindows(string path)
    {
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(
            path,
            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
    }
}
