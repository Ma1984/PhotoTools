using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using PhotoTools.App.ViewModels;

namespace PhotoTools.App.Views;

/// <summary>Log window; keeps the newest line in view.</summary>
public sealed partial class LogWindow : Window
{
    private LogViewModel? _subscribed;

    public LogWindow()
    {
        InitializeComponent();
        Closed += (_, _) => Unsubscribe();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Unsubscribe();
        _subscribed = DataContext as LogViewModel;
        if (_subscribed is { } log)
        {
            log.Lines.CollectionChanged += OnLogChanged;
            if (log.Lines.Count > 0)
            {
                Dispatcher.UIThread.Post(() => LogList.ScrollIntoView(log.Lines[^1]), DispatcherPriority.Background);
            }
        }
    }

    private void Unsubscribe()
    {
        if (_subscribed is not null)
        {
            _subscribed.Lines.CollectionChanged -= OnLogChanged;
            _subscribed = null;
        }
    }

    private async void OnCopyAll(object? sender, RoutedEventArgs e)
    {
        if (_subscribed is { } log && Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(string.Join(Environment.NewLine, log.Lines));
        }
    }

    private void OnLogChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action != NotifyCollectionChangedAction.Add || e.NewItems is not { Count: > 0 } added)
        {
            return;
        }

        var last = added[^1];
        Dispatcher.UIThread.Post(() => LogList.ScrollIntoView(last!), DispatcherPriority.Background);
    }
}
