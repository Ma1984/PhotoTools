using Avalonia.Threading;

namespace PhotoTools.App.Tests;

/// <summary>A temp folder for app tests, deleted on dispose, with helpers to create media files.</summary>
internal sealed class TestFolder : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("phototools-app-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException) { }
    }

    /// <summary>Empty files (enough for listing and planning).</summary>
    public void Create(params string[] names)
    {
        foreach (var name in names)
        {
            var path = Path.Combine(Root, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, []);
        }
    }

    /// <summary>A copy of a TestData sample.</summary>
    public string CopySample(string sample, string name)
    {
        var path = Path.Combine(Root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestData", sample), path);
        return path;
    }

    public static async Task WaitForAsync(Func<bool> condition, int timeoutMs = 4000)
    {
        for (var waited = 0; waited < timeoutMs && !condition(); waited += 10)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Dispatcher.UIThread.RunJobs();
        Assert.True(condition(), "condition not met in time");
    }
}
