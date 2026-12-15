using PhotoTools.App.Localization;
using PhotoTools.Core.Model;

namespace PhotoTools.App.ViewModels;

/// <summary>How a row of the time zone table is shown.</summary>
public enum RowState
{
    /// <summary>Gets the zone on save.</summary>
    WillWrite,

    /// <summary>Has a zone already (never changed).</summary>
    Done,

    /// <summary>Skipped for a reason the user should see (no date, ambiguous hour, read error...).</summary>
    Problem,
}

/// <summary>One file of the time zone table.</summary>
public sealed class FileRowViewModel
{
    public FileRowViewModel(PlannedFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        FullPath = file.FullPath;
        File = file.RelativePath;
        IsVideo = file.IsVideo;
        Taken = file.CaptureTime?.ToDateTimeUnspecified().ToString("g", Loc.Instance.Culture) ?? "—";
        ExistingOffset = file.ExistingOffset ?? "—";
        NewOffset = file.NewOffsetText ?? string.Empty;
        State = file.Status switch
        {
            PlanStatus.WillWrite => RowState.WillWrite,
            PlanStatus.HasOffset => RowState.Done,
            _ => RowState.Problem,
        };
        Status = State switch
        {
            RowState.WillWrite => Loc.Format("TzRowWillWrite", NewOffset),
            RowState.Done => Loc.Instance["TzRowDone"],
            _ => file.StatusText,
        };
    }

    public string FullPath { get; }

    public string File { get; }

    public bool IsVideo { get; }

    public string Kind => IsVideo ? "▶" : string.Empty;

    public string Taken { get; }

    public string ExistingOffset { get; }

    public string NewOffset { get; }

    public string Status { get; }

    public RowState State { get; }

    public bool IsWillWrite => State == RowState.WillWrite;

    public bool IsDone => State == RowState.Done;

    public bool IsProblem => State == RowState.Problem;

    public bool IsSkipped => State != RowState.WillWrite;
}
