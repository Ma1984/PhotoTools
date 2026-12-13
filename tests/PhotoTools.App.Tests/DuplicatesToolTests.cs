using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.App.ViewModels;
using PhotoTools.App.Views;
using PhotoTools.Core.Duplicates;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.Tests;

/// <summary>The duplicate finder tool: scanning, the suggested file to keep, moving copies to the trash.</summary>
public sealed class DuplicatesToolTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Fact]
    public Task Identical_copies_are_checked_and_moved_to_the_trash_after_confirmation()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the test uses a private freedesktop trash folder");
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            var original = _folder.CopySample("tiny.jpg", "IMG_1.jpg");
            var copy = _folder.CopySample("tiny.jpg", "IMG_1 (1).jpg");
            var nested = _folder.CopySample("tiny.jpg", Path.Combine("sub", "IMG_1 - kopie.jpg"));
            _folder.CopySample("thumb.jpg", "other.jpg");
            var trash = Path.Combine(_folder.Root, "..", Path.GetFileName(_folder.Root) + "-trash");
            using var tool = new DuplicatesViewModel(new AppSettings(), new LogViewModel(), () => _folder.Root) { TrashRoot = trash };
            tool.Activate([], []);
            Assert.Equal("Press Find to look for duplicates in this folder.", tool.SummaryText);

            await tool.ScanCommand.ExecuteAsync(null);

            Assert.Equal(3, tool.Rows.Count);
            Assert.All(tool.Rows, r => Assert.Equal(1, r.Group));
            var keep = Assert.Single(tool.Rows, r => r.IsKeep);
            Assert.Equal(original, keep.FullPath);
            Assert.False(keep.IsChecked);
            Assert.Equal(2, tool.Checked.Count);
            Assert.StartsWith("1 group(s), 3 file(s); checked 2", tool.SummaryText, StringComparison.Ordinal);

            // Every file of a group checked: refused, one copy always stays.
            keep.IsChecked = true;
            tool.RequestDeleteCommand.Execute(null);
            Assert.False(tool.IsConfirming);
            Assert.StartsWith("1 group(s) would lose every file", tool.StatusText, StringComparison.Ordinal);

            keep.IsChecked = false;
            tool.RequestDeleteCommand.Execute(null);
            Assert.True(tool.IsConfirming);
            await tool.ConfirmDeleteCommand.ExecuteAsync(null);

            Assert.Equal("Moved 2 of 2 file(s) to the recycle bin / trash.", tool.StatusText);
            Assert.Empty(tool.Rows);
            Assert.True(File.Exists(original));
            Assert.False(File.Exists(copy));
            Assert.False(File.Exists(nested));
            Directory.Delete(trash, recursive: true);

            // Without subfolders only the top folder counts; a mode change clears old results.
            tool.IncludeSubfolders = false;
            tool.SelectedMode = DuplicatesViewModel.Modes.Single(m => m.Value == DuplicateMode.CaptureTime);
            Assert.Empty(tool.Rows);
        });
    }

    [Fact]
    public Task Same_capture_time_copies_are_listed_unchecked_and_a_row_selects_its_file_in_the_filmstrip()
    {
        var exiftool = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator)
            .Select(d => Path.Combine(d, OperatingSystem.IsWindows() ? "exiftool.exe" : "exiftool")).FirstOrDefault(File.Exists);
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            var ct = TestContext.Current.CancellationToken;
            var a = _folder.CopySample("tiny.jpg", "A.jpg");
            var b = _folder.CopySample("tiny.jpg", "B-edit.jpg");
            var runner = new Core.ExifTool.ExifToolRunner(exiftool);
            await runner.RunAsync(new Core.ExifTool.ExifToolCommand("prep", [new(["-overwrite_original", "-EXIF:DateTimeOriginal=2026:05:06 07:08:09", "-EXIF:Model=Test"], "")], [a, b]), cancellationToken: ct);
            await runner.RunAsync(new Core.ExifTool.ExifToolCommand("prep", [new(["-overwrite_original", "-XMP-dc:Title=edit"], "")], [b]), cancellationToken: ct);
            using var settings = new TempSettings(new AppSettings { BrowserFolder = _folder.Root, ExifToolPath = exiftool!, SelectedToolId = "duplicates" });
            using var vm = new MainWindowViewModel(settings.Store, new AppearanceService());
            var window = new MainWindow { DataContext = vm, Width = 1300, Height = 850 };
            window.Show();
            try
            {
                await TestFolder.WaitForAsync(() => vm.Browser.Items.Count == 2);
                Assert.Single(window.GetVisualDescendants().OfType<DuplicatesView>());
                var tool = vm.Duplicates;
                tool.SelectedMode = DuplicatesViewModel.Modes.Single(m => m.Value == DuplicateMode.CaptureTime);
                await tool.ScanCommand.ExecuteAsync(null);

                Assert.Equal(2, tool.Rows.Count);
                Assert.Empty(tool.Checked);
                Assert.Equal(a, tool.Rows.Single(r => r.IsKeep).FullPath);

                tool.SelectedRow = tool.Rows.Single(r => r.FullPath == b);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal("B-edit.jpg", Assert.Single(vm.Browser.Selection).Name);
                var filmstrip = window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "Filmstrip");
                Assert.Equal("B-edit.jpg", Assert.Single(filmstrip.SelectedItems!.OfType<MediaItemViewModel>()).Name);
                Screenshots.Save(window, "duplicates-tool.png");
            }
            finally
            {
                window.Close();
            }
        });
    }
}
