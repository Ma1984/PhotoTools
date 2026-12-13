using Avalonia.Threading;
using Avalonia.VisualTree;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.App.Views;
using PhotoTools.App.ViewModels;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.Tests;

/// <summary>The import tool: checks before the preview, and a real import with time zone through ExifTool.</summary>
public sealed class ImportToolTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Fact]
    public Task Preview_checks_the_folders_and_the_pattern()
    {
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            var settings = new AppSettings { ExifToolPath = "phototools-no-exiftool" };
            var opened = new List<string>();
            using var tool = new ImportViewModel(settings, () => { }, new LogViewModel(), new TreeState(settings.FolderZones, []), () => _folder.Root, opened.Add);
            Assert.Equal("→ 2026/2026-07-14", tool.PatternExample);
            Assert.False(tool.RequestImportCommand.CanExecute(null));

            tool.Source = Path.Combine(_folder.Root, "missing");
            await tool.PreviewCommand.ExecuteAsync(null);
            Assert.StartsWith("Choose the card folder", tool.StatusText, StringComparison.Ordinal);

            tool.UseCurrentFolderCommand.Execute(null);
            Assert.Equal(_folder.Root, tool.Source);
            tool.Destination = Path.Combine(_folder.Root, "Pictures");
            await tool.PreviewCommand.ExecuteAsync(null);
            Assert.Equal("The card folder and the destination must not contain each other.", tool.StatusText);

            tool.Destination = _folder.Root + "-out";
            tool.Pattern = "yyyy/..";
            Assert.Equal("Invalid folder pattern", tool.PatternExample);
            await tool.PreviewCommand.ExecuteAsync(null);
            Assert.Equal("Invalid folder pattern", tool.StatusText);

            // Without ExifTool the file dates still sort the files.
            _folder.Create("DCIM/A.JPG");
            tool.Pattern = "yyyy-MM-dd";
            tool.ZoneId = "Nowhere/City";
            Assert.Equal("Unknown IANA zone", tool.ZoneError);
            await tool.PreviewCommand.ExecuteAsync(null);
            var row = Assert.Single(tool.Rows);
            Assert.EndsWith(" *", row.Taken, StringComparison.Ordinal);
            Assert.Equal(_folder.Root, settings.ImportSource);
            Assert.True(tool.RequestImportCommand.CanExecute(null));
        });
    }

    [Fact]
    public Task Import_copies_by_capture_date_sets_the_folder_zone_and_writes_offsets()
    {
        var exiftool = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator)
            .Select(d => Path.Combine(d, OperatingSystem.IsWindows() ? "exiftool.exe" : "exiftool")).FirstOrDefault(File.Exists);
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            var ct = TestContext.Current.CancellationToken;
            var card = Path.Combine(_folder.Root, "card");
            var photo = _folder.CopySample("tiny.jpg", Path.Combine("card", "DCIM", "100OLYMP", "P1.JPG"));
            var raw = _folder.CopySample("tiny.orf", Path.Combine("card", "DCIM", "100OLYMP", "P1.ORF"));
            var runner = new ExifToolRunner(exiftool);
            await runner.RunAsync(new ExifToolCommand("prep", [new(["-overwrite_original", "-EXIF:DateTimeOriginal=2026:07:14 10:00:00", "-EXIF:OffsetTimeOriginal=", "-EXIF:OffsetTime=", "-EXIF:OffsetTimeDigitized="], "")], [photo]), cancellationToken: ct);
            var cardBytes = await File.ReadAllBytesAsync(photo, ct);
            var destination = Path.Combine(_folder.Root, "Pictures");
            var settings = new AppSettings { ExifToolPath = exiftool!, KeepBackups = false };
            var zones = new TreeState(settings.FolderZones, []);
            var zonesChanged = 0;
            zones.Changed += (_, _) => zonesChanged++;
            var opened = new List<string>();
            using var tool = new ImportViewModel(settings, () => { }, new LogViewModel(), zones, () => card, opened.Add)
            {
                Source = card,
                Destination = destination,
                ZoneId = "America/Santiago",
            };

            await tool.PreviewCommand.ExecuteAsync(null);
            Assert.Equal(2, tool.Rows.Count);
            Assert.All(tool.Rows, r => Assert.StartsWith(Path.Combine("2026", "2026-07-14"), r.Target, StringComparison.Ordinal));
            Assert.StartsWith("2 file(s): 2 to copy", tool.SummaryText, StringComparison.Ordinal);

            tool.RequestImportCommand.Execute(null);
            Assert.True(tool.IsConfirming);
            Assert.Contains("America/Santiago", tool.ConfirmText, StringComparison.Ordinal);
            await tool.ConfirmImportCommand.ExecuteAsync(null);

            var day = Path.Combine(destination, "2026", "2026-07-14");
            Assert.StartsWith("Copied 2 of 2 file(s) into 1 folder(s).", tool.StatusText, StringComparison.Ordinal);
            Assert.Contains("Time zone America/Santiago written", tool.StatusText, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(day, "P1.ORF")));
            Assert.Equal(cardBytes, await File.ReadAllBytesAsync(photo, ct));
            Assert.Equal("America/Santiago", zones.FolderZones[day]);
            Assert.Equal(1, zonesChanged);
            var offset = await runner.RunAsync(new ExifToolCommand("read", [new(["-s3", "-EXIF:OffsetTimeOriginal"], "")], [Path.Combine(day, "P1.JPG")]), echoStdout: false, cancellationToken: ct);
            Assert.Equal("-04:00", offset.StandardOutput.Trim());

            // After the import every file counts as imported, also when previewing the card again (the photo changed at
            // the destination when its time zone was written, but name and capture time match).
            Assert.All(tool.Rows, r => Assert.False(r.IsCopy));
            await tool.PreviewCommand.ExecuteAsync(null);
            Assert.All(tool.Rows, r => Assert.False(r.IsCopy));
            Assert.False(tool.RequestImportCommand.CanExecute(null));
            tool.OpenImportedCommand.Execute(null);
            Assert.Equal([day], opened);
        });
    }

    [Fact]
    public Task Import_tab_shows_the_preview_in_the_window()
    {
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.Czech);
            _folder.Create("card/DCIM/P1.JPG", "card/DCIM/P2.MP4");
            using var settings = new TempSettings(new AppSettings { BrowserFolder = _folder.Root, ExifToolPath = "phototools-no-exiftool", SelectedToolId = "import", Language = AppLanguage.Czech,
                ImportSource = Path.Combine(_folder.Root, "card"), ImportDestination = _folder.Root + "-pictures" });
            using var vm = new MainWindowViewModel(settings.Store, new AppearanceService());
            var window = new MainWindow { DataContext = vm, Width = 1300, Height = 850 };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                Assert.Single(window.GetVisualDescendants().OfType<ImportView>());
                await vm.Import.PreviewCommand.ExecuteAsync(null);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(2, vm.Import.Rows.Count);
                Assert.All(vm.Import.Rows, r => Assert.Equal("zkopírovat", r.Status));
                Screenshots.Save(window, "import-tool.png");
            }
            finally
            {
                window.Close();
                Loc.Instance.SetCulture(UiLanguage.English);
            }
        });
    }
}
