using System.Globalization;
using ExifOffsetTool.Core.Model;

namespace ExifOffsetTool.App.ViewModels;

/// <summary>Immutable, pre-formatted row for the Files grid (cheap to virtualize for 10k+ rows).</summary>
public sealed class FileRowViewModel
{
    public FileRowViewModel(PlannedFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        File = file.RelativePath;
        Taken = file.CaptureTime?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? string.Empty;
        ExistingOffset = file.ExistingOffset ?? string.Empty;
        Zone = file.Zone?.Display ?? string.Empty;
        NewOffset = file.NewOffsetText ?? string.Empty;
        Status = file.StatusText;
        IsSkipped = file.IsSkipped;
    }

    public string File { get; }

    public string Taken { get; }

    public string ExistingOffset { get; }

    public string Zone { get; }

    public string NewOffset { get; }

    public string Status { get; }

    public bool IsSkipped { get; }
}
