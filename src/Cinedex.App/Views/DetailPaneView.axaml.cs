using Avalonia.Controls;
using Avalonia.Interactivity;
using Cinedex.App.Services;
using Cinedex.App.ViewModels;

namespace Cinedex.App.Views;

/// <summary>Fiche du bandeau droit : titre choisi, sélection multiple, page d'une personne.</summary>
public sealed partial class DetailPaneView : UserControl
{
    public DetailPaneView() => InitializeComponent();

    private void OnOpenPersonTmdb(object? sender, RoutedEventArgs e) => WebLinks.Open((DataContext as MainWindowViewModel)?.PersonPage?.TmdbUrl);

    private void OnOpenPersonImdb(object? sender, RoutedEventArgs e) => WebLinks.Open((DataContext as MainWindowViewModel)?.PersonPage?.ImdbUrl);
}
