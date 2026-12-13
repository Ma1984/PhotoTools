namespace PhotoTools.Core.Metadata;

/// <summary>
/// A named set of author, copyright and contact values applied to photos with one click (Lightroom calls these metadata
/// presets). Empty values are not applied, so a template never clears what a photo already has.
/// </summary>
public sealed class MetadataTemplate
{
    public string Name { get; set; } = string.Empty;

    public string Creator { get; set; } = string.Empty;

    public string Rights { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public string Website { get; set; } = string.Empty;

    public string Phone { get; set; } = string.Empty;

    /// <summary>The fields a template can carry, in display order.</summary>
    public static IReadOnlyList<MetadataField> Fields { get; } =
        [MetadataField.Creator, MetadataField.Rights, MetadataField.Email, MetadataField.Website, MetadataField.Phone];

    /// <summary>The non-empty values, trimmed; "{year}" in the copyright becomes <paramref name="year"/>.</summary>
    public IReadOnlyDictionary<MetadataField, string> Values(int year)
    {
        var values = new Dictionary<MetadataField, string>();
        foreach (var field in Fields)
        {
            var value = MetadataValues.Normalize(field, Get(field).Replace("{year}", year.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase));
            if (value.Length > 0)
            {
                values[field] = value;
            }
        }

        return values;
    }

    public string Get(MetadataField field)
    {
        return field switch
        {
            MetadataField.Creator => Creator,
            MetadataField.Rights => Rights,
            MetadataField.Email => Email,
            MetadataField.Website => Website,
            MetadataField.Phone => Phone,
            _ => string.Empty,
        };
    }

    public MetadataTemplate Copy()
    {
        return (MetadataTemplate)MemberwiseClone();
    }

    public override string ToString()
    {
        return Name;
    }
}
