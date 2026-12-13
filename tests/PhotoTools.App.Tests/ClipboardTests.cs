using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.App.ViewModels;
using PhotoTools.App.Views;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Gps;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Metadata;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.Tests;

/// <summary>Copy and paste of location and metadata (Ctrl+Shift+C / Ctrl+Shift+V).</summary>
public sealed class ClipboardTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Fact]
    public Task Copy_needs_one_item_and_paste_needs_a_copy()
    {
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            _folder.Create("a.jpg", "b.jpg");
            using var settings = new TempSettings(new AppSettings { BrowserFolder = _folder.Root, ExifToolPath = "phototools-no-exiftool" });
            using var vm = new MainWindowViewModel(settings.Store, new AppearanceService());
            await TestFolder.WaitForAsync(() => vm.Browser.Items.Count == 2);

            vm.Clipboard.PasteCommand.Execute(null);
            Assert.StartsWith("Nothing copied yet", vm.Clipboard.StatusText, StringComparison.Ordinal);
            Assert.False(vm.Clipboard.IsPasting);

            vm.Browser.SetSelection(vm.Browser.Items);
            await vm.Clipboard.CopyCommand.ExecuteAsync(null);
            Assert.StartsWith("Select exactly one item", vm.Clipboard.StatusText, StringComparison.Ordinal);
            Assert.Equal(vm.Clipboard.StatusText, vm.Log.LastLine);

            vm.Browser.SetSelection([vm.Browser.Items[0]]);
            await vm.Clipboard.CopyCommand.ExecuteAsync(null);
            Assert.False(vm.Clipboard.HasClip);
            Assert.Contains("ExifTool", vm.Clipboard.StatusText, StringComparison.Ordinal);
        });
    }

    [Fact]
    public Task Location_rating_label_and_keywords_are_pasted_as_unsaved_changes()
    {
        var exiftool = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator)
            .Select(d => Path.Combine(d, OperatingSystem.IsWindows() ? "exiftool.exe" : "exiftool")).FirstOrDefault(File.Exists);
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            var ct = TestContext.Current.CancellationToken;
            var source = _folder.CopySample("tiny.jpg", "a.jpg");
            _folder.CopySample("tiny.jpg", "b.jpg");
            _folder.CopySample("tiny.orf", "c.ORF");
            await new ExifToolRunner(exiftool).RunAsync(new ExifToolCommand("prep", [new([
                "-overwrite_original", "-GPSLatitude=50.087465", "-GPSLatitudeRef=N", "-GPSLongitude=14.421253", "-GPSLongitudeRef=E",
                "-XMP-xmp:Rating=4", "-XMP-xmp:Label=Blue", "-XMP-dc:Title=Old town", "-XMP-lr:HierarchicalSubject=Places|Prague", "-XMP-dc:Subject=Places", "-XMP-dc:Subject=Prague"], "")], [source]), cancellationToken: ct);
            using var settings = new TempSettings(new AppSettings { BrowserFolder = _folder.Root, ExifToolPath = exiftool!, SelectedToolId = "duplicates" });
            using var vm = new MainWindowViewModel(settings.Store, new AppearanceService());
            var window = new MainWindow { DataContext = vm, Width = 1300, Height = 850 };
            window.Show();
            try
            {
                await TestFolder.WaitForAsync(() => vm.Browser.Items.Count == 3);
                vm.Browser.SetSelection([vm.Browser.Items.Single(i => i.Name == "a.jpg")]);
                window.KeyPressQwerty(PhysicalKey.C, RawInputModifiers.Control | RawInputModifiers.Shift);
                await TestFolder.WaitForAsync(() => vm.Clipboard.HasClip);

                var clip = vm.Clipboard.Clip!;
                Assert.Equal(50.087465, clip.Position!.Value.Latitude, 5);
                Assert.Equal("4", clip.Rating);
                Assert.Equal("Blue", clip.Label);
                Assert.Equal(["Places|Prague"], clip.Keywords);
                Assert.Equal("a.jpg · 📍 50.087465, 14.421253 · ★★★★ · Blue · 1 keyword(s) · „Old town“", vm.Clipboard.ClipText);

                vm.Browser.SetSelection([.. vm.Browser.Items.Where(i => i.Name != "a.jpg")]);
                window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control | RawInputModifiers.Shift);
                Dispatcher.UIThread.RunJobs();
                Assert.True(vm.Clipboard.IsPasting);
                Assert.True(vm.Clipboard.PasteLocation && vm.Clipboard.PasteRating && vm.Clipboard.PasteLabel && vm.Clipboard.PasteKeywords);
                Assert.Equal("Paste into 2 item(s) from a.jpg:", vm.Clipboard.PasteTargetText);
                Screenshots.Save(window, "paste-metadata.png");

                Assert.False(vm.Clipboard.PasteText);
                vm.Clipboard.PasteText = true;
                vm.Clipboard.PasteLabel = false;
                await vm.Clipboard.ConfirmPasteCommand.ExecuteAsync(null);

                Assert.False(vm.Clipboard.IsPasting);
                Assert.Equal("Pasted into 2 item(s). Unsaved in: GPS, Rating & caption, Keywords. Save there with Ctrl+S.", vm.Clipboard.StatusText);
                Assert.Equal(2, vm.Gps.PendingCount);
                Assert.Equal(2, vm.Rating.PendingCount);
                Assert.Equal(2, vm.Keywords.PendingCount);
                var raw = vm.Browser.Items.Single(i => i.Name == "c.ORF").FullPath;
                Assert.Equal("4", vm.Rating.Effective(raw, MetadataField.Rating));
                Assert.Equal(string.Empty, vm.Rating.Effective(raw, MetadataField.Label));
                Assert.Equal("Old town", vm.Rating.Effective(raw, MetadataField.Title));
                Assert.Contains("Places|Prague", vm.Keywords.Effective(raw));
                Assert.Equal(new GeoPoint(50.087465, 14.421253), vm.Gps.EffectivePosition(raw));
                Assert.True(vm.Tools.Single(t => t.Tool == vm.Rating).HasUnsavedChanges);
                Assert.False(vm.Tools.Single(t => t.Tool == vm.Duplicates).HasUnsavedChanges);
                Assert.True(vm.HasUnsavedChanges);
            }
            finally
            {
                window.Close();
            }
        });
    }
}
