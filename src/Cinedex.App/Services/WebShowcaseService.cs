using System.Globalization;
using System.Net.Sockets;
using Cinedex.Core.Localization;
using Cinedex.Data;
using Cinedex.Web;
using Microsoft.Extensions.Logging;

namespace Cinedex.App.Services;

/// <summary>
/// L'affichage web du catalogue ouvert : démarré à la demande, arrêté à la fermeture de Cinedex ou au
/// changement de catalogue. Le serveur lit sa propre connexion à la base, en lecture seule.
/// </summary>
public sealed class WebShowcaseService(
    string databasePath,
    string imagesDirectory,
    string catalogName,
    SettingsStore settings,
    ILogger? logger = null,
    Func<string?>? latestBackup = null)
{
    public const string PhoneRefreshKey = "web.phoneRefresh";

    /// <summary>
    /// Le téléphone peut télécharger la dernière sauvegarde (base complète et images) : désactivé par défaut, et
    /// seulement avec le réseau local.
    /// </summary>
    public bool PhoneRefresh
    {
        get => settings.Get(PhoneRefreshKey) == "true";
        set => settings.Set(PhoneRefreshKey, value ? "true" : "false");
    }

    /// <summary>La sauvegarde que le téléphone recevrait (null : aucune, ou l'actualisation n'est pas possible).</summary>
    public string? PhoneBackupPath => latestBackup?.Invoke();

    public const string AllowLanKey = "web.allowLan";
    public const string PortKey = "web.port";
    public const string HomeOpensKey = "web.homeOpens";

    public ShowcaseServer? Server { get; private set; }

    public bool IsRunning => Server is not null;

    public string CatalogName => catalogName;

    /// <summary>Démarrage, arrêt.</summary>
    public event EventHandler? StateChanged;

    /// <summary>Réseau local autorisé : un choix explicite, désactivé par défaut.</summary>
    public bool AllowLan
    {
        get => settings.Get(AllowLanKey) == "true";
        set => settings.Set(AllowLanKey, value ? "true" : "false");
    }

    /// <summary>Le bouton « Accueil » du bandeau gauche ouvre aussi l'affichage web (activé par défaut).</summary>
    public bool HomeOpens
    {
        get => settings.Get(HomeOpensKey) != "false";
        set => settings.Set(HomeOpensKey, value ? "true" : "false");
    }

    public int Port
    {
        get => ParsePort(settings.Get(PortKey)) ?? ShowcaseOptions.DefaultPort;
        set => settings.Set(PortKey, value.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Port valide (1024 à 65535), ou null.</summary>
    public static int? ParsePort(string? text) =>
        int.TryParse(text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port is >= 1024 and <= 65535 ? port : null;

    /// <summary>Démarre l'affichage ; renvoie un message d'erreur lisible, ou null.</summary>
    public async Task<string?> StartAsync()
    {
        if (Server is not null)
        {
            return null;
        }

        var allowLan = AllowLan;
        var port = Port;
        try
        {
            var catalog = new ShowcaseCatalog(
                CatalogDatabase.OpenReadOnly(databasePath),
                imagesDirectory,
                catalogName,
                hideAdult: () => settings.Get(DisplaySettings.HideAdultKey) == "true");
            var phone = allowLan && PhoneRefresh && latestBackup is not null ? latestBackup : null;
            Server = await ShowcaseServer.StartAsync(catalog, new ShowcaseOptions(allowLan, port, phone), logger).ConfigureAwait(true);
        }
        catch (IOException ex) when (ex.InnerException is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse } || ex.InnerException?.GetType().Name == "AddressInUseException")
        {
            return Tr.F("Le port {0} est déjà utilisé par un autre programme : choisissez-en un autre.", port);
        }
        catch (Exception ex) when (ex is IOException or SocketException or UnauthorizedAccessException or InvalidOperationException)
        {
            return Tr.F("L'affichage web n'a pas pu démarrer : {0}", ex.Message);
        }

        ActivityJournal.Current.Write($"Affichage web démarré (port {Server.Port}, {(allowLan ? "réseau local" : "cet ordinateur seulement")}{(Server.Options.PhoneBackup is null ? "" : ", actualisation du téléphone")})");
        StateChanged?.Invoke(this, EventArgs.Empty);
        return null;
    }

    public async Task StopAsync()
    {
        if (Server is not { } server)
        {
            return;
        }

        Server = null;
        await server.DisposeAsync().ConfigureAwait(true);
        ActivityJournal.Current.Write("Affichage web arrêté");
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
