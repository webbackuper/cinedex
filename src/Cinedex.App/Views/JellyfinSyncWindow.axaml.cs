using Avalonia.Controls;
using Avalonia.Interactivity;
using Cinedex.App.ViewModels;

namespace Cinedex.App.Views;

public sealed partial class JellyfinSyncWindow : Window
{
    public JellyfinSyncWindow() => InitializeComponent();

    protected override void OnClosed(EventArgs e)
    {
        (DataContext as JellyfinSyncViewModel)?.Dispose();
        base.OnClosed(e);
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close();
}
