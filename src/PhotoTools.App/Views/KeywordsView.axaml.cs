using Avalonia.Controls;
using Avalonia.Input;
using PhotoTools.App.ViewModels;

namespace PhotoTools.App.Views;

public sealed partial class KeywordsView : UserControl
{
    public KeywordsView()
    {
        InitializeComponent();
        LibraryTree.DoubleTapped += OnLibraryDoubleTapped;
    }

    /// <summary>Double-click on a library keyword assigns it to the selection (as in Lightroom's keyword list).</summary>
    private void OnLibraryDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is KeywordsViewModel vm && vm.SelectedNode is { } node)
        {
            vm.AssignNodeCommand.Execute(node);
            e.Handled = true;
        }
    }
}
