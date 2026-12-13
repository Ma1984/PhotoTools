namespace PhotoTools.Core.Address;

/// <summary>
/// The IPTC location fields Lightroom Classic shows (Sublocation, City, State/Province, Country, ISO country code),
/// written as XMP: Iptc4xmpCore:Location, photoshop:City, photoshop:State, photoshop:Country, Iptc4xmpCore:CountryCode.
/// </summary>
public sealed record AddressInfo(string? Location, string? City, string? State, string? Country, string? CountryCode)
{
    public static AddressInfo Empty { get; } = new(null, null, null, null, null);

    public bool IsEmpty => Fields.All(f => string.IsNullOrWhiteSpace(f.Value));

    /// <summary>The fields with their XMP tag names, in Lightroom's order.</summary>
    public IReadOnlyList<(string Tag, string? Value)> Fields =>
    [
        ("XMP-iptcCore:Location", Location),
        ("XMP-photoshop:City", City),
        ("XMP-photoshop:State", State),
        ("XMP-photoshop:Country", Country),
        ("XMP-iptcCore:CountryCode", CountryCode),
    ];

    /// <summary>"Hradčany, Praha, Hlavní město Praha, Česko".</summary>
    public string Display => string.Join(", ", new[] { Location, City, State, Country }.Where(v => !string.IsNullOrWhiteSpace(v)));

    /// <summary>
    /// The address to write: each field from <paramref name="found"/>, except that with <paramref name="onlyEmpty"/>
    /// a field that already has a value keeps it.
    /// </summary>
    public AddressInfo Merge(AddressInfo found, bool onlyEmpty)
    {
        ArgumentNullException.ThrowIfNull(found);
        string? Pick(string? current, string? next)
        {
            return onlyEmpty && !string.IsNullOrWhiteSpace(current) ? current : next ?? current;
        }

        return new AddressInfo(Pick(Location, found.Location), Pick(City, found.City), Pick(State, found.State), Pick(Country, found.Country), Pick(CountryCode, found.CountryCode));
    }
}
