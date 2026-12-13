using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Localization;

namespace PhotoTools.Core.Backups;

/// <summary>An ExifTool backup ("IMG_1.JPG_original") and the file it belongs to.</summary>
public sealed record BackupFile(string BackupPath, string OriginalPath, bool OriginalExists, long Size, DateTime LastWriteUtc);

/// <summary>Finds and handles ExifTool's _original backups.</summary>
public static class BackupFinder
{
    public const string Suffix = "_original";

    /// <summary>All backups in the folder (and its subfolders), sorted by path. Unreadable folders are skipped.</summary>
    public static IReadOnlyList<BackupFile> Find(string folder, bool includeSubfolders, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = includeSubfolders,
            IgnoreInaccessible = true,
            MatchCasing = MatchCasing.CaseInsensitive,
            AttributesToSkip = FileAttributes.System,
        };
        var result = new List<BackupFile>();
        if (!Directory.Exists(folder))
        {
            return result;
        }

        foreach (var path in Directory.EnumerateFiles(folder, "*" + Suffix, options))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var original = path[..^Suffix.Length];
            if (Path.GetFileName(original).Length == 0)
            {
                continue;
            }

            var info = new FileInfo(path);
            result.Add(new BackupFile(path, original, File.Exists(original), info.Length, info.LastWriteTimeUtc));
        }

        result.Sort((a, b) => string.Compare(a.BackupPath, b.BackupPath, StringComparison.OrdinalIgnoreCase));
        return result;
    }

    /// <summary>
    /// Puts the backups back: ExifTool replaces each file with its _original copy and removes the copy
    /// ("-restore_original"). This undoes every change written since the backup was made.
    /// </summary>
    public static ExifToolCommand BuildRestore(IReadOnlyList<string> originalPaths)
    {
        ExifToolArgument[] arguments =
        [
            ExifToolArgs.CharsetFilenameUtf8,
            new("-restore_original", CoreStrings.BackupArgRestore),
        ];
        return new ExifToolCommand(Text.Format(CoreStrings.BackupRestoreTitle, originalPaths.Count), arguments, originalPaths);
    }
}
