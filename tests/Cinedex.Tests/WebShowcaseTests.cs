using System.Net;
using System.Text.Json;
using Cinedex.Core.Titles;
using Cinedex.Data;
using Cinedex.Web;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Cinedex.Tests;

/// <summary>
/// Affichage web « façon Netflix ». Les exigences de sécurité d'abord : rien sans jeton ni PIN, un hôte
/// étranger refusé, un PIN qui se bloque, une base qui ne peut pas être modifiée, rien de privé dans les
/// réponses. Puis le contenu : les rangées, la fiche, la recherche.
/// </summary>
public sealed class WebShowcaseTests : IAsyncLifetime
{
    private readonly TempDirectory _temp = new();
    private ShowcaseServer? _server;
    private long _heat;
    private long _wish;
    private long _alien;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ShowcaseServer Server => _server!;

    public async ValueTask InitializeAsync()
    {
        var path = Path.Combine(_temp.Path, "cinedex.db");
        var db = new CatalogDatabase(path);
        db.Initialize(_temp.Path);
        var titles = new TitleRepository(db);
        _heat = titles.Add(new NewTitle(TitleKind.Movie, "Heat", 1995));
        _alien = titles.Add(new NewTitle(TitleKind.Movie, "Alien", 1979));
        _wish = titles.Add(new NewTitle(TitleKind.Movie, "Film souhaité", 2024));
        titles.SetOwned([_wish], false);
        using (var connection = db.Open())
        {
            connection.Execute(
                "UPDATE title SET overview = 'Un <b>braquage</b>.', trailer_url = 'https://www.youtube.com/watch?v=dQw4w9WgXcQ', imdb_rating = 8.3, comments = 'note privée' WHERE id = @_heat;",
                new { _heat });
        }

        SqliteConnection.ClearAllPools();
        var catalog = new ShowcaseCatalog(CatalogDatabase.OpenReadOnly(path), Path.Combine(_temp.Path, "images"), "Mes films", mountedLabels: () => []);
        _server = await ShowcaseServer.StartAsync(catalog, new ShowcaseOptions(AllowLan: false, Port: 0));
        _server.PinDelay = TimeSpan.Zero;
    }

    public async ValueTask DisposeAsync()
    {
        if (_server is not null)
        {
            await _server.DisposeAsync();
        }

        _temp.Dispose();
    }

    private HttpClient Client(string? session = null)
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            BaseAddress = new Uri(Server.LocalUrl),
        };
        if (session is not null)
        {
            client.DefaultRequestHeaders.Add("Cookie", $"{ShowcaseServer.CookieName}={session}");
        }

        return client;
    }

    private async Task<string> SignInAsync()
    {
        using var client = Client();
        using var response = await client.GetAsync(new Uri("k/" + Server.Access.Token, UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/", response.Headers.Location?.OriginalString);
        var cookie = response.Headers.GetValues("Set-Cookie").Single();
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        return cookie.Split(';')[0].Split('=', 2)[1];
    }

    [Fact]
    public async Task Nothing_is_served_without_the_token_or_the_pin()
    {
        using var client = Client();
        using var page = await client.GetAsync(new Uri("/", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Redirect, page.StatusCode);
        Assert.Equal("/login", page.Headers.Location?.OriginalString);

        foreach (var path in new[] { "/api/home", $"/api/title/{_heat}", "/api/search?q=heat", $"/img/t/{_heat}/poster" })
        {
            using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        using var forged = Client("une-session-inventee");
        using var refused = await forged.GetAsync(new Uri("/api/home", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }

    [Fact]
    public async Task A_wrong_link_sends_back_to_the_code_page()
    {
        using var client = Client();
        using var response = await client.GetAsync(new Uri("k/" + new string('A', 43), UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/login?e=link", response.Headers.Location?.OriginalString);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task The_link_of_the_qr_code_opens_a_session()
    {
        Assert.StartsWith(Server.LocalUrl + "k/", Server.AccessLink, StringComparison.Ordinal);
        Assert.Empty(Server.LanUrls);
        var session = await SignInAsync();
        using var client = Client(session);
        using var response = await client.GetAsync(new Uri("/api/home", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task The_whole_backup_is_never_served_even_to_a_signed_in_device()
    {
        // L'envoi de la sauvegarde au téléphone a été retiré : ses anciennes adresses ne répondent plus.
        var session = await SignInAsync();
        using var client = Client(session);
        foreach (var path in new[] { "/api/phone", "/api/phone/backup" })
        {
            using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.NotEqual("application/zip", response.Content.Headers.ContentType?.MediaType);
        }
    }

    [Fact]
    public async Task A_foreign_host_name_is_refused()
    {
        var session = await SignInAsync();
        using var client = Client(session);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/home");
        request.Headers.Host = "rebinding.example.com";
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Every_response_carries_the_security_headers()
    {
        using var client = Client();
        using var response = await client.GetAsync(new Uri("/login", UriKind.Relative), Ct);
        var csp = string.Join(' ', response.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("default-src 'none'", csp, StringComparison.Ordinal);
        Assert.Contains("script-src 'self'", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe", csp, StringComparison.Ordinal);
        Assert.Contains("frame-ancestors 'none'", csp, StringComparison.Ordinal);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.False(response.Headers.Contains("Server"));
    }

    [Fact]
    public async Task The_pin_opens_a_session_and_locks_after_too_many_errors_from_a_device()
    {
        using var client = Client();
        var wrong = Server.Access.Pin == "000000" ? "111111" : "000000";

        using (var ok = await PostPinAsync(client, Server.Access.Pin))
        {
            Assert.Equal("/", ok.Headers.Location?.OriginalString);
            Assert.True(ok.Headers.Contains("Set-Cookie"));
        }

        for (var i = 0; i < ShowcaseAccess.MaxPinFailuresPerClient; i++)
        {
            using var refused = await PostPinAsync(client, wrong);
            Assert.False(refused.Headers.Contains("Set-Cookie"));
        }

        Assert.Equal(ShowcaseAccess.MaxPinFailuresPerClient, Server.Access.PinFailures);
        using var locked = await PostPinAsync(client, Server.Access.Pin);
        Assert.Equal("/login?e=locked", locked.Headers.Location?.OriginalString);
        Assert.False(locked.Headers.Contains("Set-Cookie"));

        // Le lien du QR code, lui, reste valable.
        await SignInAsync();
    }

    [Fact]
    public async Task A_pin_posted_from_another_site_is_refused()
    {
        using var client = Client();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/login")
        {
            Content = new FormUrlEncodedContent([new("pin", Server.Access.Pin)]),
        };
        request.Headers.Add("Origin", "https://evil.example");
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, Server.Access.SessionCount);
    }

    private static async Task<HttpResponseMessage> PostPinAsync(HttpClient client, string pin) =>
        await client.PostAsync(new Uri("/login", UriKind.Relative), new FormUrlEncodedContent([new("pin", pin)]), Ct);

    [Fact]
    public async Task The_home_page_shows_owned_titles_and_never_the_wishlist_or_private_notes()
    {
        var session = await SignInAsync();
        using var client = Client(session);
        var json = await client.GetStringAsync(new Uri("/api/home", UriKind.Relative), Ct);
        Assert.Contains("\"Heat\"", json, StringComparison.Ordinal);
        Assert.Contains("\"Alien\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("souhaité", json, StringComparison.Ordinal);
        Assert.DoesNotContain("privée", json, StringComparison.Ordinal);
        Assert.DoesNotContain(_temp.Path, json, StringComparison.Ordinal);

        using var document = JsonDocument.Parse(json);
        var rows = document.RootElement.GetProperty("home").GetProperty("rows");
        Assert.Contains(rows.EnumerateArray(), r => r.GetProperty("key").GetString() == "added");
        Assert.Equal("Mes films", document.RootElement.GetProperty("home").GetProperty("name").GetString());
        Assert.True(document.RootElement.GetProperty("labels").GetProperty("trailer").GetString()?.Length > 0);
    }

    [Fact]
    public async Task The_detail_gives_the_trailer_id_only_and_hides_the_wishlist()
    {
        var session = await SignInAsync();
        using var client = Client(session);
        var json = await client.GetStringAsync(new Uri($"/api/title/{_heat}", UriKind.Relative), Ct);
        using var document = JsonDocument.Parse(json);
        Assert.Equal("dQw4w9WgXcQ", document.RootElement.GetProperty("trailer").GetString());
        Assert.DoesNotContain("youtube.com/watch", json, StringComparison.Ordinal);
        Assert.DoesNotContain("privée", json, StringComparison.Ordinal);
        // Le synopsis reste du texte : la page l'écrit avec textContent.
        Assert.Equal("Un <b>braquage</b>.", document.RootElement.GetProperty("overview").GetString());

        using var wish = await client.GetAsync(new Uri($"/api/title/{_wish}", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.NotFound, wish.StatusCode);
        using var image = await client.GetAsync(new Uri($"/img/t/{_alien}/poster", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.NotFound, image.StatusCode);
        using var role = await client.GetAsync(new Uri($"/img/t/{_alien}/..%2F..%2Fcinedex.db", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.NotFound, role.StatusCode);
    }

    [Fact]
    public async Task Search_ignores_accents_and_case()
    {
        var session = await SignInAsync();
        using var client = Client(session);
        var json = await client.GetStringAsync(new Uri("/api/search?q=ALÏEN", UriKind.Relative), Ct);
        Assert.Contains("\"Alien\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Heat", json, StringComparison.Ordinal);
        Assert.Equal("[]", await client.GetStringAsync(new Uri("/api/search?q=souhait", UriKind.Relative), Ct));
    }

    [Fact]
    public async Task The_page_and_its_script_are_served_once_signed_in()
    {
        var session = await SignInAsync();
        using var client = Client(session);
        var page = await client.GetStringAsync(new Uri("/", UriKind.Relative), Ct);
        Assert.Contains("<script src=\"/app.js\" defer></script>", page, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>", page, StringComparison.Ordinal);
        var script = await client.GetStringAsync(new Uri("/app.js", UriKind.Relative), Ct);
        Assert.DoesNotContain("innerHTML", script, StringComparison.Ordinal);
        Assert.DoesNotContain("eval(", script, StringComparison.Ordinal);
    }

    [Fact]
    public void The_showcase_database_cannot_be_written()
    {
        var path = Path.Combine(_temp.Path, "cinedex.db");
        var readOnly = CatalogDatabase.OpenReadOnly(path);
        using var connection = readOnly.Open();
        Assert.Throws<SqliteException>(() => connection.Execute("UPDATE title SET title = 'X';"));
        Assert.Throws<InvalidOperationException>(() => readOnly.Initialize(_temp.Path));
        Assert.Throws<FileNotFoundException>(() => CatalogDatabase.OpenReadOnly(Path.Combine(_temp.Path, "absente.db")));
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/embed/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/watch?feature=x&v=dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://youtube.com.evil.example/watch?v=dQw4w9WgXcQ", null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ\"><script>", null)]
    [InlineData("https://vimeo.com/12345", null)]
    [InlineData(null, null)]
    public void Only_a_checked_youtube_id_reaches_the_page(string? url, string? expected) =>
        Assert.Equal(expected, Trailers.YouTubeId(url));

    [Theory]
    [InlineData("192.168.1.20", true)]
    [InlineData("10.0.0.5", true)]
    [InlineData("172.20.1.1", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("100.101.102.103", true)]
    [InlineData("8.8.8.8", false)]
    [InlineData("172.32.0.1", false)]
    [InlineData("2001:4860:4860::8888", false)]
    [InlineData("fe80::1", true)]
    public void Only_private_addresses_are_served(string address, bool expected) =>
        Assert.Equal(expected, LocalAddresses.IsPrivate(IPAddress.Parse(address)));

    [Fact]
    public void Each_activation_draws_new_secrets()
    {
        var first = new ShowcaseAccess();
        var second = new ShowcaseAccess();
        Assert.NotEqual(first.Token, second.Token);
        Assert.Equal(43, first.Token.Length);
        Assert.Matches("^[0-9]{6}$", first.Pin);
        Assert.False(first.IsToken(second.Token));
        Assert.False(first.IsSession(null));
    }

    [Fact]
    public void A_device_that_guesses_wrong_locks_only_itself_until_the_global_limit()
    {
        var access = new ShowcaseAccess();
        var wrong = access.Pin == "000000" ? "111111" : "000000";
        for (var i = 0; i < ShowcaseAccess.MaxPinFailuresPerClient; i++)
        {
            access.TryPin(wrong, "192.168.1.66");
        }

        Assert.Equal(PinResult.Locked, access.TryPin(access.Pin, "192.168.1.66"));
        Assert.True(access.PinLockedFor("192.168.1.66"));
        Assert.False(access.PinLocked);
        Assert.Equal(PinResult.Accepted, access.TryPin(access.Pin, "192.168.1.20"));

        // Au-delà du plafond global, le PIN est refusé à tous : la force brute reste bornée, même en changeant d'adresse.
        for (var i = 0; access.PinFailures < ShowcaseAccess.MaxPinFailures; i++)
        {
            access.TryPin(wrong, "10.0.0." + (i / (ShowcaseAccess.MaxPinFailuresPerClient - 1)));
        }

        Assert.True(access.PinLocked);
        Assert.Equal(PinResult.Locked, access.TryPin(access.Pin, "192.168.1.20"));
    }

    [Fact]
    public void A_session_closes_after_twelve_idle_hours_and_each_visit_extends_it()
    {
        var clock = new Clock();
        var access = new ShowcaseAccess(clock);
        var session = access.OpenSession();

        clock.Now += TimeSpan.FromHours(11);
        Assert.True(access.IsSession(session));
        clock.Now += TimeSpan.FromHours(11);
        Assert.True(access.IsSession(session));
        clock.Now += ShowcaseAccess.SessionIdleLimit + TimeSpan.FromMinutes(1);
        Assert.False(access.IsSession(session));
        Assert.Equal(0, access.SessionCount);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void Sessions_are_capped()
    {
        var access = new ShowcaseAccess();
        var firstSession = access.OpenSession();
        for (var i = 0; i < ShowcaseAccess.MaxSessions + 5; i++)
        {
            access.OpenSession();
        }

        Assert.Equal(ShowcaseAccess.MaxSessions, access.SessionCount);
        Assert.False(access.IsSession(firstSession));
    }

    [Theory]
    [InlineData("Science-Fiction", "science-fiction")]
    [InlineData("Comédie dramatique", "comedie-dramatique")]
    [InlineData("À voir !", "a-voir")]
    public void Row_keys_are_safe_in_an_address(string name, string expected) =>
        Assert.Equal(expected, ShowcaseCatalog.Slug(name));

    [Fact]
    public void The_qr_code_is_a_png()
    {
        var png = QrCode.Png("http://192.168.1.20:47800/k/abc");
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], png[..4]);
    }

    [Fact]
    public async Task A_port_below_1024_is_refused()
    {
        var catalog = new ShowcaseCatalog(CatalogDatabase.OpenReadOnly(Path.Combine(_temp.Path, "cinedex.db")), _temp.Path, "x", mountedLabels: () => []);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ShowcaseServer.StartAsync(catalog, new ShowcaseOptions(Port: 80), cancellationToken: Ct));
    }
}
