using Avalonia.Controls;
using Avalonia.Input;
using Cinedex.App.ViewModels;

namespace Cinedex.App.Views;

/// <summary>Galerie des acteurs ou des réalisateurs (liens du bandeau gauche) : recherche, vignettes, fiche d'une personne.</summary>
public sealed partial class PeopleGalleryView : UserControl
{
    public PeopleGalleryView() => InitializeComponent();

    /// <summary>Met le focus dans la recherche de la galerie, à son ouverture.</summary>
    public void FocusQuery() => PeopleQueryBox.Focus();

    /// <summary>Double-clic sur une personne de la galerie : sa fiche complète, comme avant.</summary>
    private void OnPersonDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && sender is Control { DataContext: Cinedex.Core.People.PersonSummary person })
        {
            vm.OpenBrowsedPersonCommand.Execute(person);
        }
    }
}
