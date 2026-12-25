using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Cinedex.App.Security;
using Cinedex.App.ViewModels;
using Cinedex.Core.Titles;
using Cinedex.Data;
using Cinedex.Metadata.Jellyfin;
using Dapper;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Cinedex.Tests;

/// <summary>
/// Synchronisation des « vus » depuis Jellyfin, contre un faux serveur local (Kestrel sur 127.0.0.1, port au
/// hasard) : jamais un vrai serveur du réseau.
/// </summary>
public sealed class JellyfinSyncTests : IAsyncLifetime, IDisposable
{
    private const string Key = "cle-de-test-0123456789";

    private readonly TempDirectory _temp = new();
    private readonly CatalogDatabase _db;
    private readonly List<FakeItem> _items = [];
    private readonly ConcurrentQueue<(string Method, string PathAndQuery)> _requests = new();
    private readonly HttpClient _http = new();
    private WebApplication? _server;
    private Uri _address = null!;

    public JellyfinSyncTests()
    {
        _db = new CatalogDatabase(Path.Combine(_temp.Path, "cinedex.db"));
        _db.Initialize(_temp.Path);
    }

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _server = builder.Build();
        _server.Use(async (context, next) =>
        {
            _requests.Enqueue((context.Request.Method, context.Request.Path + context.Request.QueryString));
            if (!HttpMethods.IsGet(context.Request.Method))
            {
                context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
                return;
            }

            await next(context);
        });
        _server.MapGet("/System/Info/Public", () => Results.Json(new { ServerName = "Salon", Version = "10.10.3", ProductName = "Jellyfin Server" }));
        _server.MapGet("/Users", (HttpContext context) => Authorized(context)
            ? Results.Json(new[] { new { Name = "Dju", Id = "u1" }, new { Name = "Invité", Id = "u2" } })
            : Results.Unauthorized());
        _server.MapGet("/Users/{id}/Items", (HttpContext context, string id) =>
        {
            if (!Authorized(context))
            {
                return Results.Unauthorized();
            }

            var start = int.Parse(context.Request.Query["StartIndex"]!, CultureInfo.InvariantCulture);
            var limit = int.Parse(context.Request.Query["Limit"]!, CultureInfo.InvariantCulture);
            var played = _items.Where(i => id == "u1").ToList();
            return Results.Json(new
            {
                Items = played.Skip(start).Take(limit).Select(i => new
                {
                    i.Id,
                    i.Name,
                    ProductionYear = i.Year,
                    ProviderIds = i.Providers,
                    i.Path,
                    UserData = new { Played = true, LastPlayedDate = i.LastPlayed, PlayCount = 1 },
                }),
                TotalRecordCount = played.Count,
                StartIndex = start,
            });
        });
        await _server.StartAsync(TestContext.Current.CancellationToken);
        var bound = _server.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        _address = new Uri(bound + "/");
    }

    public async ValueTask DisposeAsync()
    {
        if (_server is not null)
        {
            await _server.DisposeAsync();
        }
    }

    public void Dispose()
    {
        _http.Dispose();
        _temp.Dispose();
    }

    private static bool Authorized(HttpContext context) => context.Request.Headers["X-Emby-Token"] == Key;

    private JellyfinClient Client(string? key = Key) => new(_http, _address, () => key);

    private sealed record FakeItem(string Id, string Name, int? Year, Dictionary<string, string> Providers, string? Path, DateTimeOffset? LastPlayed);

    private void Served(string id, string name, int? year, int? tmdb = null, string? imdb = null, string? path = null, DateTimeOffset? at = null)
    {
        var providers = new Dictionary<string, string>();
        if (tmdb is not null)
        {
            providers["Tmdb"] = tmdb.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (imdb is not null)
        {
            providers["Imdb"] = imdb;
        }

        _items.Add(new FakeItem(id, name, year, providers, path, at));
    }

    private long Movie(string title, int year, int? tmdb = null, string? imdb = null, string? file = null)
    {
        using var connection = _db.Open();
        var id = connection.ExecuteScalar<long>(
            "INSERT INTO title (kind, title, sort_title, year, tmdb_id, imdb_id) VALUES ('movie', @title, upper(@title), @year, @tmdb, @imdb) RETURNING id;",
            new { title, year, tmdb, imdb });
        if (file is not null)
        {
            var copy = connection.ExecuteScalar<long>("INSERT INTO copy (title_id) VALUES (@id) RETURNING id;", new { id });
            connection.Execute("INSERT INTO media_file (copy_id, path) VALUES (@copy, @file);", new { copy, file });
        }

        return id;
    }

    private List<(long TitleId, string? ViewedAt, string Source)> Viewings()
    {
        using var connection = _db.Open();
        return connection.Query<(long, string?, string)>("SELECT title_id, viewed_at, source FROM viewing ORDER BY title_id, viewed_at;").ToList();
    }

    [Fact]
    public async Task The_client_reads_users_and_played_movies_page_by_page_with_get_only_and_the_key_never_in_the_address()
    {
        for (var i = 0; i < JellyfinClient.PageSize * 2 + 7; i++)
        {
            Served($"i{i}", $"Film {i}", 2000, tmdb: 1000 + i, at: DateTimeOffset.Parse("2025-03-01T20:00:00Z", CultureInfo.InvariantCulture));
        }

        var client = Client();
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal("Salon", (await client.ServerInfoAsync(ct)).ServerName);
        Assert.Equal(["Dju", "Invité"], (await client.UsersAsync(ct)).Select(u => u.Name));
        var played = await client.PlayedMoviesAsync("u1", cancellationToken: ct);

        Assert.Equal(JellyfinClient.PageSize * 2 + 7, played.Count);
        Assert.Equal(1000, played[0].TmdbId);
        Assert.Equal(new DateTimeOffset(2025, 3, 1, 20, 0, 0, TimeSpan.Zero), played[0].LastPlayed);
        Assert.All(_requests, r => Assert.Equal("GET", r.Method));
        Assert.DoesNotContain(_requests, r => r.PathAndQuery.Contains(Key, StringComparison.Ordinal));
        Assert.Equal(3, _requests.Count(r => r.PathAndQuery.Contains("/Items", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_wrong_or_missing_key_is_reported_without_revealing_it()
    {
        var ct = TestContext.Current.CancellationToken;
        var refused = await Assert.ThrowsAsync<JellyfinException>(() => Client("mauvaise-cle-secrete").UsersAsync(ct));
        Assert.Equal(JellyfinError.Refused, refused.Error);
        Assert.DoesNotContain("mauvaise-cle-secrete", JellyfinSyncViewModel.Describe(refused), StringComparison.Ordinal);
        Assert.DoesNotContain("mauvaise-cle-secrete", refused.ToString(), StringComparison.Ordinal);

        Assert.Equal(JellyfinError.MissingKey, (await Assert.ThrowsAsync<JellyfinException>(() => Client(null).UsersAsync(ct))).Error);

        // Un port fermé : injoignable, sans attendre le délai complet.
        var closed = new JellyfinClient(_http, new Uri("http://127.0.0.1:9/"), () => Key);
        Assert.Equal(JellyfinError.Unreachable, (await Assert.ThrowsAsync<JellyfinException>(() => closed.UsersAsync(ct))).Error);
    }

    [Theory]
    [InlineData("192.168.1.10:8096", "http://192.168.1.10:8096/", true)]
    [InlineData("http://nas.local:8096/jellyfin/", "http://nas.local:8096/jellyfin/", true)]
    [InlineData("https://jf.example.org", "https://jf.example.org/", false)]
    [InlineData("http://localhost:8096", "http://localhost:8096/", false)]
    [InlineData("http://127.0.0.1:8096", "http://127.0.0.1:8096/", false)]
    public void Addresses_are_completed_and_http_outside_this_computer_is_flagged(string text, string expected, bool insecure)
    {
        Assert.True(JellyfinClient.TryParseAddress(text, out var address));
        Assert.Equal(expected, address.AbsoluteUri);
        Assert.Equal(insecure, JellyfinClient.IsInsecure(address));
    }

    [Theory]
    [InlineData("")]
    [InlineData("ftp://nas")]
    [InlineData("http://moi:secret@nas:8096")]
    [InlineData("http://nas:8096/?api_key=x")]
    public void Unusable_addresses_are_refused(string text) => Assert.False(JellyfinClient.TryParseAddress(text, out _));

    [Fact]
    public void Matching_goes_from_the_surest_key_to_the_least_sure_and_never_guesses()
    {
        var heat = Movie("Heat", 1995, tmdb: 949);
        var alien = Movie("Alien", 1979, imdb: "tt0078748");
        var brazil = Movie("Brazil", 1985, file: @"\\NAS\films\Brazil (1985)\Brazil.mkv");
        var ran = Movie("Ran", 1985, file: @"F:\autres\Ran.1985.mkv");
        var amelie = Movie("Le Fabuleux Destin d'Amélie Poulain", 2001);
        Movie("Solaris", 1972);
        Movie("Solaris", 1972); // deux films : jamais attribué au hasard
        var mapping = new PathMapping("/media/films", @"\\NAS\films");
        var at = new DateTimeOffset(2025, 4, 2, 21, 30, 0, TimeSpan.Zero);

        var plan = new ViewingImportRepository(_db).Plan(
            [
                new ExternalViewing("1", "Heat (version longue)", 1995, 949, null, null, at),
                new ExternalViewing("2", "Alien", 1979, null, "tt0078748", null, at),
                new ExternalViewing("3", "Brazil", 1985, null, null, "/media/films/Brazil (1985)/Brazil.mkv", at),
                new ExternalViewing("4", "Ran", 1985, null, null, "/srv/autre/Ran.1985.MKV", at),
                new ExternalViewing("5", "fabuleux destin d’amelie poulain", 2001, null, null, null, at),
                new ExternalViewing("6", "Solaris", 1972, null, null, null, at),
                new ExternalViewing("7", "Inconnu", 2020, 123456, null, "/media/films/Inconnu.mkv", at),
            ],
            mapping);

        Assert.Equal(
            [(heat, MatchKind.Tmdb), (alien, MatchKind.Imdb), (brazil, MatchKind.Path), (ran, MatchKind.FileName), (amelie, MatchKind.TitleYear)],
            plan.ToAdd.Select(m => (m.TitleId, m.By)));
        Assert.Equal(["6", "7"], plan.Unmatched.Select(u => u.Source.SourceId));
        Assert.Contains("Plusieurs", plan.Unmatched[0].Reason, StringComparison.Ordinal);
        Assert.Empty(Viewings()); // un aperçu n'écrit rien
    }

    [Fact]
    public void The_import_only_adds_and_two_passes_give_the_same_result()
    {
        var heat = Movie("Heat", 1995, tmdb: 949);
        var alien = Movie("Alien", 1979, tmdb: 348);
        var brazil = Movie("Brazil", 1985, tmdb: 68);
        var titles = new TitleRepository(_db);
        titles.AddViewing(heat, new DateTimeOffset(2025, 4, 2, 8, 0, 0, TimeSpan.Zero)); // même jour, saisi à la main
        titles.AddViewing(brazil, null); // vu sans date
        var imports = new ViewingImportRepository(_db);
        ExternalViewing[] source =
        [
            new("1", "Heat", 1995, 949, null, null, new DateTimeOffset(2025, 4, 2, 21, 30, 0, TimeSpan.Zero)),
            new("2", "Alien", 1979, 348, null, null, new DateTimeOffset(2025, 5, 1, 20, 0, 0, TimeSpan.Zero)),
            new("2b", "Alien", 1979, 348, null, null, new DateTimeOffset(2025, 5, 1, 23, 0, 0, TimeSpan.Zero)), // doublon dans la source
            new("3", "Brazil", 1985, 68, null, null, null),
        ];

        var plan = imports.Plan(source);
        Assert.Equal([alien], plan.ToAdd.Select(m => m.TitleId));
        Assert.Equal([heat, alien, brazil], plan.AlreadyPresent.Select(m => m.TitleId));
        Assert.Equal(1, imports.Apply(plan));
        var after = Viewings();

        Assert.Empty(imports.Plan(source).ToAdd);
        Assert.Equal(0, imports.Apply(plan)); // un aperçu appliqué deux fois n'ajoute rien de plus
        Assert.Equal(after, Viewings());
        Assert.Contains((alien, "2025-05-01T20:00:00.000Z", "import"), after);
        Assert.Equal(3, after.Count);
    }

    [Fact]
    public async Task The_window_is_off_by_default_keeps_the_key_in_the_vault_previews_then_writes_only_the_preview()
    {
        var heat = Movie("Heat", 1995, tmdb: 949);
        Served("a", "Heat", 1995, tmdb: 949, at: new DateTimeOffset(2025, 4, 2, 21, 30, 0, TimeSpan.Zero));
        Served("b", "Inconnu", 2020, path: "/media/films/Inconnu.mkv");
        var settings = new SettingsStore(_db);
        var vault = new MemoryVault();
        using var vm = new JellyfinSyncViewModel(settings, vault, new ViewingImportRepository(_db), server => new JellyfinClient(_http, server, () => vault.Read(SecretStore.JellyfinKey)));

        Assert.False(vm.IsEnabled);
        vm.Address = _address.AbsoluteUri;
        vm.ApiKeyInput = Key;
        Assert.False(vm.ConnectCommand.CanExecute(null)); // désactivée : aucun appel réseau
        Assert.Empty(_requests);

        vm.IsEnabled = true;
        Assert.Null(vm.AddressWarning); // 127.0.0.1 : rien ne quitte cet ordinateur
        await vm.ConnectCommand.ExecuteAsync(null);
        Assert.Equal(Key, vault.Read(SecretStore.JellyfinKey));
        Assert.Equal(string.Empty, vm.ApiKeyInput);
        Assert.Equal(2, vm.Users.Count);
        vm.SelectedUser = vm.Users.Single(u => u.Id == "u1");

        await vm.PreviewCommand.ExecuteAsync(null);
        Assert.True(vm.HasPreview);
        Assert.Equal([heat], vm.ToAdd.Select(m => m.TitleId));
        Assert.Single(vm.Unmatched);
        Assert.Empty(Viewings()); // aperçu : rien d'écrit

        vm.ApplyCommand.Execute(null);
        Assert.True(vm.Changed);
        Assert.Single(Viewings());
        Assert.False(vm.ApplyCommand.CanExecute(null));

        // La clé n'est ni dans les réglages du catalogue (donc ni dans une sauvegarde) ni dans la base.
        using var connection = _db.Open();
        Assert.Empty(connection.Query<string>("SELECT key FROM setting WHERE value LIKE @k;", new { k = "%" + Key + "%" }));
        Assert.Equal("1", settings.Get(JellyfinSyncViewModel.EnabledSetting));
        Assert.Equal("u1", settings.Get(JellyfinSyncViewModel.UserIdSetting));
        Assert.All(_requests, r => Assert.Equal("GET", r.Method));

        vm.Address = "http://192.168.1.10:8096";
        Assert.NotNull(vm.AddressWarning);
    }

    private sealed class MemoryVault : ISecretStore
    {
        private readonly Dictionary<string, string> _values = [];

        public string? Read(string name) => _values.GetValueOrDefault(name);

        public void Write(string name, string secret) => _values[name] = secret;

        public void Delete(string name) => _values.Remove(name);
    }
}
