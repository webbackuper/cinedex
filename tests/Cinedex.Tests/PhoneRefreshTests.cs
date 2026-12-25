using System.IO.Compression;
using System.Net;
using Cinedex.Android.Refresh;
using Cinedex.Android.ViewModels;
using Cinedex.Core.Titles;
using Cinedex.Data;
using Cinedex.Web;
using Dapper;

namespace Cinedex.Tests;

/// <summary>
/// Actualisation du téléphone par le réseau local : l'affichage web de l'ordinateur sert la dernière sauvegarde
/// derrière sa session (PIN ou QR code), le téléphone la télécharge (avec reprise) et l'importe après les mêmes
/// contrôles qu'une restauration.
/// </summary>
public sealed class PhoneRefreshTests : IAsyncLifetime
{
    private readonly TempDirectory _temp = new();
    private string _dump = string.Empty;
    private string? _served;
    private ShowcaseServer? _server;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ShowcaseServer Server => _server!;

    private string PhoneRoot => Path.Combine(_temp.Path, "phone");

    public async ValueTask InitializeAsync()
    {
        var path = Path.Combine(_temp.Path, "cinedex.db");
        var db = new CatalogDatabase(path);
        db.Initialize(_temp.Path);
        var titles = new TitleRepository(db);
        titles.Add(new NewTitle(TitleKind.Movie, "Heat", 1995));
        titles.Add(new NewTitle(TitleKind.Movie, "Alien", 1979));
        _dump = Dump("cinedex-films-1.zip", db, imageBytes: 1_500_000);
        _served = _dump;

        var catalog = new ShowcaseCatalog(CatalogDatabase.OpenReadOnly(path), Path.Combine(_temp.Path, "images"), "Mes films", mountedLabels: () => []);
        _server = await ShowcaseServer.StartAsync(catalog, new ShowcaseOptions(AllowLan: false, Port: 0, PhoneBackup: () => _served));
        _server.PinDelay = TimeSpan.Zero;
    }

    public async ValueTask DisposeAsync()
    {
        if (_server is not null)
        {
            await _server.DisposeAsync();
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        _temp.Dispose();
    }

    /// <summary>Sauvegarde comme celles de Cinedex : la base (copie cohérente) et des images.</summary>
    private string Dump(string name, CatalogDatabase db, int imageBytes = 1000, byte[]? database = null)
    {
        var target = Path.Combine(_temp.Path, "dumps", name);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var copy = Path.Combine(_temp.Path, Guid.NewGuid().ToString("N") + ".db");
        using (var connection = db.Open())
        {
            connection.Execute("VACUUM INTO @copy;", new { copy });
        }

        using (var zip = ZipFile.Open(target, ZipArchiveMode.Create))
        {
            if (database is null)
            {
                zip.CreateEntryFromFile(copy, "database/cinedex.db");
            }
            else
            {
                using var stream = zip.CreateEntry("database/cinedex.db").Open();
                stream.Write(database);
            }

            var image = new byte[imageBytes];
            new Random(7).NextBytes(image);
            using var entry = zip.CreateEntry("images/t/1/poster.jpg", CompressionLevel.NoCompression).Open();
            entry.Write(image);
        }

        File.Delete(copy);
        return target;
    }

    private static HttpClient Http(HttpMessageHandler? handler = null) =>
        new(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(30) };

    private (CatalogViewModel Vm, CatalogRefresh Refresh, PortableCatalog Phone) Phone(HttpMessageHandler? handler = null)
    {
        var phone = new PortableCatalog(PhoneRoot);
        var refresh = new CatalogRefresh(Http(handler), Path.Combine(PhoneRoot, "refresh"));
        return (new CatalogViewModel(phone, refresh), refresh, phone);
    }

    [Fact]
    public async Task With_the_pin_once_then_one_gesture_the_phone_gets_the_latest_backup()
    {
        var (vm, refresh, phone) = Phone();
        Assert.False(vm.HasCatalog);

        // Premier geste : pas de connexion, on demande l'adresse et le PIN.
        await vm.RefreshAsync(Ct);
        Assert.True(vm.IsConnectVisible);

        vm.ServerText = new Uri(Server.LocalUrl).Authority;
        vm.PinText = Server.Access.Pin;
        await vm.ConnectAsync(Ct);
        Assert.True(vm.HasCatalog, vm.RefreshMessage);
        Assert.Equal(["Alien", "Heat"], vm.Titles.Select(t => t.Title).Order(StringComparer.Ordinal));
        Assert.False(vm.IsConnectVisible);
        Assert.Empty(vm.PinText);
        Assert.True(File.Exists(Path.Combine(phone.ImagesDirectory, "t", "1", "poster.jpg")));
        Assert.False(File.Exists(Path.Combine(PhoneRoot, "refresh", "refresh.zip.part")));

        // Ensuite, un geste : même sauvegarde, rien n'est retéléchargé.
        await vm.RefreshAsync(Ct);
        Assert.StartsWith("Déjà à jour", vm.RefreshMessage, StringComparison.Ordinal);
        Assert.NotNull(refresh.Saved);
    }

    [Fact]
    public async Task The_qr_code_link_signs_the_phone_in()
    {
        var (vm, _, _) = Phone();
        await vm.ConnectWithLinkAsync(Server.AccessLink, Ct);
        Assert.True(vm.HasCatalog, vm.RefreshMessage);

        var (other, _, _) = Phone();
        await other.ConnectWithLinkAsync("https://exemple.com/k/abcdefghijkl", Ct);
        Assert.True(other.IsConnectVisible);
    }

    [Fact]
    public async Task Without_a_valid_session_nothing_is_served()
    {
        var url = new Uri(new Uri(Server.LocalUrl), "api/phone/backup");
        using var http = Http();

        using (var anonymous = await http.GetAsync(url, Ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }

        using (var forged = new HttpRequestMessage(HttpMethod.Get, url))
        {
            forged.Headers.Add("Cookie", ShowcaseServer.CookieName + "=" + new string('A', 43));
            using var response = await http.SendAsync(forged, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        // Mauvais PIN : rien de gardé, rien d'importé.
        var (vm, refresh, _) = Phone();
        vm.ServerText = new Uri(Server.LocalUrl).Authority;
        vm.PinText = Server.Access.Pin == "000000" ? "111111" : "000000";
        await vm.ConnectAsync(Ct);
        Assert.StartsWith("PIN refusé", vm.RefreshMessage, StringComparison.Ordinal);
        Assert.Null(refresh.Saved);
        Assert.False(vm.HasCatalog);

        // Session périmée (affichage web relancé) : oubliée, on redemande le PIN.
        Directory.CreateDirectory(Path.Combine(PhoneRoot, "refresh"));
        File.WriteAllLines(Path.Combine(PhoneRoot, "refresh", "refresh.txt"), [Server.LocalUrl, "perimee"]);
        await vm.RefreshAsync(Ct);
        Assert.True(vm.IsConnectVisible);
        Assert.Null(refresh.Saved);
        Assert.False(vm.HasCatalog);
    }

    [Fact]
    public async Task Nothing_is_served_until_the_computer_allows_it()
    {
        _served = null;
        var (vm, _, _) = Phone();
        vm.ServerText = new Uri(Server.LocalUrl).Authority;
        vm.PinText = Server.Access.Pin;
        await vm.ConnectAsync(Ct);
        Assert.False(vm.HasCatalog);
        Assert.Contains("ne propose pas de sauvegarde", vm.RefreshMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_cut_download_resumes_where_it_stopped()
    {
        var cutting = new CuttingHandler(cutAfter: 400_000);
        var (vm, refresh, _) = Phone(cutting);
        vm.ServerText = new Uri(Server.LocalUrl).Authority;
        vm.PinText = Server.Access.Pin;
        await vm.ConnectAsync(Ct);

        // Coupé : la partie reçue est gardée, le catalogue du téléphone n'a pas changé.
        Assert.False(vm.HasCatalog);
        Assert.Contains("reprendra", vm.RefreshMessage, StringComparison.Ordinal);
        var part = new FileInfo(Path.Combine(PhoneRoot, "refresh", "refresh.zip.part"));
        Assert.True(part.Length >= 400_000 && part.Length < new FileInfo(_dump).Length, part.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));

        // Nouvel essai : seule la suite est demandée (206), et le tout est importé.
        cutting.CutAfter = null;
        await vm.RefreshAsync(Ct);
        Assert.True(vm.HasCatalog, vm.RefreshMessage);
        Assert.Equal(HttpStatusCode.PartialContent, cutting.LastStatus);
        Assert.Equal(part.Length, cutting.LastRangeFrom);
        Assert.NotNull(refresh.ImportedTag);
    }

    [Fact]
    public async Task A_newer_backup_is_downloaded_whole_and_a_damaged_one_changes_nothing()
    {
        var (vm, _, _) = Phone();
        vm.ServerText = new Uri(Server.LocalUrl).Authority;
        vm.PinText = Server.Access.Pin;
        await vm.ConnectAsync(Ct);
        Assert.Equal(2, vm.Titles.Count);

        // Sauvegarde dont la base est illisible : refusée comme à la restauration, le téléphone garde la sienne.
        var db = new CatalogDatabase(Path.Combine(_temp.Path, "cinedex.db"));
        _served = Dump("cinedex-films-2.zip", db, database: [.. "SQLite format 3\0"u8, .. new byte[5000]]);
        await vm.RefreshAsync(Ct);
        Assert.StartsWith("Import impossible", vm.RefreshMessage, StringComparison.Ordinal);
        Assert.Contains("base utilisable", vm.RefreshMessage, StringComparison.Ordinal);
        Assert.Equal(2, vm.Titles.Count);
        Assert.False(File.Exists(Path.Combine(PhoneRoot, "refresh", "refresh.zip.part")));

        // Une sauvegarde plus récente et saine : téléchargée et importée.
        new TitleRepository(db).Add(new NewTitle(TitleKind.Movie, "Ran", 1985));
        _served = Dump("cinedex-films-3.zip", db);
        await vm.RefreshAsync(Ct);
        Assert.Equal(3, vm.Titles.Count);
    }

    [Theory]
    [InlineData("192.168.1.10", "http://192.168.1.10:47800/")]
    [InlineData("192.168.1.10:5000", "http://192.168.1.10:5000/")]
    [InlineData("http://10.0.0.2:47800/k/xyz", "http://10.0.0.2:47800/")]
    [InlineData("salon:47800", "http://salon:47800/")]
    [InlineData("pc-salon.local", "http://pc-salon.local:47800/")]
    [InlineData("100.101.102.103", "http://100.101.102.103:47800/")]
    [InlineData("8.8.8.8", null)]
    [InlineData("exemple.com", null)]
    [InlineData("https://192.168.1.10", null)]
    [InlineData("", null)]
    public void Only_a_computer_of_the_local_network_is_accepted(string text, string? expected)
    {
        Assert.Equal(expected, CatalogRefresh.ParseServer(text)?.ToString());
    }

    /// <summary>Coupe le corps de la sauvegarde après <see cref="CutAfter"/> octets, comme un Wi-Fi qui décroche.</summary>
    private sealed class CuttingHandler(long? cutAfter) : DelegatingHandler(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        public long? CutAfter { get; set; } = cutAfter;

        public HttpStatusCode? LastStatus { get; private set; }

        public long? LastRangeFrom { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            if (request.RequestUri!.AbsolutePath.EndsWith("/backup", StringComparison.Ordinal))
            {
                LastStatus = response.StatusCode;
                LastRangeFrom = request.Headers.Range?.Ranges.First().From;
                if (CutAfter is { } cut)
                {
                    var body = await response.Content.ReadAsStreamAsync(cancellationToken);
                    var headers = response.Content.Headers.ToList();
                    response.Content = new StreamContent(new CutStream(body, cut));
                    foreach (var (name, values) in headers)
                    {
                        response.Content.Headers.TryAddWithoutValidation(name, values);
                    }
                }
            }

            return response;
        }
    }

    private sealed class CutStream(Stream inner, long cut) : Stream
    {
        private long _read;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => _read; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_read >= cut)
            {
                throw new IOException("connexion coupée (test)");
            }

            var read = await inner.ReadAsync(buffer[..(int)Math.Min(buffer.Length, cut - _read)], cancellationToken);
            _read += read;
            return read;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
