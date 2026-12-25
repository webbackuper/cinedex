using System.Collections.ObjectModel;
using Cinedex.App.Security;
using Cinedex.Core.Localization;
using Cinedex.Core.Titles;
using Cinedex.Data;
using Cinedex.Metadata.Jellyfin;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cinedex.App.ViewModels;

/// <summary>
/// Synchronisation des « vus » depuis Jellyfin ou Emby. Désactivée par défaut ; sens unique, du serveur vers
/// Cinedex, sans aucune écriture côté serveur ; aperçu obligatoire avant d'écrire, et seul l'aperçu est écrit.
/// La clé d'API va dans le coffre du système, jamais dans la base, le journal ni une sauvegarde ; l'adresse, le
/// compte et la correspondance des chemins sont des réglages du catalogue.
/// </summary>
public sealed partial class JellyfinSyncViewModel : ObservableObject, IDisposable
{
    public const string EnabledSetting = "jellyfin.enabled";
    public const string AddressSetting = "jellyfin.address";
    public const string UserIdSetting = "jellyfin.user.id";
    public const string UserNameSetting = "jellyfin.user.name";
    public const string ServerPrefixSetting = "jellyfin.path.server";
    public const string LocalPrefixSetting = "jellyfin.path.local";

    private readonly SettingsStore _settings;
    private readonly ISecretStore _secrets;
    private readonly ViewingImportRepository _imports;
    private readonly Func<Uri, JellyfinClient> _client;
    private CancellationTokenSource? _work;
    private ViewingImportPlan _plan = ViewingImportPlan.Empty;
    private bool _loading;

    public JellyfinSyncViewModel(SettingsStore settings, ISecretStore secrets, ViewingImportRepository imports, Func<Uri, JellyfinClient> client)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _secrets = secrets ?? throw new ArgumentNullException(nameof(secrets));
        _imports = imports ?? throw new ArgumentNullException(nameof(imports));
        _client = client ?? throw new ArgumentNullException(nameof(client));

        _loading = true;
        IsEnabled = settings.Get(EnabledSetting) == "1";
        Address = settings.Get(AddressSetting) ?? string.Empty;
        ServerPrefix = settings.Get(ServerPrefixSetting) ?? string.Empty;
        LocalPrefix = settings.Get(LocalPrefixSetting) ?? string.Empty;
        if (settings.Get(UserIdSetting) is { Length: > 0 } id)
        {
            var user = new JellyfinUser(id, settings.Get(UserNameSetting) ?? id);
            Users.Add(user);
            SelectedUser = user;
        }

        _loading = false;
        HasStoredKey = !string.IsNullOrEmpty(secrets.Read(SecretStore.JellyfinKey));
        UpdateAddressWarning();
    }

    public ObservableCollection<JellyfinUser> Users { get; } = [];

    public ObservableCollection<ViewingMatch> ToAdd { get; } = [];

    public ObservableCollection<ViewingMatch> AlreadyPresent { get; } = [];

    public ObservableCollection<UnmatchedViewing> Unmatched { get; } = [];

    /// <summary>Désactivée par défaut : rien n'est appelé sur le réseau tant que la case n'est pas cochée.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand), nameof(PreviewCommand), nameof(ApplyCommand))]
    private bool _isEnabled;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand), nameof(PreviewCommand))]
    private string _address = string.Empty;

    /// <summary>Clé saisie : envoyée au coffre à la connexion puis effacée ; jamais relue pour être affichée.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand))]
    private string _apiKeyInput = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand), nameof(PreviewCommand))]
    private bool _hasStoredKey;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PreviewCommand))]
    private JellyfinUser? _selectedUser;

    [ObservableProperty]
    private string _serverPrefix = string.Empty;

    [ObservableProperty]
    private string _localPrefix = string.Empty;

    [ObservableProperty]
    private string? _addressWarning;

    [ObservableProperty]
    private string? _status;

    [ObservableProperty]
    private string? _serverName;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand), nameof(PreviewCommand), nameof(ApplyCommand))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    private bool _hasPreview;

    [ObservableProperty]
    private string _previewSummary = string.Empty;

    /// <summary>Vrai dès qu'un visionnage a été écrit : la liste principale est relue en fermant.</summary>
    public bool Changed { get; private set; }

    public string ApplyText => Tr.F("Ajouter {0} visionnage(s)", ToAdd.Count);

    public string KeyState => HasStoredKey ? Tr.T("Clé enregistrée dans le coffre du système") : Tr.T("Aucune clé enregistrée");

    private bool CanConnect() => IsEnabled && !IsBusy && JellyfinClient.TryParseAddress(Address, out _) && (HasStoredKey || !string.IsNullOrWhiteSpace(ApiKeyInput));

    private bool CanPreview() => IsEnabled && !IsBusy && HasStoredKey && SelectedUser is not null && JellyfinClient.TryParseAddress(Address, out _);

    private bool CanApply() => IsEnabled && !IsBusy && HasPreview && ToAdd.Count > 0;

    /// <summary>Enregistre la clé saisie dans le coffre, vérifie le serveur et liste ses comptes.</summary>
    [RelayCommand(CanExecute = nameof(CanConnect))]
    private async Task ConnectAsync()
    {
        if (!JellyfinClient.TryParseAddress(Address, out var address))
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(ApiKeyInput))
        {
            _secrets.Write(SecretStore.JellyfinKey, ApiKeyInput.Trim());
            ApiKeyInput = string.Empty;
            HasStoredKey = true;
        }

        Address = address.AbsoluteUri;
        _settings.Set(AddressSetting, Address);
        await RunAsync(async ct =>
        {
            var client = _client(address);
            var info = await client.ServerInfoAsync(ct);
            var users = await client.UsersAsync(ct);
            ServerName = string.Join(" · ", new[] { info.ServerName ?? address.Host, $"{info.ProductName} {info.Version}".Trim() }.Where(s => s.Length > 0));
            var previous = SelectedUser?.Id;
            Users.Clear();
            foreach (var user in users)
            {
                Users.Add(user);
            }

            SelectedUser = Users.FirstOrDefault(u => u.Id == previous) ?? (Users.Count == 1 ? Users[0] : null);
            Status = Tr.F("Connecté : {0} compte(s)", Users.Count);
        });
    }

    /// <summary>Lit les films vus du compte et prépare l'aperçu ; rien n'est écrit.</summary>
    [RelayCommand(CanExecute = nameof(CanPreview))]
    private async Task PreviewAsync()
    {
        if (!JellyfinClient.TryParseAddress(Address, out var address) || SelectedUser is not { } user)
        {
            return;
        }

        SaveMapping();
        await RunAsync(async ct =>
        {
            var progress = new Progress<int>(count => Status = Tr.F("Lecture du serveur : {0} film(s) vu(s)…", count));
            var played = await _client(address).PlayedMoviesAsync(user.Id, progress, ct);
            var viewings = played
                .Select(p => new ExternalViewing(p.ItemId, p.Name, p.Year, p.TmdbId, p.ImdbId, p.Path, p.LastPlayed))
                .ToList();
            var mapping = new PathMapping(ServerPrefix, LocalPrefix);
            ShowPlan(await Task.Run(() => _imports.Plan(viewings, mapping), ct));
            Status = Tr.F("{0} film(s) vu(s) lu(s) sur le serveur. Rien n'est encore écrit.", viewings.Count);
        });
    }

    /// <summary>Écrit exactement l'aperçu affiché, en une transaction.</summary>
    [RelayCommand(CanExecute = nameof(CanApply))]
    private void Apply()
    {
        var added = _imports.Apply(_plan);
        Changed |= added > 0;
        Status = Tr.F("{0} visionnage(s) ajouté(s) dans Cinedex. Rien n'a été écrit dans Jellyfin.", added);
        ShowPlan(ViewingImportPlan.Empty);
        HasPreview = false;
    }

    /// <summary>Retire la clé du coffre du système.</summary>
    [RelayCommand]
    private void ForgetKey()
    {
        _secrets.Delete(SecretStore.JellyfinKey);
        HasStoredKey = false;
        Status = Tr.T("Clé retirée du coffre du système.");
    }

    [RelayCommand]
    private void Cancel() => _work?.Cancel();

    public void Dispose()
    {
        _work?.Cancel();
        _work?.Dispose();
    }

    partial void OnIsEnabledChanged(bool value)
    {
        if (!_loading)
        {
            _settings.Set(EnabledSetting, value ? "1" : "0");
        }

        if (!value)
        {
            ShowPlan(ViewingImportPlan.Empty);
            HasPreview = false;
        }
    }

    partial void OnAddressChanged(string value)
    {
        UpdateAddressWarning();
        InvalidatePreview();
    }

    partial void OnSelectedUserChanged(JellyfinUser? value)
    {
        if (!_loading && value is not null)
        {
            _settings.Set(UserIdSetting, value.Id);
            _settings.Set(UserNameSetting, value.Name);
        }

        InvalidatePreview();
    }

    partial void OnServerPrefixChanged(string value) => InvalidatePreview();

    partial void OnLocalPrefixChanged(string value) => InvalidatePreview();

    partial void OnHasStoredKeyChanged(bool value) => OnPropertyChanged(nameof(KeyState));

    private void SaveMapping()
    {
        _settings.Set(ServerPrefixSetting, ServerPrefix.Trim());
        _settings.Set(LocalPrefixSetting, LocalPrefix.Trim());
    }

    /// <summary>Un aperçu ne vaut que pour les réglages qui l'ont produit.</summary>
    private void InvalidatePreview()
    {
        if (!_loading && HasPreview)
        {
            ShowPlan(ViewingImportPlan.Empty);
            HasPreview = false;
            Status = Tr.T("Réglages modifiés : refaites l'aperçu.");
        }
    }

    private void UpdateAddressWarning() =>
        AddressWarning = JellyfinClient.TryParseAddress(Address, out var address) && JellyfinClient.IsInsecure(address)
            ? Tr.T("Adresse en HTTP : la clé d'API et vos données circulent en clair sur le réseau. Préférez HTTPS si le serveur le permet.")
            : null;

    private void ShowPlan(ViewingImportPlan plan)
    {
        _plan = plan;
        ToAdd.Clear();
        AlreadyPresent.Clear();
        Unmatched.Clear();
        foreach (var match in plan.ToAdd)
        {
            ToAdd.Add(match);
        }

        foreach (var match in plan.AlreadyPresent)
        {
            AlreadyPresent.Add(match);
        }

        foreach (var miss in plan.Unmatched)
        {
            Unmatched.Add(miss);
        }

        HasPreview = plan.ToAdd.Count + plan.AlreadyPresent.Count + plan.Unmatched.Count > 0;
        PreviewSummary = Tr.F(
            "{0} à ajouter · {1} déjà dans Cinedex · {2} non rapproché(s)",
            plan.ToAdd.Count,
            plan.AlreadyPresent.Count,
            plan.Unmatched.Count);
        OnPropertyChanged(nameof(ApplyText));
        ApplyCommand.NotifyCanExecuteChanged();
    }

    private async Task RunAsync(Func<CancellationToken, Task> work)
    {
        _work?.Dispose();
        _work = new CancellationTokenSource();
        IsBusy = true;
        try
        {
            await work(_work.Token);
        }
        catch (OperationCanceledException)
        {
            Status = Tr.T("Annulé.");
        }
        catch (JellyfinException ex)
        {
            Status = Describe(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Message d'erreur sans la clé ni l'adresse complète.</summary>
    public static string Describe(JellyfinException error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error.Error switch
        {
            JellyfinError.MissingKey => Tr.T("Saisissez la clé d'API du serveur (Tableau de bord > Clés API)."),
            JellyfinError.Unreachable => Tr.T("Serveur injoignable : vérifiez l'adresse, le port et que le serveur est allumé."),
            JellyfinError.Refused => Tr.T("Le serveur refuse la clé d'API."),
            JellyfinError.NotJellyfin => Tr.T("Cette adresse ne répond pas comme un serveur Jellyfin ou Emby."),
            _ => Tr.F("Le serveur a répondu par une erreur ({0}).", error.StatusCode ?? 0),
        };
    }
}
