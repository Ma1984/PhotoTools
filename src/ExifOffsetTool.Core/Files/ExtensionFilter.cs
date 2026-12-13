namespace ExifOffsetTool.Core.Files;

/// <summary>Case-insensitive file extension filter built from a list such as "orf,jpg,jpeg,dng".</summary>
public sealed class ExtensionFilter
{
    public const string DefaultExtensions = "orf,jpg,jpeg,dng";

    private readonly HashSet<string> _extensions;

    public ExtensionFilter(string extensions)
    {
        _extensions = new HashSet<string>(Parse(extensions), StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyCollection<string> Extensions => _extensions;

    /// <summary>Splits on commas, semicolons and whitespace; strips leading dots and "*.".</summary>
    public static IEnumerable<string> Parse(string? extensions)
    {
        if (string.IsNullOrWhiteSpace(extensions))
        {
            yield break;
        }

        foreach (var part in extensions.Split([',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var ext = part.TrimStart('*').TrimStart('.');
            if (ext.Length > 0)
            {
                yield return ext;
            }
        }
    }

    public bool Matches(string path)
    {
        var ext = Path.GetExtension(path);
        return ext.Length > 1 && _extensions.Contains(ext[1..]);
    }
}
