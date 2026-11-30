using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Cinedex.App.Views;

public sealed partial class WebShowcaseWindow : Window
{
    public WebShowcaseWindow() => InitializeComponent();

    private void OnClose(object? sender, RoutedEventArgs e) => Close();
}
