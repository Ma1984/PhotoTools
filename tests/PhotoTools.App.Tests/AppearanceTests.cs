using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.App.Theming;
using PhotoTools.App.ViewModels;
using PhotoTools.App.Views;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.Tests;

public sealed class AppearanceTests : IAsyncDisposable
{
    public async ValueTask DisposeAsync()
    {
        await Ui.RunAsync(() =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            new AppearanceService().ApplyTheme(AppTheme.System);
        });
    }

    private static Color DarkRegionColor()
    {
        var fluent = Application.Current!.Styles.OfType<FluentTheme>().Single();
        return fluent.Palettes[ThemeVariant.Dark].RegionColor;
    }

    [Theory]
    [InlineData(AppTheme.System, "Default")]
    [InlineData(AppTheme.Light, "Light")]
    [InlineData(AppTheme.Dark, "Dark")]
    [InlineData(AppTheme.Lightroom, "Dark")]
    public void Theme_setting_maps_to_a_theme_variant(AppTheme theme, string variant)
    {
        Assert.Equal(variant, ThemeMapping.Variant(theme).Key.ToString());
    }

    [Fact]
    public Task Lightroom_theme_is_the_dark_variant_with_muted_grey_colors()
    {
        return Ui.RunAsync(() =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            var appearance = new AppearanceService();

            appearance.ApplyTheme(AppTheme.Dark);
            var dark = DarkRegionColor();
            Assert.Equal(ThemeVariant.Dark, Application.Current!.ActualThemeVariant);

            appearance.ApplyTheme(AppTheme.Lightroom);
            var lightroom = DarkRegionColor();
            Assert.Equal(ThemeVariant.Dark, Application.Current.ActualThemeVariant);
            Assert.NotEqual(dark, lightroom);
            Assert.True(lightroom.R > dark.R, "Lightroom grey should be lighter than the plain dark theme");

            appearance.ApplyTheme(AppTheme.Light);
            Assert.Equal(ThemeVariant.Light, Application.Current.ActualThemeVariant);
        });
    }

    [Fact]
    public Task Switching_the_theme_changes_the_window_background()
    {
        return Ui.RunAsync(() =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            using var settings = new TempSettings();
            using var vm = new MainWindowViewModel(settings.Store, new AppearanceService());
            var window = new MainWindow { DataContext = vm };
            window.Show();

            vm.Settings.SelectedTheme = SettingsViewModel.ThemeOptions.Single(o => o.Value == AppTheme.Light);
            var light = ((ISolidColorBrush)window.Background!).Color;
            vm.Settings.SelectedTheme = SettingsViewModel.ThemeOptions.Single(o => o.Value == AppTheme.Lightroom);
            var lightroom = ((ISolidColorBrush)window.Background!).Color;

            Assert.NotEqual(light, lightroom);
            Assert.Equal(Color.Parse("#FF3C3C3C"), lightroom);
            window.Close();
        });
    }

    [Fact]
    public Task Switching_the_language_updates_the_window_without_restart()
    {
        return Ui.RunAsync(() =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            using var settings = new TempSettings();
            using var vm = new MainWindowViewModel(settings.Store, new AppearanceService());
            var window = new MainWindow { DataContext = vm };
            window.Show();
            vm.SelectedTool = vm.Tools.Single(t => t.Tool == vm.TimeZone);
            Dispatcher.UIThread.RunJobs();
            var toolSwitch = window.GetLogicalDescendants().OfType<TabStrip>().Single(t => t.Name == "ToolSwitch");
            Assert.Equal("Time zone", vm.Tools.Single(t => t.Tool == vm.TimeZone).Label);

            vm.Settings.SelectedLanguage = SettingsViewModel.LanguageOptions.Single(o => o.Value == AppLanguage.Czech);
            Dispatcher.UIThread.RunJobs();

            Assert.Contains(toolSwitch.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Časové pásmo");
            var scanButton = window.GetVisualDescendants().OfType<Button>().First(b => Equals(b.Command, vm.TimeZone.ScanCommand));
            Assert.Equal("Skenovat zaškrtnuté složky", scanButton.Content);
            Assert.Equal("Přeskočit", TimeZoneToolViewModel.AmbiguousPolicies[0].Label);
            Assert.Equal("Klikněte na název složky a nastavte jí časové pásmo.", vm.TimeZone.SelectedFolderInfo);
            Assert.Contains("Skenování (jen čtení)", vm.TimeZone.ScanPreview!.Title, StringComparison.Ordinal);
            window.Close();
        });
    }

    [Fact]
    public Task Language_and_theme_choices_are_saved_and_restored()
    {
        return Ui.RunAsync(() =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            using var settings = new TempSettings();
            using (var vm = new MainWindowViewModel(settings.Store, new AppearanceService()))
            {
                vm.Settings.SelectedLanguage = SettingsViewModel.LanguageOptions.Single(o => o.Value == AppLanguage.Czech);
                vm.Settings.SelectedTheme = SettingsViewModel.ThemeOptions.Single(o => o.Value == AppTheme.Lightroom);
            }

            var saved = settings.Store.Load();
            Assert.Equal(AppLanguage.Czech, saved.Language);
            Assert.Equal(AppTheme.Lightroom, saved.Theme);

            Loc.Instance.SetCulture(UiLanguage.English);
            using var restored = new MainWindowViewModel(settings.Store, new AppearanceService());
            Assert.Equal(AppLanguage.Czech, restored.Settings.SelectedLanguage.Value);
            Assert.Equal(AppTheme.Lightroom, restored.Settings.SelectedTheme.Value);
            Assert.Equal("cs", Loc.Instance.Culture.Name);
            Assert.Equal(ThemeVariant.Dark, Application.Current!.ActualThemeVariant);
        });
    }

    [Fact]
    public Task Missing_key_is_visible_instead_of_empty()
    {
        return Ui.RunAsync(() =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            Assert.Equal("#NoSuchKey", Loc.Instance["NoSuchKey"]);
        });
    }
}
