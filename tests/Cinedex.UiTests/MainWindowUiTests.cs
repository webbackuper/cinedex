using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Cinedex.App.Controls;
using Cinedex.App.ViewModels;
using Cinedex.Core.Titles;

namespace Cinedex.UiTests;

/// <summary>
/// Fenêtre principale pilotée comme par un utilisateur, sur un catalogue de 12 000 films : ouverture, défilement,
/// recherche au clavier, grille d'affiches à la souris et au clavier.
/// </summary>
public sealed class MainWindowUiTests(UiSession ui)
{
    private const int BigCatalog = 12_000;

    [Fact]
    public Task Actors_and_directors_take_the_place_of_the_posters() => ui.Run(() =>
    {
        using var catalog = new UiCatalog(30, people: true);
        var vm = catalog.ViewModel;
        vm.IsGridView = true;
        UiCatalog.Pump(200);
        var posters = catalog.Find<ScrollViewer>(s => s.Name == "PosterScroll");
        Assert.True(posters.IsEffectivelyVisible);

        // Lien « Acteurs » du bandeau gauche : la galerie remplace les affiches, la recherche a le focus.
        catalog.Find<Button>(b => b.Command == vm.OpenPeopleCommand).Command!.Execute(null);
        UiCatalog.Pump(300);
        Assert.False(posters.IsEffectivelyVisible);
        var search = catalog.Find<TextBox>(t => t.Name == "PeopleQueryBox");
        Assert.True(search.IsEffectivelyVisible);
        Assert.True(search.IsFocused);
        var cards = catalog.All<Button>().Where(b => b.Command == vm.SelectPersonCommand && b.IsEffectivelyVisible && b.Bounds.X >= 0).ToList();
        Assert.Contains(vm.PeopleBrowser!.People, p => p.Name == "Acteur 1");
        Assert.InRange(cards.Count, 6, 200);
        UiCatalog.Shot(catalog.Window, "acteurs");

        // Un clic : la personne dans le bandeau droit, sa carte marquée ; ses films y sont listés.
        cards[0].Command!.Execute(cards[0].CommandParameter);
        UiCatalog.Pump(300);
        Assert.True(vm.HasPersonPage);
        Assert.Contains(cards[0].Classes, c => c == "current");
        var personPanel = catalog.Find<ScrollViewer>(s => AutomationProperties.GetName(s) == "Fiche de la personne");
        Assert.True(personPanel.IsEffectivelyVisible);
        Assert.Contains(catalog.All<Button>(), b => b.Command == vm.ChoosePersonTitleCommand && b.IsEffectivelyVisible);
        UiCatalog.Shot(catalog.Window, "acteur-choisi");

        // Réalisateurs, puis retour aux affiches par le premier filtre de la bibliothèque, déjà choisi.
        vm.OpenDirectorsCommand.Execute(null);
        UiCatalog.Pump(200);
        Assert.Contains(vm.PeopleBrowser!.People, p => p.Name == "Réalisateur 1");
        Assert.DoesNotContain(vm.PeopleBrowser.People, p => p.Name == "Acteur 1");
        UiCatalog.Shot(catalog.Window, "realisateurs");
        var library = catalog.Find<ListBox>(l => l.Classes.Contains("nav"));
        library.RaiseEvent(new TappedEventArgs(InputElement.TappedEvent, new PointerEventArgs(InputElement.PointerReleasedEvent, library, null!, catalog.Window, default, 0, default, default)));
        UiCatalog.Pump(200);
        Assert.True(vm.IsTitlesView);
        Assert.True(posters.IsEffectivelyVisible);
    });

    [Fact]
    public Task Multiple_selection_shows_its_count_and_badges() => ui.Run(() =>
    {
        using var catalog = new UiCatalog(30);
        var vm = catalog.ViewModel;
        vm.IsGridView = true;
        UiCatalog.Pump(200);

        foreach (var title in vm.Titles.Take(3).ToList())
        {
            vm.SelectedTitles.Add(title);
        }

        UiCatalog.Pump(200);

        // Bandeau droit : le nombre de titres sélectionnés et leur liste.
        Assert.True(vm.HasMultiSelection);
        var label = catalog.Find<TextBlock>(t => t.Text == vm.SelectionLabel);
        Assert.True(label.IsEffectivelyVisible);

        // Chaque affiche sélectionnée porte sa croix dans un rond.
        var badges = catalog.All<Button>()
            .Where(b => b.Classes.Contains("selbadge") && b.IsEffectivelyVisible && b.FindAncestorOfType<PosterCard>() is { Bounds.X: >= 0 })
            .ToList();
        Assert.Equal(3, badges.Count);
        UiCatalog.Shot(catalog.Window, "selection-multiple");

        // La croix retire le titre de la sélection.
        badges[0].Command!.Execute(badges[0].CommandParameter);
        UiCatalog.Pump(100);
        Assert.Equal(2, vm.SelectedTitles.Count);
    });

    [Fact]
    public Task The_detail_panel_folds_against_the_right_edge_and_comes_back() => ui.Run(() =>
    {
        using var catalog = new UiCatalog(30);
        var vm = catalog.ViewModel;
        vm.IsGridView = true;
        UiCatalog.Pump(200);
        var grid = catalog.Find<Grid>(g => g.Name == "MainGrid");
        var detail = grid.ColumnDefinitions[^1];
        var posters = catalog.Find<ScrollViewer>(s => s.Name == "PosterScroll");
        var wide = posters.Bounds.Width;
        Assert.True(detail.ActualWidth >= MainWindowViewModel.MinDetailWidth);

        // Repliée : la fiche laisse presque toute la largeur aux affiches.
        vm.ToggleDetailCommand.Execute(null);
        UiCatalog.Pump(300);
        Assert.Equal(MainWindowViewModel.CollapsedDetailWidth, detail.ActualWidth);
        Assert.True(posters.Bounds.Width > wide + 200, $"affiches {posters.Bounds.Width} contre {wide}");
        UiCatalog.Shot(catalog.Window, "fiche-repliee");

        // Le bouton de la bande la rouvre à sa largeur précédente.
        var reopen = catalog.All<Button>().First(b => b.Command == vm.ToggleDetailCommand && b.IsEffectivelyVisible);
        reopen.Command!.Execute(null);
        UiCatalog.Pump(300);
        Assert.False(vm.DetailCollapsed);
        Assert.Equal(vm.DetailWidth, detail.ActualWidth);
        Assert.Equal(wide, posters.Bounds.Width);
        UiCatalog.Shot(catalog.Window, "fiche-ouverte");
    });

    [Fact]
    public Task Big_catalog_opens_quickly_and_only_visible_rows_exist() => ui.Run(() =>
    {
        using var catalog = new UiCatalog(BigCatalog);
        Assert.Equal(BigCatalog, catalog.ViewModel.Titles.Count);
        UiCatalog.Budget($"Ouverture de {BigCatalog} titres", catalog.OpenedIn, TimeSpan.FromSeconds(8));
        UiCatalog.Budget($"Liste de {BigCatalog} titres installée", catalog.ListedIn, TimeSpan.FromSeconds(10));

        // Vue liste : seules les lignes visibles sont créées.
        var list = catalog.Find<ListBox>(l => l.Classes.Contains("titles"));
        var rows = list.GetRealizedContainers().Count();
        UiCatalog.Report($"Lignes créées dans la liste : {rows}");
        Assert.InRange(rows, 1, 120);
        UiCatalog.Shot(catalog.Window, "liste-12000");

        // Vue affiches : grille virtualisée, quelques dizaines de cartes seulement.
        var watch = Stopwatch.StartNew();
        catalog.ViewModel.IsGridView = true;
        UiCatalog.Pump(300);
        var cards = catalog.All<PosterCard>().Count();
        UiCatalog.Report($"Passage en vue affiches : {watch.ElapsedMilliseconds} ms, {cards} cartes créées");
        Assert.InRange(cards, 1, 200);
        UiCatalog.Shot(catalog.Window, "affiches-12000");

        // Défilement jusqu'au bout : toujours peu de cartes.
        var scroll = catalog.Find<ScrollViewer>(s => s.Name == "PosterScroll");
        scroll.Offset = new Vector(0, scroll.Extent.Height);
        UiCatalog.Pump(300);
        Assert.InRange(catalog.All<PosterCard>().Count(), 1, 250);
    });

    [Fact]
    public Task Reloads_with_the_whole_big_catalog_selected_do_not_freeze_the_window() => ui.Run(() =>
    {
        using var catalog = new UiCatalog(BigCatalog);
        var vm = catalog.ViewModel;
        var list = catalog.Find<ListBox>(l => l.Classes.Contains("titles"));
        list.SelectAll();
        UiCatalog.Pump();
        Assert.Equal(BigCatalog, vm.SelectedTitles.Count);

        // Une action sur toute la sélection relit la liste et garde la sélection. La liste d'affichage y
        // cherchait chaque titre gardé en parcourant le catalogue : 1,4 s à 12 000 titres, 11 s à 50 000.
        vm.ToggleFavoriteCommand.Execute(null);
        UiCatalog.LongestJobUntil(() => !vm.ToggleFavoriteCommand.IsRunning);
        var watch = Stopwatch.StartNew();
        var longest = UiCatalog.LongestJobUntil(() => vm.ViewRefresh.IsCompleted);
        catalog.Settle();
        UiCatalog.Report($"Relecture après un favori sur {BigCatalog} titres sélectionnés : {watch.ElapsedMilliseconds} ms");
        Assert.All(vm.Titles, t => Assert.True(t.IsFavorite));
        Assert.Equal(BigCatalog, vm.SelectedTitles.Count);
        Assert.Equal(BigCatalog, list.Selection.Count);
        UiCatalog.Budget($"Fil d'interface retenu par la relecture qui garde {BigCatalog} titres sélectionnés", longest, TimeSpan.FromMilliseconds(500));

        // Un autre tri relit la liste et laisse la sélection, comme avant ; la liste d'affichage cherchait aussi
        // les titres qu'elle avait sélectionnés dans la nouvelle liste.
        watch.Restart();
        vm.SelectedSort = vm.Sorts[1];
        longest = UiCatalog.LongestJobUntil(() => vm.ViewRefresh.IsCompleted);
        catalog.Settle();
        UiCatalog.Report($"Autre tri avec {BigCatalog} titres sélectionnés : {watch.ElapsedMilliseconds} ms");
        Assert.Empty(vm.SelectedTitles);
        Assert.Equal(0, list.Selection.Count);
        UiCatalog.Budget($"Fil d'interface retenu par un autre tri avec {BigCatalog} titres sélectionnés", longest, TimeSpan.FromMilliseconds(500));
    });

    [Fact]
    public Task Marking_a_favorite_in_a_big_catalog_updates_only_that_line() => ui.Run(() =>
    {
        using var catalog = new UiCatalog(BigCatalog);
        var vm = catalog.ViewModel;
        vm.SelectedTitles.Add(vm.Titles[10]);
        var id = vm.Titles[10].Id;
        var before = vm.Titles[10].IsFavorite;

        var watch = Stopwatch.StartNew();
        vm.ToggleFavoriteCommand.Execute(null);
        UiCatalog.Pump();
        Assert.Equal(!before, vm.Titles.Single(t => t.Id == id).IsFavorite);
        Assert.Equal(BigCatalog, vm.Titles.Count);
        // Ce qu'on garde ici, c'est qu'une seule ligne soit relue, non une vitesse absolue : relire les
        // 12 000 prendrait des secondes.
        UiCatalog.Budget($"Favori sur une ligne parmi {BigCatalog}", watch.Elapsed, TimeSpan.FromMilliseconds(1_500));
    });

    [Fact]
    public Task Selecting_everything_in_a_big_catalog_is_quick() => ui.Run(() =>
    {
        using var catalog = new UiCatalog(BigCatalog);
        var vm = catalog.ViewModel;
        var list = catalog.Find<ListBox>(l => l.Classes.Contains("titles"));
        list.Focus();
        UiCatalog.Pump();

        // Ce que fait Ctrl+A : la liste sélectionne tout, puis verse les titres dans la sélection un par un.
        var watch = Stopwatch.StartNew();
        list.SelectAll();
        UiCatalog.Pump();
        watch.Stop();

        Assert.Equal(BigCatalog, vm.SelectedIdSet.Count);
        Assert.True(vm.HasMultiSelection);
        // Le coût doit rester proportionnel au nombre de titres : il était quadratique, environ trois secondes ici.
        UiCatalog.Budget($"Tout sélectionner parmi {BigCatalog}", watch.Elapsed, TimeSpan.FromMilliseconds(1_500));
    });

    [Fact]
    public Task Changing_the_filter_of_a_big_catalog_returns_at_once() => ui.Run(() =>
    {
        using var catalog = new UiCatalog(BigCatalog);
        var vm = catalog.ViewModel;

        var watch = Stopwatch.StartNew();
        vm.SelectedFilter = vm.Filters.Single(f => f.Value == QuickFilter.Movies);
        watch.Stop();
        var blocked = watch.Elapsed;

        catalog.Settle();
        Assert.All(vm.Titles, t => Assert.Equal(TitleKind.Movie, t.Kind));
        // Ce qui compte : le temps pendant lequel la fenêtre ne répond pas, pas celui de la requête.
        UiCatalog.Budget($"Fil d'interface retenu par un changement de filtre sur {BigCatalog}", blocked, TimeSpan.FromMilliseconds(100));
    });

    [Fact]
    public Task Typing_in_the_search_box_filters_the_list() => ui.RunAsync(async () =>
    {
        using var catalog = new UiCatalog(2_000);
        var box = catalog.Find<TextBox>(t => t.Name == "SearchBox");
        catalog.Window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control);
        UiCatalog.Pump();
        Assert.True(box.IsFocused, "Ctrl+F place le curseur dans la recherche");

        catalog.Window.KeyTextInput("Retour");
        await UiCatalog.Wait(700);

        var titles = catalog.ViewModel.Titles;
        Assert.Equal("Retour", box.Text);
        Assert.Equal("Retour", catalog.ViewModel.SearchText);
        Assert.NotEmpty(titles);
        Assert.True(titles.Count < 2_000, $"{titles.Count} titres après la recherche");
        Assert.All(titles, t => Assert.Contains("retour", (t.Title + " " + t.Overview).ToLowerInvariant(), StringComparison.Ordinal));
        UiCatalog.Shot(catalog.Window, "recherche");

        // Échap efface la recherche.
        catalog.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await UiCatalog.Wait(700);
        Assert.Equal(2_000, catalog.ViewModel.Titles.Count);
    });

    /// <summary>
    /// Sur un gros catalogue, la frappe ne doit pas attendre la base : chaque lettre est rendue tout de suite,
    /// la liste suit après la pause de saisie.
    /// </summary>
    [Fact]
    public Task Typing_stays_responsive_on_a_big_catalogue() => ui.RunAsync(async () =>
    {
        using var catalog = new UiCatalog(8_000);
        var box = catalog.Find<TextBox>(t => t.Name == "SearchBox");
        catalog.Window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control);
        UiCatalog.Pump();

        // Chaque lettre doit revenir à l'écran sans attendre la recherche.
        var slowest = 0L;
        foreach (var letter in "retour")
        {
            var watch = Stopwatch.StartNew();
            catalog.Window.KeyTextInput(letter.ToString());
            UiCatalog.Pump();
            slowest = Math.Max(slowest, watch.ElapsedMilliseconds);
        }

        UiCatalog.Report($"Frappe sur 8 000 titres : lettre la plus lente {slowest} ms");
        Assert.True(slowest < 150, $"une lettre a bloqué l'interface {slowest} ms");

        // La liste arrive après la pause de saisie.
        await UiCatalog.Wait(1_500);
        Assert.Equal("retour", catalog.ViewModel.SearchText);
        Assert.NotEmpty(catalog.ViewModel.Titles);
        Assert.True(catalog.ViewModel.Titles.Count < 8_000, $"{catalog.ViewModel.Titles.Count} titres");
    });

    [Fact]
    public Task Posters_are_selected_with_the_mouse_and_the_keyboard() => ui.Run(() =>
    {
        using var catalog = new UiCatalog(300);
        var vm = catalog.ViewModel;
        vm.IsGridView = true;
        UiCatalog.Pump(200);

        // Clic sur la deuxième affiche.
        var second = catalog.All<PosterCard>().First(c => c.DataContext is TitleSummary t && t.Id == vm.Titles[1].Id);
        var point = second.TranslatePoint(new Point(40, 40), catalog.Window)!.Value;
        catalog.Window.MouseDown(point, MouseButton.Left);
        catalog.Window.MouseUp(point, MouseButton.Left);
        UiCatalog.Pump();
        Assert.Equal(vm.Titles[1].Id, Assert.Single(vm.SelectedTitles).Id);
        Assert.True(second.IsSelected);
        Assert.Equal(vm.Titles[1].Id, vm.Record.Detail?.Id);

        // Flèche droite, puis flèche bas (une rangée plus loin), puis Maj+flèche gauche (deux titres).
        catalog.Window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        UiCatalog.Pump();
        Assert.Equal(vm.Titles[2].Id, Assert.Single(vm.SelectedTitles).Id);

        catalog.Window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        UiCatalog.Pump();
        var index = vm.Titles.IndexOf(Assert.Single(vm.SelectedTitles));
        Assert.True(index > 2, $"une rangée plus bas : rang {index}");

        catalog.Window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.Shift);
        UiCatalog.Pump();
        Assert.Equal(2, vm.SelectedTitles.Count);

        // Ctrl+clic ajoute un titre à la sélection.
        var first = catalog.All<PosterCard>().First(c => c.DataContext is TitleSummary t && t.Id == vm.Titles[0].Id);
        var firstPoint = first.TranslatePoint(new Point(40, 40), catalog.Window)!.Value;
        catalog.Window.MouseDown(firstPoint, MouseButton.Left, RawInputModifiers.Control);
        catalog.Window.MouseUp(firstPoint, MouseButton.Left, RawInputModifiers.Control);
        UiCatalog.Pump();
        Assert.Equal(3, vm.SelectedTitles.Count);
        UiCatalog.Shot(catalog.Window, "affiches-selection");
    });

    [Fact]
    public Task Seen_filter_from_the_sidebar_reduces_the_list() => ui.Run(() =>
    {
        using var catalog = new UiCatalog(1_000);
        var vm = catalog.ViewModel;
        vm.SelectedFilter = vm.Filters.Single(f => f.Value == QuickFilter.Seen);

        // La fenêtre rend la main tout de suite : la liste n'est pas encore relue, et c'est voulu.
        Assert.Equal(1_000, vm.Titles.Count);
        catalog.Settle();

        Assert.NotEmpty(vm.Titles);
        Assert.All(vm.Titles, t => Assert.True(t.IsSeen));
        Assert.True(vm.Titles.Count < 1_000);
    });

    [Fact]
    public Task Several_view_changes_in_a_row_end_on_the_last_one() => ui.Run(() =>
    {
        using var catalog = new UiCatalog(1_000);
        var vm = catalog.ViewModel;

        // Trois changements dans la même foulée : seul le dernier état doit se retrouver à l'écran.
        vm.SelectedFilter = vm.Filters.Single(f => f.Value == QuickFilter.Seen);
        vm.SelectedFilter = vm.Filters.Single(f => f.Value == QuickFilter.Favorites);
        vm.SortDescending = true;
        catalog.Settle();

        Assert.NotEmpty(vm.Titles);
        Assert.All(vm.Titles, t => Assert.True(t.IsFavorite));
        var titles = vm.Titles.Select(t => t.Title.ToLowerInvariant()).ToList();
        Assert.Equal(titles.OrderByDescending(t => t, StringComparer.Ordinal), titles);

        // Une action qui relit tout pendant qu'une relecture de vue est en route : elle relit aussi en arrière-plan,
        // et la liste finit sur l'état demandé en dernier (tri croissant), pas sur un résultat dépassé.
        vm.SortDescending = false;
        vm.ReloadCommand.Execute(null);
        catalog.Settle();
        titles = vm.Titles.Select(t => t.Title.ToLowerInvariant()).ToList();
        Assert.All(vm.Titles, t => Assert.True(t.IsFavorite));
        Assert.Equal(titles.Order(StringComparer.Ordinal), titles);
    });

    [Fact]
    public Task An_action_message_survives_the_list_reload_it_started() => ui.Run(() =>
    {
        using var catalog = new UiCatalog(1_000);
        var vm = catalog.ViewModel;

        // Sans message entre-temps : la relecture annonce le nombre de titres.
        vm.Status = "rien";
        vm.ReloadCommand.Execute(null);
        catalog.Settle();
        Assert.Equal("1000 titre(s) dans le catalogue", vm.Status);

        // Une action relit la liste puis affiche ce qu'elle a fait (« 3 titre(s) supprimé(s) ») : la relecture,
        // qui finit plus tard en arrière-plan, ne remplace pas ce message par le compte des titres.
        vm.SelectedTitles.Add(vm.Titles[5]);
        var kept = vm.Titles[5].Id;
        vm.ReloadCommand.Execute(null);
        vm.Status = "Message de l'action";
        catalog.Settle();
        Assert.Equal("Message de l'action", vm.Status);
        Assert.Equal(kept, Assert.Single(vm.SelectedTitles).Id);
        Assert.Equal(1_000, vm.Titles.Count);
    });

    [Fact]
    public Task The_home_page_shows_its_bands_and_goes_back_to_the_list() => ui.RunAsync(async () =>
    {
        using var catalog = new UiCatalog(200);
        var vm = catalog.ViewModel;

        await vm.ShowHomeCommand.ExecuteAsync(null);
        UiCatalog.Pump();
        Assert.True(vm.IsHomeView);
        Assert.NotEmpty(vm.Home!.Bands);
        UiCatalog.Shot(catalog.Window, "accueil");

        vm.SelectedFilter = vm.Filters.Single(f => f.Value == QuickFilter.Movies);
        catalog.Settle();
        Assert.False(vm.IsHomeView);
        Assert.True(vm.IsTitlesView);
    });

    [Fact]
    public Task Detail_panel_shows_the_genres_between_the_buttons_and_the_ratings() => ui.Run(() =>
    {
        using var catalog = new UiCatalog(50);
        var vm = catalog.ViewModel;
        vm.SelectedTitles.Add(vm.Titles[3]);
        UiCatalog.Pump(100);

        var expected = catalog.Titles.GenreLabels(vm.Titles[3].Id);
        Assert.NotEmpty(expected);
        Assert.Equal(expected, vm.Record.DetailGenres);

        // Pastilles affichées dans la fiche, après la rangée de boutons et avant les notes.
        var genres = catalog.Find<ItemsControl>(c => Avalonia.Automation.AutomationProperties.GetName(c) == "Genres");
        Assert.True(genres.IsEffectivelyVisible);
        var panel = Assert.IsType<StackPanel>(genres.Parent);
        var index = panel.Children.IndexOf(genres);
        Assert.IsType<WrapPanel>(panel.Children[index - 1]);
        Assert.Equal(vm.Record.Detail, panel.Children[index + 1].DataContext);
        UiCatalog.Shot(catalog.Window, "fiche-genres");

        // Plus de genres quand rien n'est sélectionné.
        vm.SelectedTitles.Clear();
        UiCatalog.Pump();
        Assert.Empty(vm.Record.DetailGenres);
    });

    [Fact]
    public Task Widening_the_detail_panel_reflows_the_poster_grid() => ui.Run(() =>
    {
        using var catalog = new UiCatalog(300);
        var vm = catalog.ViewModel;
        vm.IsGridView = true;
        UiCatalog.Pump(300);

        int PostersPerRow()
        {
            var cards = catalog.All<PosterCard>().Where(c => c.IsEffectivelyVisible && c.Bounds.X >= 0).ToList(); // les cartes recyclées sont rangées hors champ
            var top = cards.Min(c => c.Bounds.Y);
            return cards.Count(c => Math.Abs(c.Bounds.Y - top) < 1);
        }

        // Les affiches remplissent toute la largeur : la dernière de la rangée touche le bord droit de la grille.
        void AssertRowIsFilled()
        {
            var repeater = catalog.Find<ItemsRepeater>(r => r.Name == "PosterGrid");
            var cards = catalog.All<PosterCard>().Where(c => c.IsEffectivelyVisible && c.Bounds.X >= 0).ToList(); // les cartes recyclées sont rangées hors champ
            var top = cards.Min(c => c.Bounds.Y);
            var right = cards.Where(c => Math.Abs(c.Bounds.Y - top) < 1).Max(c => c.Bounds.Right);
            Assert.InRange(repeater.Bounds.Width - right, 0, PostersPerRow());
            Assert.All(cards, c => Assert.True(c.Bounds.Width >= 172, $"carte de {c.Bounds.Width} px"));
        }

        AssertRowIsFilled();
        var detail = catalog.Find<GridSplitter>(s => s.Name == "DetailSplitter");
        Assert.Equal("Largeur de la fiche", Avalonia.Automation.AutomationProperties.GetName(detail));
        var before = PostersPerRow();

        // Fiche élargie : la liste perd des colonnes d'affiches, sans rien couper.
        vm.DetailWidth = 700;
        UiCatalog.Pump(300);
        var grid = Assert.IsType<Grid>(detail.Parent);
        Assert.Equal(700, grid.ColumnDefinitions[^1].ActualWidth, 0.5);
        var after = PostersPerRow();
        UiCatalog.Report($"Affiches par rangée : {before} avec la fiche par défaut, {after} avec une fiche de 700 px");
        Assert.True(after < before, $"{before} puis {after} affiches par rangée");
        AssertRowIsFilled();
        UiCatalog.Shot(catalog.Window, "fiche-large");

        // La liste garde au moins 380 px même si la fenêtre rétrécit.
        catalog.Window.Width = 1000;
        UiCatalog.Pump(300);
        Assert.True(grid.ColumnDefinitions[1].ActualWidth >= 379, $"liste {grid.ColumnDefinitions[1].ActualWidth} px");
        Assert.True(PostersPerRow() >= 1);
        AssertRowIsFilled();

        // Retour à la largeur par défaut : autant d'affiches qu'au départ.
        catalog.Window.Width = 1600;
        vm.DetailWidth = Cinedex.App.ViewModels.MainWindowViewModel.DefaultDetailWidth;
        UiCatalog.Pump(300);
        Assert.Equal(before, PostersPerRow());
    });
}
