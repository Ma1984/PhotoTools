using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.App.ViewModels;
using PhotoTools.App.Views;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Metadata;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.Tests;

/// <summary>The rating tool: stars and color labels on the selection, Lightroom keys, and a real save through ExifTool.</summary>
public sealed class RatingToolTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Fact]
    public Task Stars_and_labels_apply_to_the_selection_and_show_on_the_items()
    {
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            _folder.Create("a.jpg", "b.jpg", "c.mts");
            var settings = new AppSettings { BrowserFolder = _folder.Root, ExifToolPath = "phototools-no-exiftool" };
            var log = new LogViewModel();
            var browser = new BrowserViewModel(settings, () => { }, log, null);
            using var tool = new RatingViewModel(settings, log);
            browser.ItemsChanged += (_, _) => tool.OnItemsChanged(browser.Items);
            browser.SelectionChanged += (_, _) => tool.OnSelectionChanged(browser.Selection);
            await TestFolder.WaitForAsync(() => browser.Items.Count == 3);
            tool.Activate(browser.Items, browser.Selection);
            tool.SetReadings(browser.Items.Select(i => new MetadataReading(i.FullPath, new Dictionary<MetadataField, string>
            {
                [MetadataField.Rating] = i.Name == "a.jpg" ? "2" : string.Empty,
            })));
            var a = browser.Items.Single(i => i.Name == "a.jpg");
            var b = browser.Items.Single(i => i.Name == "b.jpg");

            Assert.Equal("★★", a.ToolStatus);
            Assert.Equal("3 file(s), 1 rated, 0 with a color label", tool.FolderInfo);
            Assert.True(tool.HandleKey('4'));
            Assert.Equal("Select photos in the filmstrip first.", tool.StatusText);

            browser.SetSelection([a, b]);
            Assert.Equal("differs", tool.SelectionRating);
            Assert.True(tool.HandleKey('4'));
            Assert.Equal("★★★★", tool.SelectionRating);
            Assert.Equal(4, tool.CurrentRating);
            Assert.True(a.IsUnsaved);
            Assert.Equal(2, tool.PendingCount);

            // 6 = red; pressing it again when all have red removes it (as in Lightroom).
            Assert.True(tool.HandleKey('6'));
            Assert.Equal("Red", tool.Effective(b.FullPath, MetadataField.Label));
            Assert.Equal("🔴", b.ToolMark);
            Assert.Equal("★★★★  Red", b.ToolStatus);
            tool.ToggleLabelCommand.Execute(ColorLabel.Red);
            Assert.Equal(string.Empty, tool.Effective(b.FullPath, MetadataField.Label));
            Assert.False(tool.HandleKey('x'));

            // Back to what was read: nothing pending for a.
            browser.SetSelection([a]);
            tool.SetRatingCommand.Execute("2");
            Assert.False(a.IsUnsaved);
            Assert.Equal(1, tool.PendingCount);

            tool.RequestSave();
            Assert.True(tool.IsConfirmingSave);
            Assert.Contains("1 file(s)", tool.ConfirmText, StringComparison.Ordinal);
            Assert.Equal(["-XMP-xmp:Rating=4"], Assert.Single(tool.SavePreviews).Arguments.Where(x => x.Display.StartsWith("-XMP", StringComparison.Ordinal)).Select(x => x.Display));
            tool.CancelSaveCommand.Execute(null);

            // Title and caption: common values show, differing ones show a placeholder; only edited boxes are applied.
            browser.SetSelection([a, b]);
            Assert.False(tool.ApplyTextCommand.CanExecute(null));
            tool.TitleText = "Old town";
            tool.CaptionText = "Line 1\nLine 2";
            tool.ApplyTextCommand.Execute(null);
            Assert.Equal("Old town", tool.Effective(b.FullPath, MetadataField.Title));
            Assert.Equal("★★★★  Old town", b.ToolStatus);
            browser.SetSelection([a]);
            tool.TitleText = "Castle";
            tool.ApplyTextCommand.Execute(null);
            browser.SetSelection([a, b]);
            Assert.Equal(string.Empty, tool.TitleText);
            Assert.Equal("(differs, type to replace for all)", tool.TitlePlaceholder);
            Assert.Equal("Line 1\nLine 2", tool.CaptionText);
            tool.CaptionText = string.Empty;
            tool.ApplyTextCommand.Execute(null);
            Assert.Equal("Castle", tool.Effective(a.FullPath, MetadataField.Title));
            Assert.Equal(string.Empty, tool.Effective(a.FullPath, MetadataField.Caption));
            tool.CancelSaveCommand.Execute(null);
            tool.RevertAllCommand.Execute(null);
            Assert.False(tool.HasUnsavedChanges);
        });
    }

    [Fact]
    public Task Templates_are_created_applied_and_kept_in_settings()
    {
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            _folder.Create("a.jpg", "b.jpg");
            var settings = new AppSettings { BrowserFolder = _folder.Root, ExifToolPath = "phototools-no-exiftool" };
            var saves = 0;
            var log = new LogViewModel();
            var browser = new BrowserViewModel(settings, () => { }, log, null);
            using var tool = new RatingViewModel(settings, log, () => saves++) { CurrentYear = () => 2026 };
            browser.ItemsChanged += (_, _) => tool.OnItemsChanged(browser.Items);
            browser.SelectionChanged += (_, _) => tool.OnSelectionChanged(browser.Selection);
            await TestFolder.WaitForAsync(() => browser.Items.Count == 2);
            tool.Activate(browser.Items, browser.Selection);
            tool.SetReadings(browser.Items.Select(i => new MetadataReading(i.FullPath, new Dictionary<MetadataField, string>
            {
                [MetadataField.Creator] = i.Name == "a.jpg" ? "Someone" : string.Empty,
            })));

            Assert.Empty(tool.Templates);
            Assert.False(tool.ApplyTemplateCommand.CanExecute(null));
            tool.NewTemplateCommand.Execute(null);
            Assert.True(tool.IsEditingTemplate);
            tool.EditedTemplate!.Name = " Martin ";
            tool.EditedTemplate.Creator = "Jan Novák";
            tool.EditedTemplate.Rights = "© {year} Jan Novák";
            tool.EditedTemplate.Email = "jan@example.com";
            tool.SaveTemplateCommand.Execute(null);
            Assert.False(tool.IsEditingTemplate);
            Assert.Equal("Martin", Assert.Single(settings.MetadataTemplates).Name);
            Assert.Equal(1, saves);
            Assert.Same(tool.Templates[0], tool.SelectedTemplate);

            var a = browser.Items.Single(i => i.Name == "a.jpg");
            browser.SetSelection([.. browser.Items]);
            Assert.Equal("differs  ·  no copyright", tool.SelectionAuthor);
            tool.ApplyTemplateCommand.Execute(null);
            Assert.Equal("Template Martin applied to 2 file(s); save with Ctrl+S.", tool.StatusText);
            Assert.Equal("Jan Novák  ·  © 2026 Jan Novák", tool.SelectionAuthor);
            Assert.Equal("jan@example.com", tool.Effective(a.FullPath, MetadataField.Email));
            Assert.Equal(string.Empty, tool.Effective(a.FullPath, MetadataField.Phone));
            Assert.True(a.IsUnsaved);

            // Editing works on a copy until saved; Cancel keeps the old values.
            tool.EditTemplateCommand.Execute(null);
            tool.EditedTemplate!.Creator = "Changed";
            tool.CancelTemplateCommand.Execute(null);
            Assert.Equal("Jan Novák", tool.SelectedTemplate!.Creator);
            tool.EditTemplateCommand.Execute(null);
            tool.EditedTemplate!.Phone = "+420 1";
            tool.SaveTemplateCommand.Execute(null);
            Assert.Equal("+420 1", Assert.Single(settings.MetadataTemplates).Phone);

            tool.RequestSave();
            Assert.Contains(tool.SavePreviews.SelectMany(p => p.Arguments), x => x.Display == "-XMP-dc:Creator=Jan Novák");
            tool.CancelSaveCommand.Execute(null);

            tool.DeleteTemplateCommand.Execute(null);
            Assert.Empty(settings.MetadataTemplates);
            Assert.Null(tool.SelectedTemplate);
            Assert.Equal(3, saves);
        });
    }

    [Fact]
    public Task Template_editor_in_the_window()
    {
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.Czech);
            _folder.Create("a.jpg");
            using var settings = new TempSettings(new AppSettings
            {
                BrowserFolder = _folder.Root, ExifToolPath = "phototools-no-exiftool", SelectedToolId = "rating", Language = AppLanguage.Czech,
                MetadataTemplates = [new MetadataTemplate { Name = "Martin", Creator = "Jan Novák", Rights = "© {year} Jan Novák" }],
            });
            using var vm = new MainWindowViewModel(settings.Store, new AppearanceService());
            var window = new MainWindow { DataContext = vm, Width = 1300, Height = 900 };
            window.Show();
            try
            {
                await TestFolder.WaitForAsync(() => vm.Browser.Items.Count == 1);
                Assert.Equal("Martin", vm.Rating.SelectedTemplate?.Name);
                vm.Rating.EditTemplateCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                var name = window.GetVisualDescendants().OfType<Avalonia.Controls.TextBox>().Single(t => t.Name == "TemplateName");
                Assert.True(name.IsEffectivelyVisible);
                Assert.Equal("Martin", name.Text);
                Screenshots.Save(window, "rating-templates.png");
                vm.Rating.CancelTemplateCommand.Execute(null);
            }
            finally
            {
                window.Close();
                Loc.Instance.SetCulture(UiLanguage.English);
            }
        });
    }

    [Fact]
    public Task Digit_keys_rate_the_filmstrip_selection_and_save_writes_xmp()
    {
        var exiftool = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator)
            .Select(d => Path.Combine(d, OperatingSystem.IsWindows() ? "exiftool.exe" : "exiftool")).FirstOrDefault(File.Exists);
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.Czech);
            var photo = _folder.CopySample("tiny.jpg", "a.jpg");
            var raw = _folder.CopySample("tiny.orf", "P1.ORF");
            using var settings = new TempSettings(new AppSettings { BrowserFolder = _folder.Root, ExifToolPath = exiftool!, KeepBackups = false, SelectedToolId = "rating", Language = AppLanguage.Czech });
            using var vm = new MainWindowViewModel(settings.Store, new AppearanceService());
            var window = new MainWindow { DataContext = vm, Width = 1300, Height = 850 };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                Assert.Single(window.GetVisualDescendants().OfType<RatingView>());
                var tool = vm.Rating;
                await TestFolder.WaitForAsync(() => tool.FolderInfo.Length > 0);
                vm.Browser.SetSelection(vm.Browser.Items);

                window.KeyPressQwerty(PhysicalKey.Digit5, RawInputModifiers.None);
                window.KeyPressQwerty(PhysicalKey.Digit8, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();

                Assert.Equal("★★★★★", tool.SelectionRating);
                Assert.Equal("Zelená", tool.SelectionLabel);
                Assert.Equal(2, tool.PendingCount);
                Screenshots.Save(window, "rating-tool.png");

                vm.SaveShortcutCommand.Execute(null);
                Assert.True(tool.IsConfirmingSave);
                await tool.ConfirmSaveCommand.ExecuteAsync(null);

                Assert.StartsWith("Uloženo a ověřeno: 2", tool.StatusText, StringComparison.Ordinal);
                Assert.False(tool.HasUnsavedChanges);
                Assert.True(File.Exists(Path.ChangeExtension(raw, ".xmp")));
                Assert.Equal("5", tool.Effective(photo, MetadataField.Rating));
                Assert.Equal("Green", tool.Effective(raw, MetadataField.Label));
            }
            finally
            {
                window.Close();
                Loc.Instance.SetCulture(UiLanguage.English);
            }
        });
    }
}
