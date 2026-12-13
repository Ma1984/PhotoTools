using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using PhotoTools.App.Services;
using PhotoTools.App.ViewModels;
using PhotoTools.App.Views;

namespace PhotoTools.App;

public sealed class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            MapSetup.Configure();
            var viewModel = new MainWindowViewModel();
            var window = new MainWindow { DataContext = viewModel };
            desktop.MainWindow = window;
            if (viewModel.Tour.ShouldStartAutomatically)
            {
                // First start: the guided tour, once the window has its layout.
                window.Opened += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(viewModel.Tour.Start, Avalonia.Threading.DispatcherPriority.Background);
            }

            // In the background, at most once a day and only when enabled in the settings.
            _ = viewModel.Updates.CheckAtStartAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
