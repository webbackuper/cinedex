using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;
using Cinedex.Core.Localization;

namespace Cinedex.Android.Refresh;

/// <summary>Accès à l'ordinateur : son adresse et la session ouverte par le PIN ou le QR code.</summary>
public sealed record RefreshConnection(Uri Server, string Session);

/// <summary>La sauvegarde que l'ordinateur propose : nom, date, taille, repère de version.</summary>
public sealed record RemoteBackup(string Name, DateTime CreatedUtc, long Size, string Tag);

/// <summary>Échec de l'actualisation, avec un message à montrer ; <see cref="SignedOut"/> : il faut se reconnecter.</summary>
public sealed class RefreshException : Exception
{
    public RefreshException()
    {
    }

    public RefreshException(string message)
        : base(message)
    {
    }

    public RefreshException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public RefreshException(string message, bool signedOut)
        : base(message) => SignedOut = signedOut;

    public bool SignedOut { get; }
}

/// <summary>
/// Actualisation du téléphone depuis l'affichage web de l'ordinateur, sur le même réseau : connexion par le PIN
/// ou par le lien du QR code (la session est gardée dans le dossier privé de l'application), puis téléchargement
/// de la dernière sauvegarde, repris où il s'était arrêté si la connexion coupe.
/// <para>
/// Ne parle qu'à une adresse du réseau local (adresse privée, ou nom de machine) : un PIN n'est jamais envoyé
/// ailleurs. Rien n'est jamais écrit sur l'ordinateur.
/// </para>
/// </summary>
public sealed class CatalogRefresh(HttpClient http, string stateDirectory)
{
    public const int DefaultPort = 47800;

    private const string CookieName = """cinedex_session""";

    private const string CookieHeader = """Cookie""";

    /// <summary>Sans octet reçu pendant ce temps, la connexion est tenue pour coupée.</summary>
    public TimeSpan Stall { get; init; } = TimeSpan.FromSeconds(30);

    private string StateFile => Path.Combine(stateDirectory, "refresh.txt");

    private string PartFile => Path.Combine(stateDirectory, "refresh.zip.part");

    private string TagFile => Path.Combine(stateDirectory, "refresh.zip.tag");

    private string ImportedFile => Path.Combine(stateDirectory, "refresh.imported");

    /// <summary>La connexion gardée, ou null.</summary>
    public RefreshConnection? Saved
    {
        get
        {
            try
            {
                var lines = File.Exists(StateFile) ? File.ReadAllLines(StateFile) : [];
                return lines.Length >= 2 && Uri.TryCreate(lines[0], UriKind.Absolute, out var server) && lines[1].Length > 0
                    ? new RefreshConnection(server, lines[1])
                    : null;
            }
            catch (IOException)
            {
                return null;
            }
        }
    }

    /// <summary>Repère de la dernière sauvegarde importée par ce moyen : une sauvegarde déjà là n'est pas retéléchargée.</summary>
    public string? ImportedTag => File.Exists(ImportedFile) ? File.ReadAllText(ImportedFile).Trim() : null;

    public void Forget()
    {
        File.Delete(StateFile);
    }

    /// <summary>
    /// « 192.168.1.10 », « 192.168.1.10:47800 » ou « http://salon:47800 » : l'adresse de l'ordinateur, s'il est
    /// sur le réseau local ; null sinon.
    /// </summary>
    public static Uri? ParseServer(string? text)
    {
        var value = text?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        if (!value.Contains("://", StringComparison.Ordinal))
        {
            value = "http://" + value;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp || !IsLocal(uri.Host))
        {
            return null;
        }

        var port = uri.IsDefaultPort && !value.Contains(":80", StringComparison.Ordinal) ? DefaultPort : uri.Port;
        return new UriBuilder(Uri.UriSchemeHttp, uri.Host, port, "/").Uri;
    }

    /// <summary>Le lien du QR code de l'ordinateur (« http://adresse:port/k/jeton ») : adresse et lien, ou null.</summary>
    public static (Uri Server, Uri Link)? ParseLink(string? text)
    {
        if (!Uri.TryCreate(text?.Trim(), UriKind.Absolute, out var link) || link.Scheme != Uri.UriSchemeHttp || !IsLocal(link.Host)
            || !link.AbsolutePath.StartsWith("/k/", StringComparison.Ordinal) || link.AbsolutePath.Length < 10)
        {
            return null;
        }

        return (new UriBuilder(Uri.UriSchemeHttp, link.Host, link.Port, "/").Uri, link);
    }

    /// <summary>Adresse privée (RFC 1918, lien local, VPN de type Tailscale, cette machine) ou nom de machine du réseau local.</summary>
    public static bool IsLocal(string host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (IPAddress.TryParse(host.Trim('[', ']'), out var ip))
        {
            if (IPAddress.IsLoopback(ip))
            {
                return true;
            }

            if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                if (ip.IsIPv4MappedToIPv6)
                {
                    return IsLocal(ip.MapToIPv4().ToString());
                }

                var first = ip.GetAddressBytes()[0];
                return ip.IsIPv6LinkLocal || (first & 0xFE) == 0xFC;
            }

            var b = ip.GetAddressBytes();
            return b[0] == 10
                || (b[0] == 172 && b[1] is >= 16 and <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254)
                || (b[0] == 100 && b[1] is >= 64 and <= 127);
        }

        var name = host.TrimEnd('.').ToLowerInvariant();
        return name.Length > 0 && (!name.Contains('.', StringComparison.Ordinal) || name.EndsWith(".local", StringComparison.Ordinal)
            || name.EndsWith(".lan", StringComparison.Ordinal) || name.EndsWith(".home", StringComparison.Ordinal));
    }

    /// <summary>Connexion par le PIN affiché sur l'ordinateur ; la session est gardée.</summary>
    public async Task<RefreshConnection> SignInAsync(Uri server, string pin, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);
        using var form = new FormUrlEncodedContent([new KeyValuePair<string, string>("pin", pin ?? string.Empty)]);
        using var response = await Send(() => new HttpRequestMessage(HttpMethod.Post, new Uri(server, "login")) { Content = form }, cancellationToken).ConfigureAwait(false);
        if (Session(response) is { } session)
        {
            return Keep(new RefreshConnection(server, session));
        }

        var location = response.Headers.Location?.OriginalString ?? string.Empty;
        throw new RefreshException(location.Contains("e=locked", StringComparison.Ordinal)
            ? Tr.T("Trop de PIN erronés : sur l'ordinateur, arrêtez puis relancez l'affichage web, ou photographiez son QR code.")
            : Tr.T("PIN refusé : vérifiez les six chiffres affichés par l'ordinateur."));
    }

    /// <summary>Connexion par le lien du QR code ; la session est gardée.</summary>
    public async Task<RefreshConnection> SignInWithLinkAsync(Uri server, Uri link, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);
        using var response = await Send(() => new HttpRequestMessage(HttpMethod.Get, link), cancellationToken).ConfigureAwait(false);
        return Session(response) is { } session
            ? Keep(new RefreshConnection(server, session))
            : throw new RefreshException(Tr.T("Ce QR code n'est plus valable : l'affichage web a été relancé. Photographiez le nouveau."));
    }

    /// <summary>La sauvegarde que l'ordinateur propose.</summary>
    public async Task<RemoteBackup> InfoAsync(RefreshConnection connection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        using var response = await Send(() => Request(connection, "api/phone"), cancellationToken).ConfigureAwait(false);
        Check(response);
        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        return new RemoteBackup(
            root.GetProperty("name").GetString() ?? "cinedex.zip",
            root.GetProperty("createdUtc").GetDateTime(),
            root.GetProperty("size").GetInt64(),
            root.GetProperty("tag").GetString() ?? string.Empty);
    }

    /// <summary>
    /// Télécharge la sauvegarde dans le dossier privé ; une partie déjà reçue de la même sauvegarde n'est pas
    /// redemandée. Renvoie le chemin du fichier complet. Coupé en route : la partie reçue est gardée pour la suite.
    /// </summary>
    public async Task<string> DownloadAsync(RefreshConnection connection, RemoteBackup backup, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(backup);
        Directory.CreateDirectory(stateDirectory);
        var tag = File.Exists(TagFile) ? File.ReadAllText(TagFile).Trim() : null;
        if (tag != backup.Tag)
        {
            // Une autre sauvegarde : ce qui avait été reçu ne sert plus.
            File.Delete(PartFile);
            File.WriteAllText(TagFile, backup.Tag);
        }

        var offset = File.Exists(PartFile) ? new FileInfo(PartFile).Length : 0;
        if (offset >= backup.Size && offset > 0)
        {
            progress?.Report(1);
            return PartFile;
        }

        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stall.CancelAfter(Stall);
        HttpResponseMessage response;
        try
        {
            response = await Send(
                () =>
                {
                    var request = Request(connection, "api/phone/backup");
                    if (offset > 0)
                    {
                        request.Headers.Range = new RangeHeaderValue(offset, null);
                        request.Headers.IfRange = new RangeConditionHeaderValue(new EntityTagHeaderValue("\"" + backup.Tag + "\""));
                    }

                    return request;
                },
                stall.Token,
                HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new RefreshException(Tr.T("L'ordinateur ne répond plus. Rapprochez-vous du Wi-Fi puis réessayez : le téléchargement reprendra où il s'était arrêté."));
        }

        using (response)
        {
            Check(response);
            var append = response.StatusCode == HttpStatusCode.PartialContent;
            if (!append)
            {
                offset = 0;
            }

            var received = offset;
            var buffer = new byte[81920];
            try
            {
                await using var body = await response.Content.ReadAsStreamAsync(stall.Token).ConfigureAwait(false);
                await using var file = new FileStream(PartFile, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None);
                while (true)
                {
                    stall.CancelAfter(Stall);
                    var read = await body.ReadAsync(buffer, stall.Token).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    received += read;
                    progress?.Report(backup.Size > 0 ? (double)received / backup.Size : 0);
                }
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                throw new RefreshException(
                    Tr.F("Connexion coupée après {0} Mo sur {1} : réessayez, le téléchargement reprendra où il s'était arrêté.", received / (1024 * 1024), Math.Max(1, backup.Size / (1024 * 1024))),
                    ex);
            }
        }

        if (new FileInfo(PartFile).Length != backup.Size)
        {
            throw new RefreshException(Tr.T("Sauvegarde incomplète : réessayez, le téléchargement reprendra où il s'était arrêté."));
        }

        return PartFile;
    }

    /// <summary>La sauvegarde est importée : on retient son repère et on efface le fichier reçu.</summary>
    public void Imported(RemoteBackup backup)
    {
        ArgumentNullException.ThrowIfNull(backup);
        File.WriteAllText(ImportedFile, backup.Tag);
        Discard();
    }

    /// <summary>Efface ce qui a été reçu (sauvegarde refusée à l'import, par exemple).</summary>
    public void Discard()
    {
        File.Delete(PartFile);
        File.Delete(TagFile);
    }

    private RefreshConnection Keep(RefreshConnection connection)
    {
        Directory.CreateDirectory(stateDirectory);
        File.WriteAllLines(StateFile, [connection.Server.ToString(), connection.Session]);
        return connection;
    }

    private static HttpRequestMessage Request(RefreshConnection connection, string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, new Uri(connection.Server, path));
        request.Headers.Add(CookieHeader, CookieName + "=" + connection.Session);
        return request;
    }

    private async Task<HttpResponseMessage> Send(Func<HttpRequestMessage> create, CancellationToken cancellationToken, HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead)
    {
        using var request = create();
        try
        {
            return await http.SendAsync(request, completion, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new RefreshException(Tr.F("Ordinateur injoignable ({0}) : même Wi-Fi ? Affichage web démarré, avec le réseau local ?", request.RequestUri?.Authority ?? string.Empty), ex);
        }
    }

    private void Check(HttpResponseMessage response)
    {
        switch (response.StatusCode)
        {
            case HttpStatusCode.OK or HttpStatusCode.PartialContent:
                return;
            case HttpStatusCode.Unauthorized:
                Forget();
                throw new RefreshException(Tr.T("L'ordinateur ne reconnaît plus ce téléphone (affichage web relancé) : reconnectez-vous avec le PIN ou le QR code."), signedOut: true);
            case HttpStatusCode.NotFound:
                throw new RefreshException(Tr.T("L'ordinateur ne propose pas de sauvegarde : dans « Affichage web », cochez « Le téléphone peut télécharger la dernière sauvegarde », et créez une sauvegarde."));
            default:
                throw new RefreshException(Tr.F("L'ordinateur a répondu {0}.", ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture)));
        }
    }

    private static string? Session(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            return null;
        }

        foreach (var cookie in cookies)
        {
            if (cookie.StartsWith(CookieName + "=", StringComparison.Ordinal))
            {
                var value = cookie[(CookieName.Length + 1)..].Split(';')[0];
                return value.Length > 0 ? value : null;
            }
        }

        return null;
    }
}
