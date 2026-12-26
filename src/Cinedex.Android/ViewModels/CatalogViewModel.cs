using Remote = Cinedex.Android.Refresh;
using System.Globalization;
using System.Collections.ObjectModel;
using Cinedex.Core.Localization;
using Cinedex.Core.Titles;
using Cinedex.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cinedex.Android.ViewModels;

/// <summary>Catalogue en lecture seule sur le téléphone : recherche, liste avec affiches, fiche d'un titre.</summary>
public sealed partial class CatalogViewModel : ObservableObject
{
    private readonly PortableCatalog _catalog;
    private TitleRepository? _titles;
    private ImageStore? _images;
    private PeopleRepository? _people;
    private readonly Remote.CatalogRefresh? _refresh;

    public CatalogViewModel(PortableCatalog catalog, Remote.CatalogRefresh? refresh = null)
    {
        _catalog = catalog;
        _refresh = refresh;
        Reload();
    }

    public bool CanRefresh => _refresh is not null;

    public static string RefreshLabel => Tr.T("Actualiser depuis l'ordinateur");

    public static string ConnectHelp => Tr.T("Sur l'ordinateur : Affichage web, avec le réseau local et « Le téléphone peut télécharger la dernière sauvegarde » cochés. Tapez ici l'adresse et le PIN qu'il affiche, ou photographiez son QR code.");

    public static string ServerPlaceholder => Tr.T("Adresse, par exemple 192.168.1.10:47800");

    public static string PinPlaceholder => Tr.T("PIN à 6 chiffres");

    public static string ConnectLabel => Tr.T("Se connecter");

    public static string QrLabel => Tr.T("Photographier le QR code");

    /// <summary>Rappel affiché avant la première connexion : ce que contient la sauvegarde, et qu'elle n'est pas chiffrée.</summary>
    public static string RefreshWarning => Tr.T("La sauvegarde reçue contient tout le catalogue (notes, prêts, emplacements des fichiers) et passe en clair, sans chiffrement, sur le Wi-Fi : ne l'utilisez que sur votre réseau à vous.");

    /// <summary>Adresse et PIN à saisir : pas encore de connexion, ou l'ordinateur ne reconnaît plus le téléphone.</summary>
    [ObservableProperty]
    public partial bool IsConnectVisible { get; set; }

    [ObservableProperty]
    public partial string ServerText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string PinText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsRefreshing { get; private set; }

    /// <summary>Avancement du téléchargement, de 0 à 100.</summary>
    [ObservableProperty]
    public partial double RefreshProgress { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRefreshMessage))]
    public partial string? RefreshMessage { get; private set; }

    public bool HasRefreshMessage => !string.IsNullOrEmpty(RefreshMessage);

    /// <summary>
    /// Un geste : avec une connexion gardée, télécharge la dernière sauvegarde de l'ordinateur (sauf si c'est déjà
    /// celle du téléphone) et remplace le catalogue, comme l'import d'un .zip ; sinon, demande l'adresse et le PIN.
    /// </summary>
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (_refresh is null || IsRefreshing)
        {
            return;
        }

        if (_refresh.Saved is not { } connection)
        {
            IsConnectVisible = true;
            RefreshMessage = ConnectHelp;
            return;
        }

        IsRefreshing = true;
        RefreshProgress = 0;
        RefreshMessage = Tr.T("Connexion à l'ordinateur…");
        try
        {
            var backup = await _refresh.InfoAsync(connection, cancellationToken);
            IsConnectVisible = false;
            if (HasCatalog && backup.Tag == _refresh.ImportedTag)
            {
                RefreshMessage = Tr.F("Déjà à jour : sauvegarde du {0}.", backup.CreatedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture));
                return;
            }

            RefreshMessage = Tr.F("Téléchargement de {0} ({1} Mo)…", backup.Name, Math.Max(1, backup.Size / (1024 * 1024)));
            var path = await _refresh.DownloadAsync(connection, backup, new Progress<double>(p => RefreshProgress = p * 100), cancellationToken);
            RefreshMessage = Tr.T("Vérification et import…");
            string? failure = null;
            var images = 0;
            Detail = null;
            await Task.Run(
                () =>
                {
                    try
                    {
                        using var archive = File.OpenRead(path);
                        images = _catalog.Import(archive);
                    }
                    catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException or Data.CatalogCorruptedException)
                    {
                        failure = e.Message;
                    }
                },
                cancellationToken);
            if (failure is not null)
            {
                _refresh.Discard();
                RefreshMessage = Tr.F("Import impossible : {0}", failure);
                return;
            }

            _refresh.Imported(backup);
            Reload();
            RefreshMessage = Tr.F("Catalogue actualisé depuis l'ordinateur : sauvegarde du {0}, {1} titre(s), {2} image(s).", backup.CreatedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture), Titles.Count, images);
        }
        catch (Remote.RefreshException e)
        {
            RefreshMessage = e.Message;
            IsConnectVisible |= e.SignedOut;
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    /// <summary>Connexion avec l'adresse et le PIN saisis, puis actualisation.</summary>
    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (_refresh is null || IsRefreshing)
        {
            return;
        }

        if (Remote.CatalogRefresh.ParseServer(ServerText) is not { } server)
        {
            RefreshMessage = Tr.T("Adresse du réseau local attendue, par exemple 192.168.1.10:47800 (celle qu'affiche l'ordinateur).");
            return;
        }

        IsRefreshing = true;
        try
        {
            await _refresh.SignInAsync(server, PinText.Trim(), cancellationToken);
            PinText = string.Empty;
        }
        catch (Remote.RefreshException e)
        {
            RefreshMessage = e.Message;
            return;
        }
        finally
        {
            IsRefreshing = false;
        }

        await RefreshAsync(cancellationToken);
    }

    /// <summary>Connexion par le QR code photographié sur l'écran de l'ordinateur (son texte), puis actualisation.</summary>
    public async Task ConnectWithLinkAsync(string? scanned, CancellationToken cancellationToken = default)
    {
        if (_refresh is null || IsRefreshing)
        {
            return;
        }

        if (Remote.CatalogRefresh.ParseLink(scanned) is not { } link)
        {
            IsConnectVisible = true;
            RefreshMessage = Tr.T("Aucun QR code de l'affichage web de Cinedex sur la photo. Recommencez de plus près, ou tapez l'adresse et le PIN.");
            return;
        }

        IsRefreshing = true;
        try
        {
            await _refresh.SignInWithLinkAsync(link.Server, link.Link, cancellationToken);
            ServerText = link.Server.Authority;
        }
        catch (Remote.RefreshException e)
        {
            IsConnectVisible = true;
            RefreshMessage = e.Message;
            return;
        }
        finally
        {
            IsRefreshing = false;
        }

        await RefreshAsync(cancellationToken);
    }

    public ObservableCollection<TitleSummary> Titles { get; } = [];

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    partial void OnSearchTextChanged(string value) => Refresh();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetail), nameof(IsListVisible))]
    public partial TitlePage? Detail { get; set; }

    public bool HasDetail => Detail is not null;

    public bool IsListVisible => Detail is null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool HasCatalog { get; set; }

    public bool IsEmpty => !HasCatalog;

    [ObservableProperty]
    public partial string Status { get; set; } = string.Empty;

    public static string SearchPlaceholder => Tr.T("Rechercher un titre, un acteur…");

    public static string ImportLabel => Tr.T("Importer une sauvegarde");

    public static string EmptyText => Tr.T("Aucun catalogue sur ce téléphone. Sur l'ordinateur, créez une sauvegarde (Réglages > Sauvegardes), copiez le fichier .zip sur le téléphone, puis importez-le ici.");

    public static string BackLabel => Tr.T("Retour");

    public static string ScanLabel => Tr.T("Scanner un code");

    public static string ScanHelp => Tr.T("Photographiez le code-barres d'un boîtier pour savoir s'il est déjà dans le catalogue. Hors ligne : la photo est lue sur le téléphone, puis effacée.");

    /// <summary>Réponse au dernier code-barres lu ou tapé (« pas dans le catalogue », photo illisible…) ; vide sinon.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBarcodeMessage))]
    public partial string? BarcodeMessage { get; set; }

    public bool HasBarcodeMessage => !string.IsNullOrEmpty(BarcodeMessage);

    /// <summary>
    /// Réponse à un code-barres photographié : un titre trouvé ouvre sa fiche, plusieurs (éditions) s'affichent
    /// en liste, aucun le dit ; <paramref name="code"/> null : rien de lisible sur la photo.
    /// </summary>
    public void ShowBarcode(string? code)
    {
        if (_titles is null)
        {
            return;
        }

        if (code is null)
        {
            BarcodeMessage = Tr.T("Aucun code-barres lisible sur la photo. Recommencez plus près, code bien éclairé et net, ou tapez ses chiffres dans la recherche.");
            return;
        }

        Detail = null;
        var ids = _titles.FindByBarcode(code);
        if (ids.Count == 0)
        {
            BarcodeMessage = Tr.F("{0} : pas dans le catalogue.", code);
            return;
        }

        BarcodeMessage = Tr.F("{0} : déjà dans le catalogue ({1} titre(s)).", code, ids.Count);
        if (ids.Count == 1)
        {
            OpenId(ids[0]);
            return;
        }

        Show(_titles.Query(new TitleQuery()).Where(t => ids.Contains(t.Id)));
    }

    public void ShowScanError(string message) => BarcodeMessage = message;

    /// <summary>Ouvre la fiche d'un titre touché dans la liste.</summary>
    [RelayCommand]
    private void Open(TitleSummary? title)
    {
        if (title is not null)
        {
            OpenId(title.Id);
        }
    }

    private void OpenId(long id)
    {
        if (_titles?.Get(id) is not { } detail)
        {
            return;
        }

        var credits = _people?.Credits(detail.Id) ?? [];
        Detail = new TitlePage(
            detail.Title,
            string.Join(" · ", new[] { detail.Year?.ToString(System.Globalization.CultureInfo.CurrentCulture), detail.RuntimeText }.Where(p => !string.IsNullOrEmpty(p))),
            _images?.PathFor(detail.Id, "poster"),
            _titles.GenreLabels(detail.Id).Select(Tr.T).ToList(),
            detail.UserRating is { } mine ? Tr.F("Ma note : {0:0.#} / 10", mine) : null,
            detail.ImdbRating is { } imdb ? Tr.F("IMDb : {0:0.0}", imdb) : null,
            detail.Overview,
            Names(credits, "director", Tr.T("Réalisation")),
            Names(credits.Where(c => c.Role == "actor").Take(12), "actor", Tr.T("Avec")));
    }

    [RelayCommand]
    private void Back() => Detail = null;

    /// <summary>Remplace le catalogue du téléphone par une sauvegarde ; renvoie faux en cas d'échec (message dans <see cref="Status"/>).</summary>
    public bool Import(Stream archive)
    {
        try
        {
            Detail = null;
            var images = _catalog.Import(archive);
            Reload();
            Status = Tr.F("Catalogue importé : {0} titre(s), {1} image(s).", Titles.Count, images);
            return true;
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException or Data.CatalogCorruptedException)
        {
            Status = Tr.F("Import impossible : {0}", e.Message);
            return false;
        }
    }

    private void Reload()
    {
        HasCatalog = _catalog.Exists;
        if (HasCatalog)
        {
            var database = _catalog.Open();
            _titles = new TitleRepository(database);
            _images = new ImageStore(database, _catalog.ImagesDirectory);
            _people = new PeopleRepository(database);
        }

        Refresh();
    }

    private void Refresh()
    {
        if (_titles is null)
        {
            Titles.Clear();
            Status = string.Empty;
            return;
        }

        // Des chiffres tapés qui forment un code-barres valide : ce sont les exemplaires portant ce code.
        BarcodeMessage = null;
        if (Barcode.Normalize(SearchText) is { } code)
        {
            var ids = _titles.FindByBarcode(code);
            if (ids.Count > 0)
            {
                Show(_titles.Query(new TitleQuery()).Where(t => ids.Contains(t.Id)));
                BarcodeMessage = Tr.F("{0} : déjà dans le catalogue ({1} titre(s)).", code, ids.Count);
                return;
            }

            BarcodeMessage = Tr.F("{0} : pas dans le catalogue.", code);
        }

        Show(_titles.Query(new TitleQuery(SearchText)));
    }

    private void Show(IEnumerable<TitleSummary> titles)
    {
        Titles.Clear();
        foreach (var title in titles)
        {
            Titles.Add(title with { PosterPath = title.PosterRelativePath is { } poster ? _images!.ResolveInside(poster) : null });
        }

        Status = Tr.F("{0} titre(s)", Titles.Count);
    }

    private static string? Names(IEnumerable<Core.People.CastMember> credits, string role, string label)
    {
        var names = credits.Where(c => c.Role == role).Select(c => c.Name).Distinct().ToList();
        return names.Count == 0 ? null : $"{label} : {string.Join(", ", names)}";
    }
}

/// <summary>Fiche d'un titre, prête à afficher.</summary>
public sealed record TitlePage(
    string Title,
    string Subtitle,
    string? PosterPath,
    IReadOnlyList<string> Genres,
    string? UserRating,
    string? ImdbRating,
    string? Overview,
    string? Directors,
    string? Cast);
