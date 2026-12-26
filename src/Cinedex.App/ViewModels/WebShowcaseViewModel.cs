using System.Globalization;
using Avalonia.Media.Imaging;
using Cinedex.App.Services;
using Cinedex.Core.Localization;
using Cinedex.Web;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cinedex.App.ViewModels;

/// <summary>
/// Fenêtre « Affichage web » : activer ou arrêter, choisir entre cet ordinateur seul et le réseau local, puis
/// montrer de quoi entrer depuis un autre appareil (QR code, adresse, code PIN). Fermer la fenêtre ne coupe
/// pas l'affichage ; quitter Cinedex, si.
/// </summary>
public sealed partial class WebShowcaseViewModel : ObservableObject
{
    private readonly WebShowcaseService _service;
    private readonly IDialogs? _dialogs;

    public WebShowcaseViewModel(WebShowcaseService service, IDialogs? dialogs = null)
    {
        ArgumentNullException.ThrowIfNull(service);
        _service = service;
        _dialogs = dialogs;
        AllowLan = service.AllowLan;
        PhoneRefresh = service.PhoneRefresh;
        PortText = service.Port.ToString(CultureInfo.InvariantCulture);
        Refresh();
    }

    /// <summary>Le pare-feu de Windows : ajouter la règle, la retirer. Remplaçable pour les tests.</summary>
    public Func<int, bool> HasFirewallRule { get; init; } = WindowsFirewall.HasRule;

    public Func<int, bool> AddFirewallRule { get; init; } = port => WindowsFirewall.AddRule(port, Environment.ProcessPath ?? "Cinedex.exe");

    public Func<int, bool> RemoveFirewallRule { get; init; } = WindowsFirewall.RemoveRule;

    public static bool IsWindows => OperatingSystem.IsWindows();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStopped))]
    public partial bool IsRunning { get; set; }

    public bool IsStopped => !IsRunning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PhoneBackupText))]
    public partial bool AllowLan { get; set; }

    /// <summary>Le téléphone peut télécharger la dernière sauvegarde : désactivé par défaut, réseau local requis.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PhoneBackupText))]
    public partial bool PhoneRefresh { get; set; }

    /// <summary>Ce que le téléphone recevrait : la dernière sauvegarde avec la base, ou ce qui manque.</summary>
    public string PhoneBackupText => !AllowLan
        ? Tr.T("Nécessite le réseau local.")
        : _service.PhoneBackupPath is { } path && File.Exists(path)
            ? Tr.F("Sauvegarde servie : {0} ({1:g}). Pour envoyer l'état actuel, créez d'abord une sauvegarde (Réglages > Sauvegardes).", Path.GetFileName(path), File.GetLastWriteTime(path))
            : Tr.T("Aucune sauvegarde avec la base : créez-en une dans Réglages > Sauvegardes (avec les images, pour les affiches).");

    [ObservableProperty]
    public partial string PortText { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string? Message { get; set; }

    [ObservableProperty]
    public partial string? Address { get; set; }

    [ObservableProperty]
    public partial string? OtherAddresses { get; set; }

    [ObservableProperty]
    public partial string? Pin { get; set; }

    [ObservableProperty]
    public partial Bitmap? QrCode { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRemoveFirewallRule))]
    public partial bool IsLanRunning { get; set; }

    public bool CanRemoveFirewallRule => IsWindows && !IsRunning;

    public string StatusText => IsRunning
        ? (IsLanRunning ? Tr.T("Actif : cet ordinateur et le réseau local") : Tr.T("Actif : cet ordinateur seulement"))
        : Tr.T("Arrêté");

    partial void OnIsRunningChanged(bool value)
    {
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(CanRemoveFirewallRule));
    }

    [RelayCommand]
    private async Task StartAsync()
    {
        if (IsBusy || _service.IsRunning)
        {
            return;
        }

        if (WebShowcaseService.ParsePort(PortText) is not { } port)
        {
            Message = Tr.T("Le port doit être compris entre 1024 et 65535.");
            return;
        }

        IsBusy = true;
        Message = null;
        try
        {
            _service.AllowLan = AllowLan;
            _service.PhoneRefresh = PhoneRefresh;
            _service.Port = port;
            if (AllowLan && IsWindows && !HasFirewallRule(port))
            {
                var ask = _dialogs is null || await _dialogs.ConfirmAsync(
                    Tr.T("Affichage web"),
                    Tr.F("Pour que la télévision ou le téléphone joignent Cinedex, Windows doit laisser entrer les connexions sur le port {0}. Cinedex va ajouter une règle au pare-feu, limitée à Cinedex.exe, à ce port, aux réseaux privés et aux appareils de votre réseau local. Windows va demander votre accord (droits d'administrateur).", port));
                if (ask && !AddFirewallRule(port))
                {
                    Message = Tr.T("La règle du pare-feu n'a pas été ajoutée : si Windows le demande, n'autorisez Cinedex que sur les réseaux privés.");
                }
            }

            if (await _service.StartAsync() is { } error)
            {
                Message = error;
            }
        }
        finally
        {
            IsBusy = false;
            Refresh();
        }
    }

    [RelayCommand]
    private async Task StopAsync()
    {
        IsBusy = true;
        try
        {
            await _service.StopAsync();
        }
        finally
        {
            IsBusy = false;
            Refresh();
        }
    }

    [RelayCommand]
    private void OpenInBrowser()
    {
        if (_service.Server is { } server && !WebLinks.OpenLocal(server.LocalUrl + "k/" + server.Access.Token))
        {
            Message = Tr.T("Le navigateur n'a pas pu être ouvert.");
        }
    }

    [RelayCommand]
    private async Task CopyLinkAsync()
    {
        if (_service.Server is { } server && _dialogs is not null)
        {
            Message = await _dialogs.CopyTextAsync(server.AccessLink)
                ? Tr.T("Lien copié. Il donne accès au catalogue sans code : ne l'envoyez qu'aux personnes de la maison.")
                : Tr.T("Le presse-papiers n'est pas disponible.");
        }
    }

    [RelayCommand]
    private void RemoveRule()
    {
        if (WebShowcaseService.ParsePort(PortText) is not { } port)
        {
            return;
        }

        Message = RemoveFirewallRule(port)
            ? Tr.F("Règle du pare-feu retirée (port {0}).", port)
            : Tr.T("La règle du pare-feu n'a pas été retirée (absente, ou demande refusée).");
    }

    /// <summary>Relit l'état du serveur : adresse, code, QR code.</summary>
    public void Refresh()
    {
        var server = _service.Server;
        IsRunning = server is not null;
        IsLanRunning = server?.LanUrls.Count > 0;
        Address = server?.ShareUrl;
        OtherAddresses = server is null
            ? null
            : string.Join("   ", server.LanUrls.Skip(1).Append(server.LocalUrl).Where(u => u != server.ShareUrl));
        Pin = server is null ? null : server.Access.Pin[..3] + " " + server.Access.Pin[3..];
        var old = QrCode;
        QrCode = server is null ? null : new Bitmap(new MemoryStream(Cinedex.Web.QrCode.Png(server.AccessLink, 10)));
        old?.Dispose();
        if (server is { Options.AllowLan: true, LanUrls.Count: 0 })
        {
            Message = Tr.T("Aucune adresse de réseau local n'a été trouvée : cet ordinateur n'est relié à aucun réseau privé.");
        }

        OnPropertyChanged(nameof(StatusText));
    }
}
