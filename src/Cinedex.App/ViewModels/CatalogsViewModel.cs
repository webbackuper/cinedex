using Cinedex.App.Services;
using System.Collections.ObjectModel;
using Cinedex.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cinedex.Core.Localization;

namespace Cinedex.App.ViewModels;

/// <summary>Catalogues multiples : liste, ouverture, création, renommage, suppression (déplacement en sauvegarde).</summary>
public sealed partial class CatalogsViewModel : ObservableObject
{
    private readonly CatalogManager _manager;
    private readonly Action<string> _open;
    private readonly SettingsStore _currentSettings;
    private readonly Action<string>? _renameCurrent;
    private readonly Action<string>? _restoreCurrent;

    public CatalogsViewModel(CatalogManager manager, string current, Action<string> open, SettingsStore currentSettings, Action<string>? renameCurrent = null, Action<string>? restoreCurrent = null)
    {
        _restoreCurrent = restoreCurrent;
        _manager = manager;
        _open = open;
        _renameCurrent = renameCurrent;
        _currentSettings = currentSettings;
        Current = current;
        Reload();
        Selected = Catalogs.FirstOrDefault(c => c.Name == current);
    }

    public string Current { get; }

    /// <summary>
    /// Vrai quand une opération tourne sur le catalogue ouvert (mise à jour TMDb, import, export, sauvegarde) :
    /// en changer libérerait ses services en pleine écriture. Ouvrir et créer un catalogue sont alors refusés.
    /// </summary>
    public Func<bool>? IsOperationRunning { get; init; }

    private bool RefuseWhileBusy()
    {
        if (IsOperationRunning?.Invoke() != true)
        {
            return false;
        }

        Message = Tr.T("Une opération est en cours sur ce catalogue. Attendez qu'elle se termine, puis changez de catalogue.");
        return true;
    }

    public ObservableCollection<CatalogEntry> Catalogs { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand), nameof(RemoveCommand))]
    public partial CatalogEntry? Selected { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    public partial string NameText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? Message { get; set; }

    /// <summary>Vrai quand un autre catalogue a été ouvert : la fenêtre de gestion se ferme.</summary>
    [ObservableProperty]
    public partial bool Switched { get; set; }

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private void Open()
    {
        if (RefuseWhileBusy())
        {
            return;
        }

        _open(Selected!.Name);
        Switched = true;
    }

    private bool CanOpen() => Selected is not null && Selected.Name != Current;

    /// <summary>Crée un catalogue vide qui reprend les réglages du catalogue ouvert (langue, MediaInfo, .nfo...), puis l'ouvre.</summary>
    [RelayCommand(CanExecute = nameof(HasName))]
    private void Create()
    {
        if (RefuseWhileBusy())
        {
            return;
        }

        Run(() =>
        {
            var name = _manager.Create(NameText);
            ActivityJournal.Current.Write($"Catalogue créé : {name}");
            var settings = new SettingsStore(new CatalogDatabase(_manager.DatabasePath(name)));
            foreach (var (key, value) in _currentSettings.All())
            {
                settings.Set(key, value);
            }

            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            _open(name);
            Switched = true;
        });
    }

    /// <summary>Renomme le catalogue ouvert : il est fermé, renommé puis rouvert (Réglages > Maintenance).</summary>
    public void RenameCurrent(string newName) => _renameCurrent?.Invoke(newName);

    /// <summary>Restaure le catalogue ouvert depuis une sauvegarde : il est fermé, remplacé puis rouvert (Réglages > Sauvegardes).</summary>
    public void RestoreCurrent(string dumpPath) => _restoreCurrent?.Invoke(dumpPath);

    /// <summary>
    /// Renomme le catalogue choisi dans la liste avec le nom saisi. Le catalogue ouvert passe par l'application :
    /// il est fermé, renommé puis rouvert, et cette fenêtre se ferme. Le bouton reste actif : ce qui manque est
    /// expliqué dans le message.
    /// </summary>
    [RelayCommand]
    private void Rename()
    {
        if (Selected is not { } selected)
        {
            Message = Tr.T("Choisissez dans la liste le catalogue à renommer.");
            return;
        }

        if (_manager.RenameProblem(selected.Name, NameText) is { } problem)
        {
            Message = string.IsNullOrWhiteSpace(NameText)
                ? Tr.F("Saisissez le nouveau nom de « {0} » dans le champ ci-dessous, puis cliquez sur Renommer.", selected.Name)
                : problem;
            return;
        }

        if (selected.Name == Current)
        {
            if (_renameCurrent is null)
            {
                Message = Tr.T("Ouvrez un autre catalogue avant de renommer celui-ci.");
                return;
            }

            _renameCurrent(NameText);
            Switched = true;
            return;
        }

        var outcome = new CatalogRenamer(_manager).Rename(selected.Name, NameText);
        Message = outcome.Message;
        if (outcome.Done)
        {
            NameText = string.Empty;
            Reload();
            Selected = Catalogs.FirstOrDefault(c => c.Name == outcome.Name);
        }
    }

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private void Remove()
    {
        Run(() =>
        {
            var where = _manager.Remove(Selected!.Name, Current);
            Message = Tr.F("Catalogue retiré. Une copie complète est conservée dans {0}.", where);
            ActivityJournal.Current.Write($"Catalogue retiré (copie conservée dans {where})");
            Reload();
        });
    }

    private bool CanRemove() => Selected is not null && Selected.Name != Current;

    private bool HasName() => !string.IsNullOrWhiteSpace(NameText);

    private void Reload()
    {
        Catalogs.Clear();
        foreach (var catalog in _manager.List())
        {
            Catalogs.Add(catalog);
        }
    }

    private void Run(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or UnauthorizedAccessException)
        {
            Message = ex.Message;
        }
    }
}
