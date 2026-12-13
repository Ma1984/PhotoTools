using System.Globalization;
using PhotoTools.Core.Metadata;

namespace PhotoTools.Core.Library;

/// <summary>Position part of a smart filter.</summary>
public enum PositionFilter
{
    Any,
    With,
    Without,
}

/// <summary>
/// The filmstrip's smart filter. Every part that is set must match; an empty filter lets everything through.
/// </summary>
public sealed record PhotoFilter
{
    public static PhotoFilter None { get; } = new();

    /// <summary>0: any rating; 1–5: at least that many stars (rejected never matches).</summary>
    public int MinRating { get; init; }

    /// <summary>Null: any label; <see cref="ColorLabel.None"/>: files without a label.</summary>
    public ColorLabel? Label { get; init; }

    /// <summary>Part of a keyword or of its hierarchy path; case and accents ignored ("praha" finds "Místa|Praha").</summary>
    public string Keyword { get; init; } = string.Empty;

    public PositionFilter Position { get; init; }

    /// <summary>Exact camera name as <see cref="PhotoFacts.Camera"/> gives it; empty: any.</summary>
    public string Camera { get; init; } = string.Empty;

    /// <summary>Exact lens name; empty: any.</summary>
    public string Lens { get; init; } = string.Empty;

    public bool IsActive => MinRating > 0 || Label is not null || Keyword.Trim().Length > 0 || Position != PositionFilter.Any
        || Camera.Length > 0 || Lens.Length > 0;

    public bool Matches(PhotoFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (MinRating > 0 && facts.Rating < MinRating)
        {
            return false;
        }

        if (Label is { } label && facts.Color != label)
        {
            return false;
        }

        if (Position == PositionFilter.With && !facts.HasPosition || Position == PositionFilter.Without && facts.HasPosition)
        {
            return false;
        }

        if (Camera.Length > 0 && !string.Equals(facts.Camera, Camera, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (Lens.Length > 0 && !string.Equals(facts.Lens, Lens, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var keyword = Keyword.Trim();
        return keyword.Length == 0 || facts.Keywords.Any(k => ContainsLoose(k, keyword));
    }

    /// <summary>Case- and accent-insensitive "contains".</summary>
    public static bool ContainsLoose(string text, string part)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(part);
        return CultureInfo.InvariantCulture.CompareInfo.IndexOf(text, part, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
    }
}
