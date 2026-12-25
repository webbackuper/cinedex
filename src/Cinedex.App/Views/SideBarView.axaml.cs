using Avalonia.Controls;
using Avalonia.Input;
using Cinedex.App.ViewModels;

namespace Cinedex.App.Views;

/// <summary>Bandeau gauche : catalogue, vues, listes, disques, galeries ; replié en rail quand la fenêtre est étroite.</summary>
public sealed partial class SideBarView : UserControl
{
    public SideBarView() => InitializeComponent();

    /// <summary>
    /// Clic sur un filtre de la bibliothèque : la liste des titres revient, même si le filtre était déjà choisi,
    /// qu'on vienne de la galerie des personnes ou d'un disque.
    /// </summary>
    private void OnLibraryTapped(object? sender, TappedEventArgs e) => (DataContext as MainWindowViewModel)?.LeaveSideViews();
}
