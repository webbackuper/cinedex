using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Cinedex.Core.Titles;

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
        catalog.FocusTitleList();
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

    /// <summary>
    /// Une opération en masse avec annulation, puis son annulation, sur un catalogue de 5 000 titres entièrement sélectionné :
    /// la copie d'avant et l'opération ne retiennent pas le fil d'interface (environ 2 s avant le lot 4).
    /// </summary>
    [Fact]
    public Task A_big_undoable_operation_and_its_undo_leave_the_window_responsive() => ui.RunAsync(async () =>
    {
        using var catalog = new UiCatalog(5_000, undo: true);
        var vm = catalog.ViewModel;
        var list = catalog.Find<ListBox>(l => l.Classes.Contains("titles"));
        list.SelectAll();
        UiCatalog.Pump();

        var ids = vm.SelectedTitles.Select(t => t.Id).ToList();
        int Favorites() => catalog.Titles.Query(new TitleQuery { Ids = ids }).Count(t => t.IsFavorite);
        var before = Favorites();
        Assert.True(before < ids.Count);

        var watch = Stopwatch.StartNew();
        vm.ToggleFavoriteCommand.Execute(null);
        var longest = watch.Elapsed;
        longest = Max(longest, UiCatalog.LongestJobUntil(() => !vm.ToggleFavoriteCommand.IsRunning));
        var total = watch.Elapsed;
        watch.Restart();
        var install = UiCatalog.LongestJobUntil(() => vm.ViewRefresh.IsCompleted);
        catalog.Settle();
        var reread = watch.Elapsed;
        Assert.Equal(ids.Count, Favorites());
        Assert.True(vm.CanUndo);
        UiCatalog.Report($"Favori sur 5000 titres avec annulation : {total.TotalMilliseconds:0} ms en tout");
        UiCatalog.Budget("Fil d'interface retenu par une opération annulable sur 5000 titres", longest, TimeSpan.FromMilliseconds(300));

        // La liste relue garde les 5 000 titres sélectionnés : près de deux minutes avant le lot 4 (5 000 lignes
        // remplacées une à une, puis la sélection remise titre par titre).
        UiCatalog.Budget("Relecture de la liste avec 5000 titres sélectionnés", reread, TimeSpan.FromMilliseconds(5_000));
        UiCatalog.Budget("Fil d'interface retenu par l'installation de la liste relue (5000 sélectionnés)", install, TimeSpan.FromMilliseconds(1_000));

        catalog.FocusTitleList();
        vm.UndoLastCommand.Execute(null);
        await UiCatalog.Wait(100);
        var confirm = Assert.Single(catalog.Window.OwnedWindows);
        var ok = confirm.GetVisualDescendants().OfType<Button>().Single(b => b.IsDefault);
        watch.Restart();
        ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        longest = watch.Elapsed;
        longest = Max(longest, UiCatalog.LongestJobUntil(() => !vm.UndoLastCommand.IsRunning));
        total = watch.Elapsed;
        watch.Restart();
        install = UiCatalog.LongestJobUntil(() => vm.ViewRefresh.IsCompleted);
        catalog.Settle();
        reread = watch.Elapsed;
        Assert.Equal(before, Favorites());
        Assert.False(vm.CanUndo);
        UiCatalog.Report($"Annulation sur 5000 titres : {total.TotalMilliseconds:0} ms en tout");
        UiCatalog.Budget("Fil d'interface retenu par l'annulation de 5000 titres", longest, TimeSpan.FromMilliseconds(300));
        UiCatalog.Budget("Relecture de la liste après l'annulation de 5000 titres", reread, TimeSpan.FromMilliseconds(5_000));
        UiCatalog.Budget("Fil d'interface retenu par l'installation de la liste relue après l'annulation", install, TimeSpan.FromMilliseconds(1_000));
    });

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
}
