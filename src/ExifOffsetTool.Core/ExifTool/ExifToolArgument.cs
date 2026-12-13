namespace ExifOffsetTool.Core.ExifTool;

/// <summary>
/// One logical ExifTool argument (an option and its value, if any) with a human-readable explanation.
/// Each token becomes one line in the argfile.
/// </summary>
public sealed record ExifToolArgument(IReadOnlyList<string> Tokens, string Explanation)
{
    public ExifToolArgument(string token, string explanation)
        : this([token], explanation)
    {
    }

    /// <summary>The argument as it would be typed on a command line, e.g. "-charset filename=utf8".</summary>
    public string Display => string.Join(' ', Tokens);
}
