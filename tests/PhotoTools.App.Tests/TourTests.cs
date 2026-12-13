using Avalonia.Threading;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.App.ViewModels;
using PhotoTools.App.Views;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.Tests;

/// <summary>The guided tour: steps, tool switching, first-start flag, and every step's control and texts in the window.</summary>
public sealed class TourTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Fact]
    public Task Tour_walks_the_steps_switches_tools_and_is_shown_once()
    {
        return Ui.RunAsync(() =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            var settings = new AppSettings();
            var saves = 0;
            var tool = "keywords";
            var tour = new TourViewModel(settings, () => saves++, id => { tool = id; return true; }, () => tool);
            Assert.True(tour.ShouldStartAutomatically);
            Assert.False(tour.IsActive);

            tour.StartCommand.Execute(null);
            Assert.True(tour.IsActive);
            Assert.Equal("Welcome to PhotoTools", tour.Title);
            Assert.Equal($"1 / {TourViewModel.Steps.Count}", tour.Progress);
            Assert.False(tour.BackCommand.CanExecute(null));

            while (tour.Current.ToolId is null)
            {
                tour.NextCommand.Execute(null);
            }

            Assert.Equal("import", tool);
            tour.NextCommand.Execute(null);
            Assert.Equal("gps", tool);
            tour.BackCommand.Execute(null);
            Assert.Equal("import", tool);

            while (!tour.IsLast)
            {
                tour.NextCommand.Execute(null);
            }

            Assert.Equal("Settings and log", tour.Title);
            tour.NextCommand.Execute(null);
            Assert.False(tour.IsActive);
            Assert.Equal("keywords", tool);
            Assert.True(settings.TourShown);
            Assert.False(tour.ShouldStartAutomatically);
            Assert.Equal(1, saves);

            // Closed early the second time: no second save, tool restored.
            tour.StartCommand.Execute(null);
            tour.NextCommand.Execute(null);
            tour.CloseCommand.Execute(null);
            Assert.False(tour.IsActive);
            Assert.Equal(1, saves);
        });
    }

    [Fact]
    public Task Every_step_has_texts_in_both_languages_and_every_tool_is_in_the_tour()
    {
        // On the UI thread like every test that touches the (global) UI language.
        return Ui.RunAsync(() =>
        {
            foreach (var language in (System.Globalization.CultureInfo[])[UiLanguage.English, UiLanguage.Czech])
            {
                Loc.Instance.SetCulture(language);
                foreach (var step in TourViewModel.Steps)
                {
                    foreach (var key in (string[])[$"Tour{step.Key}Title", $"Tour{step.Key}Text"])
                    {
                        Assert.False(Loc.Instance[key].StartsWith('#'), $"{key} ({language})");
                    }
                }
            }

            Loc.Instance.SetCulture(UiLanguage.English);
            Assert.Equal(TourViewModel.Steps.Count, TourViewModel.Steps.Select(s => s.Key).Distinct().Count());
            using var settings = new TempSettings(new AppSettings { ExifToolPath = "phototools-no-exiftool" });
            using var vm = new MainWindowViewModel(settings.Store, new AppearanceService());
            var toolIds = vm.Tools.Select(t => t.Tool.Id).ToHashSet();
            var touredTools = TourViewModel.Steps.Where(s => s.ToolId is not null).Select(s => s.ToolId!).ToHashSet();
            Assert.Equal(toolIds.Order(), touredTools.Order());
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task Every_step_outlines_a_visible_control_and_keeps_the_card_in_the_window()
    {
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.Czech);
            _folder.Create("a.jpg", "b.jpg");
            using var settings = new TempSettings(new AppSettings { BrowserFolder = _folder.Root, ExifToolPath = "phototools-no-exiftool", SelectedToolId = "rating", Language = AppLanguage.Czech });
            using var vm = new MainWindowViewModel(settings.Store, new AppearanceService());
            var window = new MainWindow { DataContext = vm, Width = 1300, Height = 850 };
            window.Show();
            try
            {
                await TestFolder.WaitForAsync(() => vm.Browser.Items.Count == 2);
                Avalonia.Headless.HeadlessWindowExtensions.KeyPressQwerty(window, Avalonia.Input.PhysicalKey.F1, Avalonia.Input.RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                Assert.True(vm.Tour.IsActive);
                var card = Avalonia.Controls.ControlExtensions.FindControl<Avalonia.Controls.Border>(window, "TourCard")!;
                var highlight = Avalonia.Controls.ControlExtensions.FindControl<Avalonia.Controls.Border>(window, "TourHighlight")!;
                var layer = Avalonia.Controls.ControlExtensions.FindControl<Avalonia.Controls.Canvas>(window, "TourLayer")!;
                do
                {
                    Dispatcher.UIThread.RunJobs();
                    window.PlaceTour();
                    var step = vm.Tour.Current;
                    if (step.ToolId is { } id)
                    {
                        Assert.Equal(id, vm.SelectedTool?.Tool.Id);
                    }

                    if (step.Target is { } target)
                    {
                        Assert.True(window.FindTourTarget(target) is not null, $"step {step.Key}: no visible control {target}");
                        Assert.True(highlight.IsVisible, step.Key);
                    }
                    else
                    {
                        Assert.False(highlight.IsVisible, step.Key);
                    }

                    var left = Avalonia.Controls.Canvas.GetLeft(card);
                    var top = Avalonia.Controls.Canvas.GetTop(card);
                    Assert.InRange(left, 0, layer.Bounds.Width - card.Bounds.Width + 0.5);
                    Assert.InRange(top, 0, layer.Bounds.Height - card.Bounds.Height + 0.5);
                    if (step.Key == "Filter")
                    {
                        Screenshots.Save(window, "tour-filter.png");
                    }
                    else if (step.Key == "Gps")
                    {
                        Screenshots.Save(window, "tour-gps.png");
                    }

                    vm.Tour.NextCommand.Execute(null);
                }
                while (vm.Tour.IsActive);

                Assert.Equal("rating", vm.SelectedTool?.Tool.Id);
                Assert.False(layer.IsVisible);
                Assert.True(settings.Store.Load().TourShown);
            }
            finally
            {
                window.Close();
                Loc.Instance.SetCulture(UiLanguage.English);
            }
        });
    }
}
