using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Cinedex.Metadata.Jellyfin;

/// <summary>Un compte du serveur Jellyfin ou Emby.</summary>
public sealed record JellyfinUser(string Id, string Name);

/// <summary>Ce que le serveur dit de lui-même, sans authentification.</summary>
public sealed record JellyfinServerInfo(string? ServerName, string? Version, string? ProductName);

/// <summary>Un film marqué vu sur le serveur, avec ce qu'il faut pour le rapprocher d'un titre du catalogue.</summary>
public sealed record JellyfinPlayed(
    string ItemId,
    string Name,
    int? Year,
    int? TmdbId,
    string? ImdbId,
    string? Path,
    DateTimeOffset? LastPlayed,
    int PlayCount);

/// <summary>
/// Client de lecture de l'API Jellyfin (compatible Emby) : informations publiques du serveur, comptes, films
/// vus d'un compte. Il n'envoie que des requêtes GET : rien n'est jamais écrit côté serveur. La clé d'API voyage
/// dans un en-tête, jamais dans l'adresse, et n'apparaît dans aucun message d'erreur.
/// </summary>
public sealed class JellyfinClient
{
    public const int PageSize = 500;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly Uri _server;
    private readonly Func<string?> _apiKey;

    /// <param name="server">Adresse du serveur, par exemple http://192.168.1.10:8096/ (un chemin de base est gardé).</param>
    /// <param name="apiKey">Relue à chaque requête, depuis le coffre du système.</param>
    public JellyfinClient(HttpClient http, Uri server, Func<string?> apiKey)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(apiKey);
        if (server.Scheme != Uri.UriSchemeHttp && server.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException("Adresse http ou https attendue.", nameof(server));
        }

        _http = http;
        _server = server.AbsoluteUri.EndsWith('/') ? server : new Uri(server.AbsoluteUri + "/");
        _apiKey = apiKey;
    }

    /// <summary>
    /// Lit une adresse saisie (« 192.168.1.10:8096 » devient http://192.168.1.10:8096/). Faux si elle n'est pas
    /// une adresse http ou https, ou si elle contient un identifiant ou un mot de passe.
    /// </summary>
    public static bool TryParseAddress(string? text, out Uri address)
    {
        address = null!;
        var value = text?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        if (!value.Contains("://", StringComparison.Ordinal))
        {
            value = "http://" + value;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var parsed)
            || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(parsed.UserInfo)
            || !string.IsNullOrEmpty(parsed.Query))
        {
            return false;
        }

        address = new Uri(parsed.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/");
        return true;
    }

    /// <summary>Vrai si l'adresse est en HTTP et quitte cet ordinateur : la clé et les données y circulent en clair.</summary>
    public static bool IsInsecure(Uri address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return address.Scheme == Uri.UriSchemeHttp && !address.IsLoopback;
    }

    public Uri Server => _server;

    public async Task<JellyfinServerInfo> ServerInfoAsync(CancellationToken cancellationToken = default) =>
        await GetAsync<JellyfinServerInfo>("System/Info/Public", authenticated: false, cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<JellyfinUser>> UsersAsync(CancellationToken cancellationToken = default)
    {
        var users = await GetAsync<List<UserDto>>("Users", authenticated: true, cancellationToken).ConfigureAwait(false);
        return users
            .Where(u => !string.IsNullOrWhiteSpace(u.Id))
            .Select(u => new JellyfinUser(u.Id!, u.Name ?? u.Id!))
            .OrderBy(u => u.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Films vus du compte, lus page par page (<see cref="PageSize"/>).</summary>
    public async Task<IReadOnlyList<JellyfinPlayed>> PlayedMoviesAsync(string userId, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        var result = new List<JellyfinPlayed>();
        var start = 0;
        while (true)
        {
            var page = await GetAsync<ItemsDto>(
                $"Users/{Uri.EscapeDataString(userId)}/Items?Recursive=true&IncludeItemTypes=Movie&Filters=IsPlayed&Fields=ProviderIds,Path&EnableUserData=true&EnableImages=false&SortBy=SortName&StartIndex={start}&Limit={PageSize}",
                authenticated: true,
                cancellationToken).ConfigureAwait(false);
            var items = page.Items ?? [];
            result.AddRange(items.Where(i => !string.IsNullOrWhiteSpace(i.Id)).Select(ToPlayed));
            progress?.Report(result.Count);
            start += items.Count;
            if (items.Count == 0 || start >= page.TotalRecordCount)
            {
                return result;
            }
        }
    }

    private static JellyfinPlayed ToPlayed(ItemDto item)
    {
        string? Provider(string name) =>
            item.ProviderIds?.FirstOrDefault(p => string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase)).Value is { Length: > 0 } v ? v.Trim() : null;

        var tmdb = int.TryParse(Provider("Tmdb"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : (int?)null;
        var imdb = Provider("Imdb") is { } i && i.StartsWith("tt", StringComparison.OrdinalIgnoreCase) && i.Length > 2 && i[2..].All(char.IsAsciiDigit)
            ? "tt" + i[2..]
            : null;
        return new JellyfinPlayed(
            item.Id!,
            item.Name ?? string.Empty,
            item.ProductionYear,
            tmdb,
            imdb,
            item.Path,
            item.UserData?.LastPlayedDate,
            item.UserData?.PlayCount ?? 0);
    }

    private async Task<T> GetAsync<T>(string relative, bool authenticated, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_server, relative));
        request.Headers.Accept.ParseAdd("application/json");
        if (authenticated)
        {
            var key = _apiKey();
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new JellyfinException(JellyfinError.MissingKey);
            }

            // Jellyfin lit Authorization ; Emby et les anciens Jellyfin lisent X-Emby-Token.
            request.Headers.TryAddWithoutValidation("Authorization", $"MediaBrowser Client=\"Cinedex\", Device=\"Cinedex\", DeviceId=\"cinedex\", Version=\"1\", Token=\"{key.Trim()}\"");
            request.Headers.TryAddWithoutValidation("X-Emby-Token", key.Trim());
        }

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new JellyfinException(JellyfinError.Unreachable, ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new JellyfinException(JellyfinError.Unreachable, ex);
        }

        using (response)
        {
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                throw new JellyfinException(JellyfinError.Refused);
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new JellyfinException(JellyfinError.ServerError, statusCode: (int)response.StatusCode);
            }

            try
            {
                return await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken).ConfigureAwait(false)
                    ?? throw new JellyfinException(JellyfinError.NotJellyfin);
            }
            catch (JsonException ex)
            {
                throw new JellyfinException(JellyfinError.NotJellyfin, ex);
            }
        }
    }

    private sealed class UserDto
    {
        public string? Id { get; set; }

        public string? Name { get; set; }
    }

    private sealed class ItemsDto
    {
        public List<ItemDto>? Items { get; set; }

        public int TotalRecordCount { get; set; }
    }

    private sealed class ItemDto
    {
        public string? Id { get; set; }

        public string? Name { get; set; }

        public int? ProductionYear { get; set; }

        public Dictionary<string, string>? ProviderIds { get; set; }

        public string? Path { get; set; }

        public UserDataDto? UserData { get; set; }
    }

    private sealed class UserDataDto
    {
        public DateTimeOffset? LastPlayedDate { get; set; }

        public int PlayCount { get; set; }
    }
}

public enum JellyfinError
{
    MissingKey,
    Unreachable,
    Refused,
    ServerError,
    NotJellyfin,
}

/// <summary>Échec d'un appel au serveur ; le message ne contient ni la clé ni l'adresse complète.</summary>
public sealed class JellyfinException : Exception
{
    public JellyfinException()
    {
    }

    public JellyfinException(string message)
        : base(message)
    {
    }

    public JellyfinException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public JellyfinException(JellyfinError error, Exception? inner = null, int? statusCode = null)
        : base(error.ToString(), inner)
    {
        Error = error;
        StatusCode = statusCode;
    }

    public JellyfinError Error { get; }

    public int? StatusCode { get; }
}
