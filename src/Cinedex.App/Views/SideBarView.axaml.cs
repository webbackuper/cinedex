using Avalonia.Controls;
using Avalonia.Input;
using Cinedex.App.ViewModels;

namespace Cinedex.App.Views;

/// <summary>Bandeau gauche : catalogue, vues, listes, disques, galeries ; replié en rail quand la fenêtre est étroite.</summary>
public sealed partial class SideBarView : UserControl
{
    public SideBarView() => InitializeComponent();

    private void OnLibraryTapped(object? sender, TappedEventArgs e) => (DataContext as MainWindowViewModel)?.LeaveSideViews();
}
