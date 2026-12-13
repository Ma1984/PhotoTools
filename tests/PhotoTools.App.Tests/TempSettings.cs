using PhotoTools.Core.Settings;

namespace PhotoTools.App.Tests;

/// <summary>A settings file in the temp directory, deleted on dispose.</summary>
internal sealed class TempSettings : IDisposable
{
    public TempSettings(AppSettings? initial = null)
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"phototools-apptest-{Guid.NewGuid():N}.json");
        Store = new SettingsStore(Path);
        if (initial is not null)
        {
            Store.Save(initial);
        }
    }

    public string Path { get; }

    public SettingsStore Store { get; }

    public void Dispose()
    {
        File.Delete(Path);
    }
}
