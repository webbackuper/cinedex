using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Cinedex.UiTests;

/// <summary>Ctrl+Z hors d'un champ de saisie annule la dernière opération en masse, après une confirmation explicite.</summary>
public sealed class UndoUiTests(UiSession ui)
{
    [Fact]
    public Task Ctrl_z_outside_a_text_field_undoes_the_last_bulk_operation_after_confirmation() => ui.RunAsync(async () =>
    {
        using var catalog = new UiCatalog(30, undo: true);
        var vm = catalog.ViewModel;
        foreach (var title in vm.Titles.Take(10).ToList())
        {
            vm.SelectedTitles.Add(title);
        }

        var ids = vm.SelectedTitles.Select(t => t.Id).ToList();
        var favoritesBefore = ids.Count(id => catalog.Titles.Get(id)!.IsFavorite);
        vm.ToggleFavoriteCommand.Execute(null);
        UiCatalog.Pump();
        Assert.True(vm.CanUndo);

        // Dans la recherche, Ctrl+Z reste l'annulation de la saisie : aucune confirmation ne s'ouvre.
        var search = catalog.Find<TextBox>(t => t.Name == "SearchBox");
        search.Focus();
        catalog.Window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        UiCatalog.Pump();
        Assert.Empty(catalog.Window.OwnedWindows);

        // Dans la liste : la confirmation dit ce qui ne revient pas, puis l'opération est annulée.
        catalog.Find<ListBox>(l => l.Classes.Contains("titles")).Focus();
        catalog.Window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        await UiCatalog.Wait(100);
        var confirm = Assert.Single(catalog.Window.OwnedWindows);
        Assert.Contains(confirm.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains("NFO", StringComparison.Ordinal) == true);
        var ok = confirm.GetVisualDescendants().OfType<Button>().Single(b => b.IsDefault);
        ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await UiCatalog.Wait(150);

        Assert.Equal(favoritesBefore, ids.Count(id => catalog.Titles.Get(id)!.IsFavorite));
        Assert.False(vm.CanUndo);
    });
}
