namespace ExifOffsetTool.Core.ExifTool;

/// <summary>
/// A complete ExifTool invocation: options followed by file paths. This single object feeds both
/// the preview shown in the UI and the argfile that is actually executed.
/// </summary>
public sealed class ExifToolCommand
{
    public ExifToolCommand(string title, IReadOnlyList<ExifToolArgument> arguments, IReadOnlyList<string> files)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(files);
        Title = title;
        Arguments = arguments;
        Files = files;
    }

    /// <summary>Short description, e.g. "Write +02:00".</summary>
    public string Title { get; }

    /// <summary>Options in order, each with an explanation.</summary>
    public IReadOnlyList<ExifToolArgument> Arguments { get; }

    /// <summary>Absolute file paths, appended after the options.</summary>
    public IReadOnlyList<string> Files { get; }

    /// <summary>The process command line. The argfile path is only known at run time.</summary>
    public static string InvocationLine(string exifToolPath, string argFilePath)
    {
        return $"{Quote(exifToolPath)} -@ {Quote(argFilePath)}";
    }

    /// <summary>Argfile content: one argument per line, options first, then files.</summary>
    public IReadOnlyList<string> ToArgFileLines()
    {
        var lines = new List<string>(Arguments.Sum(a => a.Tokens.Count) + Files.Count);
        foreach (var argument in Arguments)
        {
            lines.AddRange(argument.Tokens);
        }

        lines.AddRange(Files);
        return lines;
    }

    /// <summary>The full argfile text exactly as written to disk.</summary>
    public string ToArgFileText()
    {
        return ArgFile.Compose(ToArgFileLines());
    }

    private static string Quote(string value)
    {
        return value.Contains(' ', StringComparison.Ordinal) ? $"\"{value}\"" : value;
    }
}
