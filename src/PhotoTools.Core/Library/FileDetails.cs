using System.Net;
using System.Text.Json;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Localization;

namespace PhotoTools.Core.Library;

/// <summary>One tag of a file as ExifTool names it: group (EXIF, IFD0, XMP-dc …), tag name and the readable value.</summary>
public sealed record DetailTag(string Group, string Name, string Value);

/// <summary>All metadata of one file, for the info panel's "all metadata" list.</summary>
public static class FileDetails
{
    public static ExifToolCommand BuildRead(string path)
    {
        ExifToolArgument[] arguments =
        [
            ExifToolArgs.CharsetFilenameUtf8,
            new("-json", CoreStrings.ArgJson),
            new("-G1", CoreStrings.LibArgGroups),
            new("-a", CoreStrings.ShiftArgDuplicates),
            new("-s", CoreStrings.LibArgShortNames),
            new("-E", CoreStrings.MetaArgEscape),
        ];
        return new ExifToolCommand(CoreStrings.LibDetailsTitle, arguments, [path]);
    }

    public static async Task<IReadOnlyList<DetailTag>> ReadAsync(ExifToolRunner runner, string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(runner);
        var result = await runner.RunAsync(BuildRead(path), echoStdout: false, cancellationToken: cancellationToken).ConfigureAwait(false);
        try
        {
            return Parse(result.StandardOutput);
        }
        catch (JsonException ex) { throw new InvalidOperationException($"ExifTool returned invalid JSON: {ex.Message}", ex); }
    }

    /// <summary>Parses -json -G1 -s output of one file, in ExifTool's order; lists are joined with ", ".</summary>
    public static IReadOnlyList<DetailTag> Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        using var document = JsonDocument.Parse(json);
        var tags = new List<DetailTag>();
        foreach (var element in document.RootElement.EnumerateArray().Take(1))
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.Name == "SourceFile")
                {
                    continue;
                }

                var colon = property.Name.LastIndexOf(':');
                var group = colon > 0 ? property.Name[..colon] : string.Empty;
                var name = colon > 0 ? property.Name[(colon + 1)..] : property.Name;
                tags.Add(new DetailTag(group, name, Text(property.Value)));
            }
        }

        return tags;
    }

    private static string Text(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.String => WebUtility.HtmlDecode(value.GetString()) ?? string.Empty,
            JsonValueKind.Array => string.Join(", ", value.EnumerateArray().Select(Text)),
            JsonValueKind.Object => value.GetRawText(),
            _ => value.GetRawText(),
        };
    }
}
