using Cinedex.App.ViewModels;
using Cinedex.Core;
using Cinedex.Core.Titles;
using Cinedex.Data;

namespace Cinedex.Tests;

public sealed class CatalogTests
{
    [Fact]
    public void Catalogs_are_independent_and_current_is_remembered()
    {
        using var temp = new TempDirectory();
        var paths = new AppPaths(temp.Path, isPortable: false);
        var manager = new CatalogManager(paths);

        Assert.Equal(AppPaths.DefaultCatalogName, manager.Current);
        var films = manager.Create("Films");
        var series = manager.Create("Séries TV");
        new TitleRepository(new CatalogDatabase(manager.DatabasePath(films))).Add(new NewTitle(TitleKind.Movie, "Heat", 1995));

        Assert.Equal(["Films", "Séries TV"], manager.List().Select(c => c.Name));
        Assert.Equal(0, new TitleRepository(new CatalogDatabase(manager.DatabasePath(series))).Count());
        Assert.Throws<InvalidOperationException>(() => manager.Create("Films"));

        manager.SetCurrent(series);
        Assert.Equal("Séries TV", new CatalogManager(paths).Current);
    }

    [Fact]
    public void Open_catalog_cannot_be_renamed_or_removed_and_removal_keeps_a_copy()
    {
        using var temp = new TempDirectory();
        var manager = new CatalogManager(new AppPaths(temp.Path, isPortable: false));
        manager.Create("A");
        manager.Create("B");

        Assert.Throws<InvalidOperationException>(() => manager.Remove("A", openCatalog: "A"));
        Assert.Throws<InvalidOperationException>(() => manager.Rename("A", "C", openCatalog: "A"));

        Assert.Equal("C", manager.Rename("B", "C", openCatalog: "A"));
        var copy = manager.Remove("C", openCatalog: "A");

        Assert.True(File.Exists(Path.Combine(copy, "cinedex.db")));
        Assert.Equal(["A"], manager.List().Select(c => c.Name));
    }

    [Fact]
    public void Creating_a_catalog_copies_settings_and_opens_it()
    {
        using var temp = new TempDirectory();
        var manager = new CatalogManager(new AppPaths(temp.Path, isPortable: false));
        var current = manager.Create("Principal");
        var settings = new SettingsStore(new CatalogDatabase(manager.DatabasePath(current)));
        settings.Set("tmdb.language", "fr-FR");
        string? opened = null;
        var vm = new CatalogsViewModel(manager, current, name => opened = name, settings) { NameText = "Enfants" };

        vm.CreateCommand.Execute(null);

        Assert.Equal("Enfants", opened);
        Assert.True(vm.Switched);
        Assert.Equal("fr-FR", new SettingsStore(new CatalogDatabase(manager.DatabasePath("Enfants"))).Get("tmdb.language"));
    }

    [Fact]
    public void Opening_or_creating_a_catalog_is_refused_while_an_operation_runs()
    {
        using var temp = new TempDirectory();
        var manager = new CatalogManager(new AppPaths(temp.Path, isPortable: false));
        var current = manager.Create("Principal");
        manager.Create("Autre");
        var settings = new SettingsStore(new CatalogDatabase(manager.DatabasePath(current)));
        string? opened = null;
        var busy = true;
        var vm = new CatalogsViewModel(manager, current, name => opened = name, settings) { IsOperationRunning = () => busy, NameText = "Enfants" };

        vm.Selected = vm.Catalogs.Single(c => c.Name == "Autre");
        vm.OpenCommand.Execute(null);
        vm.CreateCommand.Execute(null);

        Assert.Null(opened);
        Assert.False(vm.Switched);
        Assert.DoesNotContain(manager.List(), c => c.Name == "Enfants");
        Assert.Contains("opération est en cours", vm.Message, StringComparison.Ordinal);

        busy = false;
        vm.OpenCommand.Execute(null);
        Assert.Equal("Autre", opened);
        Assert.True(vm.Switched);
    }

    [Fact]
    public void The_editor_changes_the_tmdb_number_and_the_poster()
    {
        using var temp = new TempDirectory();
        var db = new CatalogDatabase(Path.Combine(temp.Path, "cinedex.db"));
        db.Initialize(temp.Path);
        var titles = new TitleRepository(db);
        var images = new ImageStore(db, Path.Combine(temp.Path, "img"));
        var id = titles.Add(new NewTitle(TitleKind.Movie, "Heat", 1995));
        var source = Path.Combine(temp.Path, "affiche.png");
        File.WriteAllBytes(source, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        var editor = new TitleEditorViewModel(titles.Get(id)!, titles.Genres(), [], [], [], null, new TitleEditorExtras(
            SetPoster: path => Task.FromResult(images.SetFromFile(id, path, "poster")),
            RemovePoster: () =>
            {
                images.Remove(id, "poster");
                return Task.CompletedTask;
            }));

        // Le numéro TMDb se saisit, se vérifie et s'enregistre.
        Assert.Equal(string.Empty, editor.TmdbId);
        editor.TmdbId = "pas un nombre";
        Assert.False(editor.TryBuild(out _));
        Assert.Contains("TMDb", editor.LastError!, StringComparison.Ordinal);
        editor.TmdbId = "949";
        Assert.True(editor.TryBuild(out var linked));
        titles.Update(linked!);
        Assert.Equal(949, titles.Get(id)!.TmdbId);

        // Vidé, il détache la fiche de TMDb.
        editor.TmdbId = string.Empty;
        Assert.True(editor.TryBuild(out var detached));
        titles.Update(detached!);
        Assert.Null(titles.Get(id)!.TmdbId);
    }

    [Fact]
    public async Task The_editor_sets_and_removes_the_poster()
    {
        using var temp = new TempDirectory();
        var db = new CatalogDatabase(Path.Combine(temp.Path, "cinedex.db"));
        db.Initialize(temp.Path);
        var titles = new TitleRepository(db);
        var images = new ImageStore(db, Path.Combine(temp.Path, "img"));
        var id = titles.Add(new NewTitle(TitleKind.Movie, "Heat", 1995));
        var source = Path.Combine(temp.Path, "affiche.png");
        File.WriteAllBytes(source, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        var editor = new TitleEditorViewModel(titles.Get(id)!, titles.Genres(), [], [], [], null, new TitleEditorExtras(
            SetPoster: path => Task.FromResult(images.SetFromFile(id, path, "poster")),
            RemovePoster: () =>
            {
                images.Remove(id, "poster");
                return Task.CompletedTask;
            }));

        Assert.False(editor.HasPoster);
        Assert.True(editor.CanChoosePoster);
        Assert.False(editor.RemovePosterCommand.CanExecute(null));

        await editor.SetPosterAsync(source);
        Assert.True(editor.HasPoster);
        Assert.NotNull(images.PathFor(id, "poster"));
        Assert.True(editor.RemovePosterCommand.CanExecute(null));

        await editor.RemovePosterCommand.ExecuteAsync(null);
        Assert.False(editor.HasPoster);
        Assert.Null(images.PathFor(id, "poster"));
    }


    /// <summary>
    /// Une mise à jour depuis la fiche ouverte doit rafraîchir tout ce qu'elle montre, pas seulement ses
    /// champs : la distribution, l'équipe, l'affiche et la liste des collections arrivent avec la fiche.
    /// Sans cela, il fallait fermer et rouvrir pour les voir.
    /// </summary>
    [Fact]
    public async Task Updating_from_an_open_card_refreshes_everything_it_shows()
    {
        using var temp = new TempDirectory();
        var db = new CatalogDatabase(Path.Combine(temp.Path, "cinedex.db"));
        db.Initialize(temp.Path);
        var titles = new TitleRepository(db);
        var id = titles.Add(new NewTitle(TitleKind.Movie, "Heat", 1995));

        // Ce que la fiche montrera après la mise à jour : la distribution et la saga n'existent pas encore.
        var arrived = false;
        Cinedex.App.ViewModels.TitleEditorView View() => arrived
            ? new Cinedex.App.ViewModels.TitleEditorView(
                [new Cinedex.Core.People.CastMember(1, "Al Pacino", "actor", "Vincent Hanna", 0, null, null)],
                [new Cinedex.Core.People.CastMember(2, "Michael Mann", "director", null, 0, null, null)],
                "Scénario : Michael Mann",
                Path.Combine(temp.Path, "affiche.jpg"),
                [new CollectionInfo(7, "Polars de Mann", 2)])
            : new Cinedex.App.ViewModels.TitleEditorView([], [], string.Empty, null, []);

        var editor = new TitleEditorViewModel(titles.Get(id)!, titles.Genres(), [], [], [], null, new TitleEditorExtras(
            UpdateFromTmdb: _ =>
            {
                arrived = true;
                titles.Update(titles.Get(id)! with { TmdbId = 949, CollectionId = null });
                return Task.FromResult<TitleDetail?>(titles.Get(id));
            },
            Reload: View));

        // Avant : rien à montrer.
        Assert.False(editor.HasCast);
        Assert.False(editor.HasDirectors);
        Assert.Single(editor.Collections);   // « (aucune) » seulement

        editor.TmdbId = "949";
        await editor.UpdateFromTmdbCommand.ExecuteAsync(null);

        // Après : tout est là, sans avoir fermé la fiche.
        Assert.True(editor.HasCast);
        Assert.Equal("Al Pacino", editor.Cast[0].Name);
        Assert.True(editor.HasDirectors);
        Assert.Equal("Michael Mann", editor.Directors[0].Name);
        Assert.Contains("Scénario", editor.CrewText, StringComparison.Ordinal);
        Assert.NotNull(editor.PosterPath);
        Assert.Contains(editor.Collections, c => c.Label == "Polars de Mann");
    }

    [Fact]
    public async Task The_editor_updates_the_card_from_tmdb_and_reloads_its_fields()
    {
        using var temp = new TempDirectory();
        var db = new CatalogDatabase(Path.Combine(temp.Path, "cinedex.db"));
        db.Initialize(temp.Path);
        var titles = new TitleRepository(db);
        var id = titles.Add(new NewTitle(TitleKind.Movie, "heat", null));
        var genres = titles.Genres();

        // La mise à jour applique la fiche du numéro affiché, puis l'éditeur relit le formulaire.
        Cinedex.Core.Metadata.TmdbReference? asked = null;
        var editor = new TitleEditorViewModel(titles.Get(id)!, genres, [], [], [], null, new TitleEditorExtras(
            UpdateFromTmdb: source =>
            {
                asked = source;
                var current = titles.Get(id)!;
                titles.Update(current with
                {
                    Title = "Heat",
                    Year = 1995,
                    Overview = "Un braqueur et un flic.",
                    TmdbId = source.Id,
                    TmdbKind = source.Kind,
                    GenreCodes = [genres[0].Code],
                });
                return Task.FromResult<TitleDetail?>(titles.Get(id));
            }));

        // Sans numéro, il n'y a rien à rapatrier.
        Assert.Equal(string.Empty, editor.TmdbId);
        Assert.False(editor.UpdateFromTmdbCommand.CanExecute(null));

        editor.TmdbId = "949";
        Assert.True(editor.UpdateFromTmdbCommand.CanExecute(null));
        await editor.UpdateFromTmdbCommand.ExecuteAsync(null);

        Assert.Equal(new Cinedex.Core.Metadata.TmdbReference(TitleKind.Movie, 949), asked);
        Assert.Equal("Heat", editor.Title);
        Assert.Equal("1995", editor.Year);
        Assert.Equal("Un braqueur et un flic.", editor.Overview);
        Assert.Contains(editor.Genres, g => g.Genre.Code == genres[0].Code && g.IsSelected);
        Assert.Contains("TMDb", editor.TmdbMessage!, StringComparison.Ordinal);

        // L'enregistrement repart de la fiche rapatriée, sans perdre ce qui vient d'arriver.
        Assert.True(editor.TryBuild(out var saved));
        Assert.Equal(("Heat", 1995, 949L), (saved!.Title, saved.Year, saved.TmdbId));
        Assert.Equal([genres[0].Code], saved.GenreCodes);
    }

    [Fact]
    public async Task The_editor_says_when_a_locked_title_was_left_alone()
    {
        using var temp = new TempDirectory();
        var db = new CatalogDatabase(Path.Combine(temp.Path, "cinedex.db"));
        db.Initialize(temp.Path);
        var titles = new TitleRepository(db);
        var id = titles.Add(new NewTitle(TitleKind.Movie, "Heat", 1995));

        var editor = new TitleEditorViewModel(titles.Get(id)!, titles.Genres(), [], [], [], null, new TitleEditorExtras(
            UpdateFromTmdb: _ => Task.FromResult<TitleDetail?>(null)))
        {
            TmdbId = "949",
        };

        await editor.UpdateFromTmdbCommand.ExecuteAsync(null);
        Assert.Contains("verrouill", editor.TmdbMessage!, StringComparison.Ordinal);
        Assert.Equal("Heat", editor.Title);
    }

}
