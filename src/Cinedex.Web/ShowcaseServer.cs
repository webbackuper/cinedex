using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text.Json;
using Cinedex.Core.Localization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cinedex.Web;

/// <summary>Où l'affichage web écoute.</summary>
/// <param name="AllowLan">Faux : cet ordinateur seulement (127.0.0.1). Vrai : aussi le réseau local, sur choix explicite.</param>
/// <param name="Port">Port TCP ; 0 en test pour un port libre au hasard.</param>
/// <param name="AllowLan">Réseau local autorisé (sinon cet ordinateur seulement).</param>
/// <param name="Port">Port d'écoute ; 0 pour un port libre (tests).</param>
/// <param name="PhoneBackup">
/// Actualisation du téléphone : donne la sauvegarde à servir (la dernière qui contient la base), ou null. Absente,
/// les routes du téléphone répondent 404 : c'est un choix explicite, en plus du réseau local.
/// </param>
public sealed record ShowcaseOptions(bool AllowLan = false, int Port = ShowcaseOptions.DefaultPort, Func<string?>? PhoneBackup = null)
{
    public const int DefaultPort = 47800;
}

/// <summary>
/// L'affichage web « façon Netflix » : un petit serveur Kestrel lancé à la demande, qui montre le catalogue
/// en lecture seule à un navigateur (télévision, téléphone, tablette).
/// <para>
/// Posture de sécurité :
/// <list type="bullet">
/// <item>écoute sur 127.0.0.1 par défaut ; le réseau local seulement sur choix explicite, et alors seules les
/// adresses privées (RFC 1918, lien local, plage des VPN de type Tailscale) sont servies : une redirection de
/// port vers Internet tomberait sur un refus ;</item>
/// <item>jeton de 256 bits et PIN tirés à chaque activation, cookie de session HttpOnly, SameSite ;</item>
/// <item>en-tête Host vérifié (pas de rebinding DNS), politique de sécurité du contenu stricte, aucun script
/// ni style en ligne, aucune ressource extérieure hormis le lecteur de bandes-annonces ;</item>
/// <item>base ouverte en lecture seule, aucune route d'écriture, aucune clé TMDb ou OMDb, aucun chemin de
/// fichier : les images sont servies par numéro depuis le cache local.</item>
/// <item>actualisation du téléphone (<see cref="ShowcaseOptions.PhoneBackup"/>) : désactivée par défaut ; une fois
/// activée, la dernière sauvegarde est servie telle quelle, en lecture, derrière la même session (PIN ou lien
/// du QR code), avec reprise d'un téléchargement interrompu.</item>
/// </list>
/// </para>
/// </summary>
public sealed class ShowcaseServer : IAsyncDisposable
{
    public const string CookieName = "cinedex_session";

    private const string Csp = """
        default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; frame-src https://www.youtube-nocookie.com; base-uri 'none'; form-action 'self'; frame-ancestors 'none'
        """;

    private const string Permissions = """
        camera=(), microphone=(), geolocation=(), payment=(), usb=()
        """;

    private const string ImageCache = """
        private, max-age=86400
        """;

    private const string HtmlType = """
        text/html; charset=utf-8
        """;

    private const string ScriptType = """
        text/javascript; charset=utf-8
        """;

    private const string CssType = """
        text/css; charset=utf-8
        """;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ShowcaseCatalog _catalog;
    private readonly ShowcaseOptions _options;
    private readonly ILogger _logger;
    private WebApplication? _app;

    private ShowcaseServer(ShowcaseCatalog catalog, ShowcaseOptions options, ILogger? logger)
    {
        _catalog = catalog;
        _options = options;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        Access = new ShowcaseAccess();
    }

    public ShowcaseAccess Access { get; }

    public ShowcaseOptions Options => _options;

    /// <summary>Attente après un PIN erroné ; raccourcie dans les tests.</summary>
    internal TimeSpan PinDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Port réellement ouvert (utile quand on a demandé 0).</summary>
    public int Port { get; private set; }

    /// <summary>Adresse à ouvrir sur cet ordinateur.</summary>
    public string LocalUrl => string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{Port}/");

    /// <summary>Adresses à ouvrir depuis un autre appareil du réseau local (vide sans le réseau local).</summary>
    public IReadOnlyList<string> LanUrls { get; private set; } = [];

    /// <summary>L'adresse qu'on partage : celle du réseau local s'il y en a une.</summary>
    public string ShareUrl => LanUrls.Count > 0 ? LanUrls[0] : LocalUrl;

    /// <summary>Lien d'accès direct, jeton compris : c'est lui que porte le QR code.</summary>
    public string AccessLink => ShareUrl + "k/" + Access.Token;

    public static async Task<ShowcaseServer> StartAsync(ShowcaseCatalog catalog, ShowcaseOptions options, ILogger? logger = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(options);
        if (options.Port is < 0 or > 65535 || (options.Port is > 0 and < 1024))
        {
            throw new ArgumentOutOfRangeException(nameof(options), Tr.T("Le port doit être compris entre 1024 et 65535."));
        }

        var server = new ShowcaseServer(catalog, options, logger);
        await server.RunAsync(cancellationToken).ConfigureAwait(false);
        return server;
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            Args = [],
            ApplicationName = typeof(ShowcaseServer).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
            EnvironmentName = Environments.Production,
        });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Limits.MaxConcurrentConnections = 100;
            kestrel.Limits.MaxRequestBodySize = 8 * 1024;
            kestrel.Limits.MaxRequestHeadersTotalSize = 16 * 1024;
            kestrel.Limits.MaxRequestLineSize = 4 * 1024;
            kestrel.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(15);
            kestrel.Listen(_options.AllowLan ? IPAddress.Any : IPAddress.Loopback, _options.Port);
        });

        var app = builder.Build();
        app.Use(Guard);
        Map(app);
        await app.StartAsync(cancellationToken).ConfigureAwait(false);
        _app = app;

        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault();
        Port = address is not null && Uri.TryCreate(address.Replace("0.0.0.0", "127.0.0.1", StringComparison.Ordinal), UriKind.Absolute, out var uri) ? uri.Port : _options.Port;
        LanUrls = _options.AllowLan
            ? [.. LocalAddresses.Lan().Where(a => !IPAddress.IsLoopback(a)).Select(a => string.Create(CultureInfo.InvariantCulture, $"http://{a}:{Port}/"))]
            : [];
        _logger.LogInformation("Affichage web démarré sur le port {Port} ({Scope})", Port, _options.AllowLan ? "réseau local" : "cet ordinateur seulement");
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is { } app)
        {
            _app = null;
            await app.StopAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            await app.DisposeAsync().ConfigureAwait(false);
            _logger.LogInformation("Affichage web arrêté");
        }
    }

    /// <summary>Contrôles communs à toutes les requêtes : origine réseau, en-tête Host, en-têtes de sécurité, session.</summary>
    private async Task Guard(HttpContext context, RequestDelegate next)
    {
        var response = context.Response;
        var headers = response.Headers;
        headers.ContentSecurityPolicy = Csp;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "no-referrer";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        headers["Cross-Origin-Resource-Policy"] = "same-origin";
        headers["Permissions-Policy"] = Permissions;

        var remote = context.Connection.RemoteIpAddress;
        if (remote is null || !LocalAddresses.IsPrivate(remote))
        {
            // Une adresse publique : l'ordinateur est exposé à Internet (redirection de port, UPnP). On ne sert rien.
            context.Abort();
            return;
        }

        if (!IsAllowedHost(context.Request.Host))
        {
            response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var path = context.Request.Path.Value ?? "/";
        if (IsPublic(path) || Access.IsSession(context.Request.Cookies[CookieName]))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        if (path.StartsWith("/api/", StringComparison.Ordinal) || path.StartsWith("/img/", StringComparison.Ordinal))
        {
            response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        response.Redirect("/login");
    }

    private static bool IsPublic(string path) =>
        path is "/login" or "/app.css" or "/icon.svg" or "/favicon.ico" || path.StartsWith("/k/", StringComparison.Ordinal);

    /// <summary>
    /// Le nom d'hôte demandé doit être l'une des adresses de cet ordinateur : une page d'un site tiers qui
    /// ferait pointer son propre nom vers 127.0.0.1 (rebinding DNS) est refusée.
    /// </summary>
    private bool IsAllowedHost(HostString host)
    {
        var name = host.Host;
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        if (name is "localhost" or "127.0.0.1" or "[::1]" or "::1")
        {
            return true;
        }

        if (!_options.AllowLan)
        {
            return false;
        }

        if (IPAddress.TryParse(name.Trim('[', ']'), out var ip))
        {
            return LocalAddresses.IsPrivate(ip);
        }

        var machine = Environment.MachineName;
        return string.Equals(name, machine, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(name, machine + ".local", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(name, machine + ".lan", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(name, machine + ".home", StringComparison.OrdinalIgnoreCase);
    }

    private void Map(WebApplication app)
    {
        app.MapGet("/", () => Asset("index.html", HtmlType, noStore: true));
        app.MapGet("/app.js", () => Asset("app.js", ScriptType));
        app.MapGet("/app.css", () => Asset("app.css", CssType));
        app.MapGet("/icon.svg", () => Asset("icon.svg", "image/svg+xml"));
        app.MapGet("/favicon.ico", () => Results.Redirect("/icon.svg"));

        app.MapGet("/k/{token}", (HttpContext context, string token) =>
        {
            if (!Access.IsToken(token))
            {
                return Results.Redirect("/login?e=link");
            }

            SignIn(context);
            // Redirection : le jeton quitte la barre d'adresse et l'historique du navigateur.
            return Results.Redirect("/");
        });

        app.MapGet("/login", (HttpContext context) =>
        {
            NoStore(context);
            return Results.Content(LoginPage(context.Request.Query["e"].ToString(), Client(context)), HtmlType);
        });

        app.MapPost("/login", async (HttpContext context) =>
        {
            NoStore(context);
            if (!SameOrigin(context.Request))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var form = await context.Request.ReadFormAsync().ConfigureAwait(false);
            switch (Access.TryPin(form["pin"].ToString(), Client(context)))
            {
                case PinResult.Accepted:
                    SignIn(context);
                    return Results.Redirect("/", preserveMethod: false);
                case PinResult.Locked:
                    _logger.LogWarning("Affichage web : PIN refusé à {Client} après trop d'essais erronés ({Failures} en tout)", Client(context), Access.PinFailures);
                    return Results.Redirect("/login?e=locked");
                default:
                    // Un peu d'attente à chaque erreur : l'essai systématique devient très long.
                    await Task.Delay(PinDelay).ConfigureAwait(false);
                    return Results.Redirect("/login?e=pin");
            }
        });

        var api = app.MapGroup("/api");
        api.AddEndpointFilter(async (context, next) =>
        {
            NoStore(context.HttpContext);
            return await next(context).ConfigureAwait(false);
        });
        api.MapGet("/home", () => Results.Json(new { home = _catalog.Home(), labels = Labels(), lang = Tr.Current.Code, rtl = IsRightToLeft() }, Json));
        api.MapGet("/row/{key}", (string key) => _catalog.Row(key) is { } row ? Results.Json(row, Json) : Results.NotFound());
        api.MapGet("/title/{id:long}", (long id) => _catalog.Detail(id) is { } detail ? Results.Json(detail, Json) : Results.NotFound());
        api.MapGet("/collection/{id:long}", (long id) => _catalog.Collection(id) is { } collection ? Results.Json(collection, Json) : Results.NotFound());
        api.MapGet("/search", (string? q) => Results.Json(_catalog.Search(q), Json));

        // Téléphone : description de la sauvegarde servie, puis la sauvegarde elle-même (reprise par Range).
        api.MapGet("/phone", () => PhoneDump() is { } dump
            ? Results.Json(new PhoneBackupInfo(dump.Name, dump.LastWriteTimeUtc, dump.Length, PhoneTag(dump)), Json)
            : Results.NotFound());
        api.MapGet("/phone/backup", (HttpContext context) =>
        {
            if (PhoneDump() is not { } dump)
            {
                return Results.NotFound();
            }

            _logger.LogInformation("Affichage web : sauvegarde {Name} envoyée au téléphone {Client}", dump.Name, Client(context));
            return Results.File(
                dump.FullName,
                "application/zip",
                dump.Name,
                lastModified: dump.LastWriteTimeUtc,
                entityTag: new Microsoft.Net.Http.Headers.EntityTagHeaderValue("\"" + PhoneTag(dump) + "\""),
                enableRangeProcessing: true);
        });

        app.MapGet("/img/t/{id:long}/{role}", (long id, string role) => Image(_catalog.TitleImage(id, role)));
        app.MapGet("/img/c/{id:long}", (long id) => Image(_catalog.CollectionImage(id)));
    }

    private void SignIn(HttpContext context)
    {
        context.Response.Cookies.Append(CookieName, Access.OpenSession(), new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Path = "/",
            IsEssential = true,
        });
    }

    /// <summary>L'appareil qui se connecte, pour compter ses erreurs de PIN.</summary>
    private static string Client(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? string.Empty;

    private static bool SameOrigin(HttpRequest request)
    {
        var origin = request.Headers.Origin.ToString();
        return origin.Length == 0 || origin == "null"
            ? request.Headers.Referer.ToString() is not { Length: > 0 } referer || referer.StartsWith($"{request.Scheme}://{request.Host}/", StringComparison.OrdinalIgnoreCase)
            : string.Equals(origin, $"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase);
    }

    private static void NoStore(HttpContext context) => context.Response.Headers.CacheControl = "no-store";

    /// <summary>La sauvegarde à servir au téléphone, si l'actualisation est activée et qu'il y en a une.</summary>
    private FileInfo? PhoneDump()
    {
        if (_options.PhoneBackup?.Invoke() is not { } path)
        {
            return null;
        }

        var file = new FileInfo(path);
        return file.Exists && string.Equals(file.Extension, ".zip", StringComparison.OrdinalIgnoreCase) ? file : null;
    }

    /// <summary>Repère de version de la sauvegarde : une autre sauvegarde ne reprend jamais un téléchargement commencé.</summary>
    private static string PhoneTag(FileInfo dump) =>
        string.Create(CultureInfo.InvariantCulture, $"{dump.LastWriteTimeUtc.Ticks:x}-{dump.Length:x}");

    private static IResult Image(string? path)
    {
        if (path is null || !File.Exists(path))
        {
            return Results.NotFound();
        }

        var type = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            _ => "image/jpeg",
        };
        var info = new FileInfo(path);
        var tag = new Microsoft.Net.Http.Headers.EntityTagHeaderValue(string.Create(CultureInfo.InvariantCulture, $"\"{info.Length:x}-{info.LastWriteTimeUtc.Ticks:x}\""));
        return new CachedFile(Results.File(path, type, lastModified: info.LastWriteTimeUtc, entityTag: tag));
    }

    /// <summary>Les images changent rarement : le navigateur les garde un jour (cache privé : elles restent sur l'appareil).</summary>
    private sealed class CachedFile(IResult inner) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.Headers.CacheControl = ImageCache;
            return inner.ExecuteAsync(httpContext);
        }
    }

    private static IResult Asset(string name, string type, bool noStore = false)
    {
        var bytes = ReadAsset(name);
        if (bytes is null)
        {
            return Results.NotFound();
        }

        return new AssetResult(bytes, type, noStore);
    }

    private sealed class AssetResult(byte[] bytes, string type, bool noStore) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.Headers.CacheControl = noStore ? "no-store" : "no-cache";
            httpContext.Response.ContentType = type;
            httpContext.Response.ContentLength = bytes.Length;
            return httpContext.Response.Body.WriteAsync(bytes, 0, bytes.Length);
        }
    }

    internal static byte[]? ReadAsset(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Cinedex.Web.wwwroot." + name);
        if (stream is null)
        {
            return null;
        }

        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private static bool IsRightToLeft() => Tr.Current.Code.StartsWith("ar", StringComparison.Ordinal);

    private string LoginPage(string error, string client)
    {
        static string H(string text) => WebUtility.HtmlEncode(text);
        var message = error switch
        {
            "pin" => Tr.T("Code incorrect."),
            "locked" => Tr.T("Trop d'essais : le code est désactivé. Scannez le QR code, ou arrêtez puis relancez l'affichage web dans Cinedex."),
            "link" => Tr.T("Ce lien n'est plus valable : l'affichage web a été relancé. Scannez le nouveau QR code."),
            _ => null,
        };
        var locked = Access.PinLockedFor(client);
        if (locked)
        {
            message = Tr.T("Trop d'essais : le code est désactivé. Scannez le QR code, ou arrêtez puis relancez l'affichage web dans Cinedex.");
        }

        var disabled = locked ? " disabled" : string.Empty;
        var intro = H(Tr.T("Saisissez le code à 6 chiffres affiché dans Cinedex, ou scannez son QR code."));
        var code = H(Tr.T("Code"));
        var enter = H(Tr.T("Entrer"));
        var alert = message is null ? string.Empty : $"""<p class="error" role="alert">{H(message)}</p>""";
        return $$"""
            <!DOCTYPE html><html lang="{{H(Tr.Current.Code)}}"{{(IsRightToLeft() ? " dir=\"rtl\"" : string.Empty)}}><head><meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1"><meta name="robots" content="noindex">
            <link rel="icon" href="/icon.svg"><link rel="stylesheet" href="/app.css"><title>{{H(_catalog.Name)}} · Cinedex</title></head>
            <body class="login"><main class="login-box"><img src="/icon.svg" alt="" width="56" height="56"><h1>{{H(_catalog.Name)}}</h1>
            <p>{{intro}}</p>{{alert}}
            <form method="post" action="/login"><label for="pin">{{code}}</label>
            <input id="pin" name="pin" inputmode="numeric" autocomplete="one-time-code" maxlength="9" pattern="[0-9 ]*" autofocus required{{disabled}}>
            <button type="submit"{{disabled}}>{{enter}}</button></form></main></body></html>
            """;
    }

    private static Dictionary<string, string> Labels()
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        void Add(string key, string text) => labels[key] = text;
        Add("home", Tr.T("Accueil"));
        Add("movies", Tr.T("Films"));
        Add("series", Tr.T("Séries"));
        Add("search", Tr.T("Rechercher un titre…"));
        Add("searchButton", Tr.T("Rechercher"));
        Add("noResult", Tr.T("Aucun titre ne correspond."));
        Add("trailer", Tr.T("Bande-annonce"));
        Add("info", Tr.T("Plus d'infos"));
        Add("seeAll", Tr.T("Tout voir"));
        Add("close", Tr.T("Fermer"));
        Add("back", Tr.T("Retour"));
        Add("sound", Tr.T("Activer le son"));
        Add("mute", Tr.T("Couper le son"));
        Add("directors", Tr.T("Réalisation"));
        Add("cast", Tr.T("Avec"));
        Add("similar", Tr.T("Vous aimerez aussi"));
        Add("collection", Tr.T("Dans la même collection"));
        Add("series1", Tr.T("Série"));
        Add("count", Tr.T("{0} titre(s)"));
        Add("empty", Tr.T("Le catalogue est vide : ajoutez des films dans Cinedex, puis rechargez la page."));
        Add("offline", Tr.T("Cinedex ne répond plus : l'affichage web a été arrêté, ou l'ordinateur est en veille."));
        Add("previous", Tr.T("Précédent"));
        Add("next", Tr.T("Suivant"));
        return labels;
    }
}

/// <summary>Sauvegarde proposée au téléphone : nom, date, taille, repère de version (ETag sans guillemets).</summary>
public sealed record PhoneBackupInfo(string Name, DateTime CreatedUtc, long Size, string Tag);
