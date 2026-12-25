using System.Net;
using System.Text;
using Cinedex.App.Services;
using Cinedex.App.ViewModels;
using Cinedex.Core.Metadata;
using Cinedex.Core.Titles;
using Cinedex.Data;
using Cinedex.Metadata.Tmdb;
using Dapper;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cinedex.Tests;

/// <summary>
/// Verrou par champ (FON-06) : un champ corrigé à la main dans la fiche n'est plus remplacé par « Mettre à
/// jour via TMDb » ni par un .nfo, même quand la fiche entière n'est pas verrouillée.
/// </summary>
public sealed class FieldLockTests : IDisposable
{
    private const string Heat = """
        {"id":949,"title":"Heat","original_title":"Heat","overview":"Un braqueur et un flic.","tagline":"A Los Angeles crime saga",
         "release_date":"1995-12-15","runtime":170,"vote_average":7.9,"vote_count":7000,"poster_path":"/p.jpg","imdb_id":"tt0113277",
         "genres":[{"id":80,"name":"Crime"}],"credits":{"cast":[],"crew":[{"id":638,"name":"Michael Mann","job":"Director"}]}}
        """;

    private readonly TempDirectory _temp = new();
    private readonly CatalogDatabase _db;
    private readonly TitleRepository _titles;
    private readonly List<string> _requests = [];

    public FieldLockTests()
    {
        _db = new CatalogDatabase(Path.Combine(_temp.Path, "cinedex.db"));
        _db.Initialize(_temp.Path);
        _titles = new TitleRepository(_db);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        _temp.Dispose();
    }

    private long Prepared()
    {
        var id = _titles.Add(new NewTitle(TitleKind.Movie, "Heat", 1995));
        using var connection = _db.Open();
        connection.Execute("INSERT OR IGNORE INTO genre (code, label, tmdb_id) VALUES ('crime', 'Crime', 80), ('polar', 'Polar', NULL);");
        _titles.Update(_titles.Get(id)! with
        {
            Title = "Heat (version française)",
            Overview = "Mon résumé.",
            Tagline = "Mon accroche.",
            TmdbId = 949,
            GenreCodes = ["polar"],
        });
        return id;
    }

    [Fact]
    public async Task Locked_fields_survive_a_tmdb_update_the_others_are_refreshed()
    {
        var id = Prepared();
        _titles.Update(_titles.Get(id)! with { LockedFields = LockedFields.Title | LockedFields.Overview | LockedFields.Genres | LockedFields.Poster });

        var result = await Service().UpdateTitlesAsync([_titles.Get(id)!], ImportOptions.Default with { OverwriteExistingImages = true }, null, TestContext.Current.CancellationToken);

        Assert.Equal(1, result.Updated);
        var after = _titles.Get(id)!;
        Assert.Equal("Heat (version française)", after.Title);
        Assert.Equal("Mon résumé.", after.Overview);
        Assert.Equal("Mon accroche.", after.Tagline);
        Assert.Equal(["polar"], after.GenreCodes);
        Assert.DoesNotContain(_requests, r => r.Contains("/p.jpg", StringComparison.Ordinal));

        // Le reste de la fiche suit TMDb.
        Assert.Equal(170, after.RuntimeMinutes);
        Assert.Equal("tt0113277", after.ImdbId);
        Assert.Equal(LockedFields.Title | LockedFields.Overview | LockedFields.Genres | LockedFields.Poster, after.LockedFields);
    }

    [Fact]
    public async Task Without_locks_the_update_replaces_everything_as_before()
    {
        var id = Prepared();

        await Service().UpdateTitlesAsync([_titles.Get(id)!], ImportOptions.Default with { OverwriteExistingImages = true }, null, TestContext.Current.CancellationToken);

        var after = _titles.Get(id)!;
        Assert.Equal("Heat", after.Title);
        Assert.Equal("Un braqueur et un flic.", after.Overview);
        Assert.Equal(["crime"], after.GenreCodes);
        Assert.Contains(_requests, r => r.Contains("/p.jpg", StringComparison.Ordinal));
    }

    [Fact]
    public void A_nfo_update_respects_the_locks_too()
    {
        var id = Prepared();
        _titles.SetFieldLock(id, LockedFields.Title, locked: true);
        var metadata = new MetadataRepository(_db);
        var record = new MetadataRecord { Kind = TitleKind.Movie, Title = "Heat (nfo)", Overview = "Résumé du nfo.", RuntimeMinutes = 171 };

        Assert.True(metadata.Apply(id, record, ImportOptions.Default));

        var after = _titles.Get(id)!;
        Assert.Equal("Heat (version française)", after.Title);
        Assert.Equal("Résumé du nfo.", after.Overview);
        Assert.Equal(171, after.RuntimeMinutes);
    }

    [Fact]
    public void Editing_a_field_in_the_editor_locks_it_and_loading_does_not()
    {
        var id = Prepared();
        var genres = new[] { new Genre("crime", "Crime"), new Genre("polar", "Polar") };
        var editor = new TitleEditorViewModel(_titles.Get(id)!, genres, [], [], []);
        Assert.False(editor.LockTitle || editor.LockOverview || editor.LockGenres || editor.LockPoster);
        Assert.False(editor.HasUnsavedChanges);

        editor.Title = "Heat, la version longue";
        editor.Tagline = "Autre accroche.";
        editor.Genres.First(g => g.Genre.Code == "crime").IsSelected = true;
        Assert.True(editor.LockTitle && editor.LockOverview && editor.LockGenres);
        Assert.False(editor.LockPoster);

        // Revenir à la valeur chargée retire la protection posée d'office.
        editor.Title = "Heat (version française)";
        Assert.False(editor.LockTitle);
        editor.Title = "Heat, la version longue";

        // La case reste décochable : la correction est enregistrée, sans protection.
        editor.LockOverview = false;
        Assert.True(editor.TryBuild(out var built));
        _titles.Update(built!);
        Assert.Equal(LockedFields.Title | LockedFields.Genres, _titles.Get(id)!.LockedFields);

        // Rouvrir la fiche montre les cases telles qu'enregistrées, sans en poser d'autres.
        var reopened = new TitleEditorViewModel(_titles.Get(id)!, genres, [], [], []);
        Assert.True(reopened.LockTitle && reopened.LockGenres);
        Assert.False(reopened.LockOverview);
        Assert.False(reopened.HasUnsavedChanges);
    }

    [Fact]
    public async Task Changing_the_poster_in_the_editor_locks_it_at_once()
    {
        var id = Prepared();
        var images = new ImageStore(_db, Path.Combine(_temp.Path, "images"));
        var file = Path.Combine(_temp.Path, "affiche.png");
        await File.WriteAllBytesAsync(file, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="), TestContext.Current.CancellationToken);
        var editor = new TitleEditorViewModel(_titles.Get(id)!, [], [], [], [], null, new TitleEditorExtras(
            SetPoster: path => Task.FromResult(images.SetFromFile(id, path, "poster")),
            SetFieldLock: (fields, locked) => _titles.SetFieldLock(id, fields, locked)));

        await editor.SetPosterAsync(file);

        // Enregistré tout de suite, comme l'affiche elle-même : fermer sans enregistrer ne le perd pas.
        Assert.True(editor.LockPoster);
        Assert.Equal(LockedFields.Poster, _titles.Get(id)!.LockedFields);
        Assert.False(editor.HasUnsavedChanges);

        editor.LockPoster = false;
        Assert.Equal(LockedFields.None, _titles.Get(id)!.LockedFields);
    }

    [Fact]
    public void Options_lose_only_what_is_locked()
    {
        var options = ImportOptions.Default.Respecting(LockedFields.Poster | LockedFields.Genres);
        Assert.Equal((true, true, false, false, true, true), (options.UpdateTitle, options.UpdateOverview, options.UpdateGenres, options.DownloadPoster, options.DownloadBackdrop, options.UpdateCredits));
        Assert.Same(ImportOptions.Default, ImportOptions.Default.Respecting(LockedFields.None));
    }

    private MetadataService Service()
    {
        var handler = new Handler(request =>
        {
            _requests.Add(request.RequestUri!.ToString());
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/movie/949", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Heat, Encoding.UTF8, "application/json") };
            }

            return path.EndsWith("/p.jpg", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Convert.FromBase64String("/9j/4AAQSkZJRgABAQEASABIAAD/2wBDAP//////////////////////////////////////////////////////////////////////////////////////wgALCAABAAEBAREA/8QAFBABAAAAAAAAAAAAAAAAAAAAAP/aAAgBAQABPxA=")) }
                : new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var tmdb = new TmdbClient(new HttpClient(handler), _ => ValueTask.FromResult<string?>("token"));
        return new MetadataService(tmdb, new MetadataRepository(_db), new ImageStore(_db, Path.Combine(_temp.Path, "images")), NullLogger<MetadataService>.Instance);
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
