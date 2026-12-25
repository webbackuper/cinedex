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

    private MainWindowViewModel Window(MetadataService? metadata = null)
    {
        var vm = new MainWindowViewModel(_titles, new AppPaths(_temp.Path, isPortable: false), _dialogs, metadata, new ImageStore(_db, Path.Combine(_temp.Path, "images")));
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

    internal MetadataService Service()
    {
        var handler = new Handler(request =>
        {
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
