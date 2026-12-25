using System.Net;
using System.Text;
using Cinedex.App.ViewModels;
using Cinedex.Core;
using Cinedex.Core.Titles;
using Cinedex.Data;
using Cinedex.App.Services;
using Cinedex.Core.Metadata;
using Cinedex.Metadata.Tmdb;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cinedex.Tests;

/// <summary>
/// Commandes en masse de la fenêtre principale qui n'avaient pas de test : comportement figé avant d'y brancher
/// l'annulation (possédé / souhait, modification groupée, mise à jour TMDb).
/// </summary>
public sealed class BulkCommandsTests : IDisposable
{
    private const string Heat = """
        {"id":949,"title":"Heat","original_title":"Heat","overview":"Un braqueur et un flic.","release_date":"1995-12-15",
         "runtime":170,"vote_average":7.9,"vote_count":7000,"imdb_id":"tt0113277",
         "genres":[{"id":80,"name":"Crime"}],"credits":{"cast":[],"crew":[{"id":638,"name":"Michael Mann","job":"Director"}]}}
        """;

    private readonly TempDirectory _temp = new();
    private readonly CatalogDatabase _db;
    private readonly TitleRepository _titles;
    private readonly MainWindowViewModelTests.FakeDialogs _dialogs = new() { Answer = true };

    public BulkCommandsTests()
    {
        _db = new CatalogDatabase(Path.Combine(_temp.Path, "cinedex.db"));
        _db.Initialize(_temp.Path);
        _titles = new TitleRepository(_db);
    }

    public void Dispose() => _temp.Dispose();

    private MainWindowViewModel Window(MetadataService? metadata = null, bool undo = false)
    {
        var vm = new MainWindowViewModel(
            _titles,
            new AppPaths(_temp.Path, isPortable: false),
            _dialogs,
            metadata,
            new ImageStore(_db, Path.Combine(_temp.Path, "images")),
            extras: undo ? new CatalogExtras(Undo: new UndoJournal(_db)) : null);
        vm.Load();
        return vm;
    }

    private static void SelectAll(MainWindowViewModel vm)
    {
        foreach (var title in vm.Titles.ToList())
        {
            vm.SelectedTitles.Add(title);
        }
    }

    [Fact]
    public void Set_owned_sends_the_selection_to_the_wish_list_and_back()
    {
        _titles.Add(new NewTitle(TitleKind.Movie, "Heat", 1995));
        _titles.Add(new NewTitle(TitleKind.Movie, "Alien", 1979));
        var vm = Window();
        SelectAll(vm);

        vm.SetOwnedCommand.Execute(false);
        Assert.All(vm.Titles, t => Assert.False(_titles.Get(t.Id)!.IsOwned));
        Assert.Contains("2", vm.Status, StringComparison.Ordinal);

        vm.SetOwnedCommand.Execute(true);
        Assert.All(vm.Titles, t => Assert.True(_titles.Get(t.Id)!.IsOwned));
    }

    [Fact]
    public async Task Bulk_edit_applies_the_dialog_choices_to_every_selected_title()
    {
        var a = _titles.Add(new NewTitle(TitleKind.Movie, "Heat", 1995));
        var b = _titles.Add(new NewTitle(TitleKind.Movie, "Alien", 1979));
        var vm = Window();
        SelectAll(vm);
        _dialogs.OnBulkEdit = edit =>
        {
            edit.IsFavorite = true;
            edit.Location = "Étagère B";
            edit.AddTags = "Revoir";
            return true;
        };

        await vm.BulkEditCommand.ExecuteAsync(null);

        foreach (var id in new[] { a, b })
        {
            var detail = _titles.Get(id)!;
            Assert.True(detail.IsFavorite);
            Assert.Contains("Revoir", detail.Tags);
        }

        Assert.Contains("2", vm.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Updating_from_tmdb_completes_the_selected_scanned_titles_in_place()
    {
        var heat = _titles.Add(new NewTitle(TitleKind.Movie, "heat", 1995));
        var vm = Window(Service());
        SelectAll(vm);

        await vm.UpdateAllFromTmdbCommand.ExecuteAsync(null);

        var updated = _titles.Get(heat)!;
        Assert.Equal("Heat", updated.Title);
        Assert.Equal(949, updated.TmdbId);
        Assert.Equal(1, _titles.Count());
    }

    [Fact]
    public async Task A_bulk_edit_is_undone_with_ctrl_z_after_a_confirmation_that_says_what_does_not_come_back()
    {
        _titles.Add(new NewTitle(TitleKind.Movie, "Heat", 1995));
        _titles.Add(new NewTitle(TitleKind.Movie, "Alien", 1979));
        var vm = Window(undo: true);
        Assert.False(vm.CanUndo);
        var before = DatabaseDump.Of(_db);
        SelectAll(vm);
        _dialogs.OnBulkEdit = edit =>
        {
            edit.IsFavorite = true;
            edit.AddTags = "Revoir";
            edit.AddGroups = "Noël";
            return true;
        };

        await vm.BulkEditCommand.ExecuteAsync(null);
        Assert.True(vm.CanUndo);
        Assert.Contains("2", vm.UndoHeader, StringComparison.Ordinal);

        string? asked = null;
        _dialogs.OnConfirm = () => true;
        _dialogs.Confirmed = message => asked = message;
        await vm.UndoLastCommand.ExecuteAsync(null);

        Assert.Contains("NFO", asked, StringComparison.Ordinal);
        Assert.Contains("déplacés ou renommés", asked, StringComparison.Ordinal);
        DatabaseDump.AssertSame(before, DatabaseDump.Of(_db)); // l'étiquette et la liste créées repartent aussi
        Assert.False(vm.CanUndo);
        Assert.All(vm.Titles, t => Assert.False(t.IsFavorite));
    }

    /// <summary>
    /// Au-delà de 200 titres, l'opération annulable et son annulation passent hors du fil d'interface : même
    /// résultat, la barre d'occupation tombe à la fin, et Ctrl+Z n'est pas proposé pendant le travail.
    /// </summary>
    [Fact]
    public async Task A_large_undoable_operation_runs_in_the_background_with_the_same_result()
    {
        for (var i = 0; i < 250; i++)
        {
            _titles.Add(new NewTitle(TitleKind.Movie, $"Film {i}", 1990 + (i % 30)));
        }

        var vm = Window(undo: true);
        var before = DatabaseDump.Of(_db);
        SelectAll(vm);
        var busySeen = false;
        var undoOfferedWhileBusy = false;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainWindowViewModel.IsBusy) && vm.IsBusy)
            {
                busySeen = true;
                undoOfferedWhileBusy |= vm.UndoLastCommand.CanExecute(null);
            }
        };

        await vm.ToggleFavoriteCommand.ExecuteAsync(null);

        Assert.True(busySeen);
        Assert.False(undoOfferedWhileBusy);
        Assert.False(vm.IsBusy);
        Assert.True(vm.CanUndo);
        Assert.Equal(250, _titles.Query(new TitleQuery()).Count(t => t.IsFavorite));

        _dialogs.OnConfirm = () => true;
        busySeen = false;
        await vm.UndoLastCommand.ExecuteAsync(null);

        Assert.True(busySeen);
        Assert.False(vm.IsBusy);
        Assert.False(vm.CanUndo);
        DatabaseDump.AssertSame(before, DatabaseDump.Of(_db));
        Assert.StartsWith("Annulé", vm.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_tmdb_update_is_undone_back_to_the_scanned_titles()
    {
        _titles.Add(new NewTitle(TitleKind.Movie, "heat", 1995));
        var vm = Window(Service(), undo: true);
        var before = DatabaseDump.Of(_db);
        SelectAll(vm);
        await vm.UpdateAllFromTmdbCommand.ExecuteAsync(null);
        Assert.Equal(949, _titles.Get(vm.Titles[0].Id)!.TmdbId);

        await vm.UndoLastCommand.ExecuteAsync(null);

        DatabaseDump.AssertSame(before, DatabaseDump.Of(_db)); // Michael Mann, ajouté par TMDb et plus utilisé, repart
    }

    /// <summary>
    /// « Interrompre » pendant une mise à jour TMDb : elle s'arrête au titre suivant, la barre tombe, ce qui a
    /// déjà été mis à jour est montré et reste annulable par Ctrl+Z.
    /// </summary>
    [Fact]
    public async Task A_tmdb_update_can_be_stopped_halfway_and_what_was_done_is_undone()
    {
        for (var i = 0; i < 3; i++)
        {
            _titles.Add(new NewTitle(TitleKind.Movie, "heat", 1995));
        }

        MainWindowViewModel? vm = null;
        var searches = 0;
        vm = Window(Service(request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/search/movie", StringComparison.Ordinal) && ++searches == 2)
            {
                vm!.CancelOperationCommand.Execute(null);
            }
        }), undo: true);
        var before = DatabaseDump.Of(_db);
        SelectAll(vm);

        await vm.UpdateAllFromTmdbCommand.ExecuteAsync(null);

        Assert.Equal("Interrompu.", vm.Status);
        Assert.False(vm.IsBusy);
        Assert.False(vm.CanCancelOperation);
        Assert.InRange(vm.Titles.Count(t => _titles.Get(t.Id)!.TmdbId == 949), 1, 2);
        Assert.True(vm.CanUndo);

        _dialogs.OnConfirm = () => true;
        await vm.UndoLastCommand.ExecuteAsync(null);
        DatabaseDump.AssertSame(before, DatabaseDump.Of(_db));
    }

    [Fact]
    public async Task A_title_edited_since_refuses_the_undo_and_says_so()
    {
        var heat = _titles.Add(new NewTitle(TitleKind.Movie, "Heat", 1995));
        var vm = Window(undo: true);
        SelectAll(vm);
        vm.ToggleFavoriteCommand.Execute(null);
        _titles.Update(_titles.Get(heat)! with { Comments = "Revu en 4K" });

        await vm.UndoLastCommand.ExecuteAsync(null);

        Assert.Contains("modifiés depuis", vm.Status, StringComparison.Ordinal);
        Assert.True(_titles.Get(heat)!.IsFavorite);
        Assert.True(vm.CanUndo);
    }

    [Fact]
    public async Task Beyond_5000_titles_the_user_is_warned_before_an_operation_that_cannot_be_undone_and_can_give_up()
    {
        CatalogSeeder.Seed(_db, UndoJournal.MaxTitles + 1, people: 10);
        var vm = Window(undo: true);
        SelectAll(vm);
        Assert.Equal(UndoJournal.MaxTitles + 1, vm.SelectedTitles.Count);
        var favorites = vm.Titles.Count(t => t.IsFavorite);
        var asked = new List<string>();
        _dialogs.Confirmed = asked.Add;

        // Renoncer : rien ne change.
        _dialogs.OnConfirm = () => false;
        await vm.ToggleFavoriteCommand.ExecuteAsync(null);
        Assert.Contains("Ctrl+Z", Assert.Single(asked), StringComparison.Ordinal);
        Assert.Equal(favorites, _titles.Query(new TitleQuery()).Count(t => t.IsFavorite));

        // La suppression le dit dans sa propre confirmation ; renoncer garde tout.
        asked.Clear();
        await vm.DeleteCommand.ExecuteAsync(null);
        Assert.Contains("ne pourra pas être annulée", Assert.Single(asked), StringComparison.Ordinal);
        Assert.Equal(UndoJournal.MaxTitles + 1, _titles.Query(new TitleQuery()).Count);

        // Accepter : l'opération est faite, sans annulation proposée.
        _dialogs.OnConfirm = () => true;
        await vm.ToggleFavoriteCommand.ExecuteAsync(null);
        Assert.NotEqual(favorites, _titles.Query(new TitleQuery()).Count(t => t.IsFavorite));
        Assert.False(vm.CanUndo);
    }

    [Fact]
    public async Task Up_to_5000_titles_no_extra_confirmation_is_asked()
    {
        _titles.Add(new NewTitle(TitleKind.Movie, "Heat", 1995));
        var vm = Window(undo: true);
        SelectAll(vm);
        _dialogs.OnConfirm = () => false;
        await vm.ToggleFavoriteCommand.ExecuteAsync(null);
        Assert.Equal(0, _dialogs.Confirmations);
        Assert.True(vm.CanUndo);
    }

    internal MetadataService Service(Action<HttpRequestMessage>? onRequest = null)
    {
        var handler = new Handler(request =>
        {
            onRequest?.Invoke(request);
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/search/movie", StringComparison.Ordinal))
            {
                return Json("""{"results":[{"id":949,"title":"Heat","release_date":"1995-12-15"}],"total_results":1}""");
            }

            if (path.EndsWith("/search/tv", StringComparison.Ordinal))
            {
                return Json("""{"results":[],"total_results":0}""");
            }

            return path.EndsWith("/movie/949", StringComparison.Ordinal) ? Json(Heat) : new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var tmdb = new TmdbClient(new HttpClient(handler), _ => ValueTask.FromResult<string?>("token"));
        return new MetadataService(tmdb, new MetadataRepository(_db), new ImageStore(_db, Path.Combine(_temp.Path, "images")), NullLogger<MetadataService>.Instance);
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
