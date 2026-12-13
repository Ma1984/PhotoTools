using Avalonia.Threading;
using Avalonia.VisualTree;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.App.ViewModels;
using PhotoTools.App.Views;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.Tests;

/// <summary>The backup cleanup tool: listing, moving to the trash, restoring.</summary>
public sealed class BackupsToolTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Fact]
    public Task Checked_backups_go_to_the_trash_after_confirmation()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the test uses a private freedesktop trash folder");
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            _folder.Create("a.jpg", "a.jpg_original", "sub/b.jpg_original", "c.jpg", "c.jpg_original");
            using var tool = new BackupsViewModel(new AppSettings(), new LogViewModel(), () => _folder.Root) { TrashRoot = Path.Combine(_folder.Root, "..", Path.GetFileName(_folder.Root) + "-trash") };
            tool.Activate([], []);

            Assert.Equal(3, tool.Rows.Count);
            Assert.Equal("file missing", tool.Rows.Single(r => r.File.EndsWith("b.jpg_original", StringComparison.Ordinal)).Original);
            tool.Rows.Single(r => r.File == "c.jpg_original").IsChecked = false;
            Assert.StartsWith("3 backup(s), 0 B. Checked: 2", tool.SummaryText, StringComparison.Ordinal);

            tool.RequestDeleteCommand.Execute(null);
            Assert.True(tool.IsConfirming);
            Assert.Equal(3, tool.Rows.Count);
            await tool.ConfirmCommand.ExecuteAsync(null);

            Assert.Equal("Moved 2 of 2 backup(s) to the recycle bin.", tool.StatusText);
            Assert.Equal(["c.jpg_original"], tool.Rows.Select(r => r.File));
            Assert.True(File.Exists(Path.Combine(_folder.Root, "a.jpg")));
            Directory.Delete(tool.TrashRoot, recursive: true);
        });
    }

    [Fact]
    public Task Restore_undoes_the_change_through_exiftool()
    {
        var exiftool = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator)
            .Select(d => Path.Combine(d, OperatingSystem.IsWindows() ? "exiftool.exe" : "exiftool")).FirstOrDefault(File.Exists);
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            var ct = TestContext.Current.CancellationToken;
            var photo = _folder.CopySample("tiny.jpg", "a.jpg");
            var before = await File.ReadAllBytesAsync(photo, ct);
            await new ExifToolRunner(exiftool!).RunAsync(new ExifToolCommand("edit", [new ExifToolArgument("-XMP-dc:Title=x", "")], [photo]), cancellationToken: ct);
            using var settings = new TempSettings(new AppSettings { BrowserFolder = _folder.Root, ExifToolPath = exiftool! });
            using var vm = new MainWindowViewModel(settings.Store, new AppearanceService());
            var window = new MainWindow { DataContext = vm, Width = 1300, Height = 850 };
            window.Show();
            try
            {
                vm.SelectedTool = vm.Tools.Single(t => t.Tool == vm.Backups);
                Dispatcher.UIThread.RunJobs();
                Assert.Single(window.GetVisualDescendants().OfType<BackupsView>());
                Assert.Single(vm.Backups.Rows);
                Screenshots.Save(window, "backups-tool.png");

                vm.Backups.RequestRestoreCommand.Execute(null);
                await vm.Backups.ConfirmCommand.ExecuteAsync(null);

                Assert.Empty(vm.Backups.Rows);
                Assert.Equal(before, await File.ReadAllBytesAsync(photo, ct));
            }
            finally
            {
                window.Close();
            }
        });
    }
}
