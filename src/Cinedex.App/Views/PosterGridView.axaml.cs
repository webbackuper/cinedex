using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Cinedex.App.ViewModels;

namespace Cinedex.App.Views;

/// <summary>Vue affiches : grille virtualisée, cartes élargies pour remplir la rangée, sélection à la souris et au clavier.</summary>
public sealed partial class PosterGridView : UserControl
{
    public PosterGridView()
    {
        InitializeComponent();
        PosterGrid.SizeChanged += (_, e) => FitPosters(e.NewSize.Width);
    }

    // Affiche de base : carte de 172 × 300 px, image de 156 × 234 px (rapport 2:3), 8 px entre les cartes.
    private const double PosterMinWidth = 172;
    private const double PosterMinHeight = 300;
    private const double PosterImageMinHeight = 234;
    private const double PosterSpacing = 8;

    private Avalonia.Layout.UniformGridLayout PosterLayout => (Avalonia.Layout.UniformGridLayout)PosterGrid.Layout!;

    /// <summary>
    /// Autant de colonnes que la largeur en permet avec des cartes d'au moins 172 px, puis les cartes s'élargissent
    /// pour remplir la rangée ; l'image garde son rapport 2:3, donc la carte grandit aussi en hauteur.
    /// </summary>
    private void FitPosters(double width)
    {
        if (width <= 0)
        {
            return;
        }

        var columns = Math.Max(1, (int)((width + PosterSpacing) / (PosterMinWidth + PosterSpacing)));
        // Un demi-pixel de marge : la grille doit retrouver exactement le même nombre de colonnes.
        var cardWidth = Math.Floor((width - (PosterSpacing * (columns - 1))) / columns) - 0.5;
        cardWidth = Math.Max(PosterMinWidth, cardWidth);
        var extra = (cardWidth - PosterMinWidth) * 1.5;
        if (Math.Abs(cardWidth - PosterLayout.MinItemWidth) < 0.1)
        {
            return;
        }

        PosterGrid.Resources["PosterCardWidth"] = cardWidth;
        PosterGrid.Resources["PosterImageHeight"] = PosterImageMinHeight + extra;
        PosterLayout.MinItemWidth = cardWidth;
        PosterLayout.MinItemHeight = PosterMinHeight + extra;
    }

    /// <summary>Clic sur une affiche : sélection (Ctrl pour ajouter ou retirer, Maj pour une plage).</summary>
    private void OnPosterPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || sender is not Control { DataContext: Cinedex.Core.Titles.TitleSummary title } ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var toggle = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        vm.SelectInGrid(vm.Titles.IndexOf(title), toggle, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        PosterScroll.Focus();
    }

    /// <summary>
    /// Clavier dans la grille d'affiches : flèches (Maj pour étendre), Début, Fin, pages, Entrée pour ouvrir la fiche,
    /// Suppr pour supprimer, Ctrl+A pour tout sélectionner.
    /// </summary>
    private void OnGridKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        var columns = Math.Max(1, (int)((PosterGrid.Bounds.Width + PosterSpacing) / (PosterLayout.MinItemWidth + PosterSpacing)));
        var rows = Math.Max(1, (int)(PosterScroll.Viewport.Height / (PosterLayout.MinItemHeight + PosterSpacing)));
        var extend = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        int? delta = e.Key switch
        {
            Key.Left => -1,
            Key.Right => 1,
            Key.Up => -columns,
            Key.Down => columns,
            Key.PageUp => -columns * rows,
            Key.PageDown => columns * rows,
            Key.Home => int.MinValue / 2,
            Key.End => int.MaxValue / 2,
            _ => null,
        };
        if (delta is { } move)
        {
            var index = vm.MoveInGrid(move, extend);
            if (index >= 0 && PosterGrid.GetOrCreateElement(index) is { } element)
            {
                element.BringIntoView();
            }

            e.Handled = true;
        }
        else if (e.Key == Key.Enter && vm.EditCommand.CanExecute(null))
        {
            vm.EditCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Delete && vm.DeleteCommand.CanExecute(null))
        {
            vm.DeleteCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.A && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            vm.SelectInGrid(0, toggle: false, extend: false);
            vm.SelectInGrid(vm.Titles.Count - 1, toggle: false, extend: true);
            e.Handled = true;
        }
    }

    private void OnPosterDoubleTapped(object? sender, RoutedEventArgs e) => TitleListView.OpenOnDoubleTap(DataContext, e);
}
