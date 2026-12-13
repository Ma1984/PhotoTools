using Avalonia.Threading;
using Avalonia.VisualTree;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.App.ViewModels;
using PhotoTools.App.Views;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.Tests;

/// <summary>The keywords tool: library, selection keywords, and a real save through ExifTool.</summary>
public sealed class KeywordsToolTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Fact]
    public Task Typed_keywords_go_to_the_library_and_are_saved_in_the_settings()
    {
        return Ui.RunAsync(() =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            var settings = new AppSettings { Keywords = ["Places|Europe"] };
            var saves = 0;
            using var vm = new KeywordsViewModel(settings, () => saves++, new LogViewModel());
            Assert.Equal("Places", Assert.Single(vm.Roots).Name);

            vm.NewKeyword = "places > Europe > Norway";
            vm.AddTypedCommand.Execute(null);

            Assert.Equal(["Places", "Places|Europe", "Places|Europe|Norway"], settings.Keywords);
            Assert.Equal(1, saves);
            Assert.Equal(string.Empty, vm.NewKeyword);

            vm.LibraryFilter = "norw";
            var europe = Assert.Single(Assert.Single(vm.Roots).Children);
            Assert.True(europe.IsExpanded);
            Assert.Equal("Norway", Assert.Single(europe.Children).Name);

            vm.LibraryFilter = string.Empty;
            vm.SelectedNode = vm.Roots[0].Children[0];
            vm.DeleteFromLibraryCommand.Execute(null);
            Assert.Equal(["Places"], settings.Keywords);
        });
    }

    [Fact]
    public Task Keywords_are_added_to_the_selection_and_saved_to_photo_and_sidecar()
    {
        var exiftool = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator)
            .Select(d => Path.Combine(d, OperatingSystem.IsWindows() ? "exiftool.exe" : "exiftool")).FirstOrDefault(File.Exists);
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.Czech);
            var photo = _folder.CopySample("tiny.jpg", "a.jpg");
            var raw = _folder.CopySample("tiny.orf", "P1.ORF");
            using var settings = new TempSettings(new AppSettings { BrowserFolder = _folder.Root, ExifToolPath = exiftool!, KeepBackups = false, Keywords = ["Lidé|Anna"], Language = AppLanguage.Czech });
            using var vm = new MainWindowViewModel(settings.Store, new AppearanceService());
            var window = new MainWindow { DataContext = vm, Width = 1300, Height = 850 };
            window.Show();
            try
            {
                vm.SelectedTool = vm.Tools.Single(t => t.Tool == vm.Keywords);
                Dispatcher.UIThread.RunJobs();
                Assert.Single(window.GetVisualDescendants().OfType<KeywordsView>());
                var tool = vm.Keywords;
                await TestFolder.WaitForAsync(() => tool.FolderInfo.Length > 0);

                vm.Browser.SetSelection(vm.Browser.Items);
                tool.NewKeyword = "Místa > Evropa > Žďár";
                tool.AddTypedCommand.Execute(null);
                tool.AssignNodeCommand.Execute(tool.Roots.Single(r => r.Name == "Lidé").Children[0]);

                Assert.Equal(["Lidé › Anna", "Místa › Evropa › Žďár"], tool.SelectionKeywords.Select(k => k.Display));
                Assert.All(tool.SelectionKeywords, k => Assert.True(k.IsPending));
                Assert.Equal(2, tool.PendingCount);
                Assert.Equal("✓", tool.Roots.Single(r => r.Name == "Místa").SelectionMark);
                Assert.All(vm.Browser.Items, i => Assert.Equal("Anna, Žďár", i.ToolStatus));
                Dispatcher.UIThread.RunJobs();
                Screenshots.Save(window, "keywords-tool.png");

                vm.SaveShortcutCommand.Execute(null);
                Assert.True(tool.IsConfirmingSave);
                await tool.ConfirmSaveCommand.ExecuteAsync(null);

                Assert.StartsWith("Uloženo a ověřeno: 2", tool.StatusText, StringComparison.Ordinal);
                Assert.False(tool.HasUnsavedChanges);
                Assert.True(File.Exists(Path.ChangeExtension(raw, ".xmp")));
                Assert.Equal(new HashSet<string> { "Lidé|Anna", "Místa|Evropa|Žďár" }, tool.Effective(photo));

                vm.Browser.SetSelection([vm.Browser.Items.Single(i => i.Name == "a.jpg")]);
                tool.RemoveFromSelectionCommand.Execute("Lidé|Anna");
                Assert.Equal(1, tool.PendingCount);
            }
            finally
            {
                window.Close();
                Loc.Instance.SetCulture(UiLanguage.English);
            }
        });
    }
}
