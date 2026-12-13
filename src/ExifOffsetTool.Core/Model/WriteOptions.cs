namespace ExifOffsetTool.Core.Model;

/// <summary>Options that change the write command.</summary>
/// <param name="PreserveModificationTime">Pass -P (keep the file system modification date). Default on.</param>
/// <param name="OverwriteOriginal">Pass -overwrite_original (no _original backup). Default off.</param>
public sealed record WriteOptions(bool PreserveModificationTime = true, bool OverwriteOriginal = false);
