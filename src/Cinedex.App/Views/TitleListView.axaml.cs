using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Cinedex.App.ViewModels;

namespace Cinedex.App.Views;

/// <summary>Vue liste : une ligne par titre, sélection multiple, actions au survol.</summary>
public sealed partial class TitleListView : UserControl
{
    public TitleListView() => InitializeComponent();

    private void OnListDoubleTapped(object? sender, RoutedEventArgs e) => OpenOnDoubleTap(DataContext, e);

    /// <summary>Double-clic sur un titre (liste ou affiches) : ouvre sa fiche.</summary>
    internal static void OpenOnDoubleTap(object? dataContext, RoutedEventArgs e)
    {
        // Deux clics rapprochés sur un bouton d'action de la ligne (vu, favori) ne sont pas un double-clic sur le film.
        if (e.Source is Visual source && source.GetSelfAndVisualAncestors().OfType<Button>().Any())
        {
            return;
        }

        if (dataContext is MainWindowViewModel vm && vm.EditCommand.CanExecute(null))
        {
            vm.EditCommand.Execute(null);
        }
    }
}
