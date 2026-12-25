using Cinedex.Data;
using Cinedex.Media;

namespace Cinedex.App.Services;

/// <summary>
/// Surveillance des dossiers du catalogue ouvert, selon ses réglages (<see cref="WatchSettings"/>, désactivée par
/// défaut). Ne fait que proposer : <see cref="Found"/> donne les nouveaux fichiers vidéo, que l'utilisateur importe
/// ou non depuis la fenêtre d'import. Rien n'est écrit, ni sur le disque ni dans la base.
/// </summary>
public sealed class FolderWatchService(SettingsStore settings, MediaFileRepository files) : IDisposable
{
    private FolderWatcher? _watcher;

    /// <summary>Rythme de la surveillance ; les tests le raccourcissent.</summary>
    public FolderWatchTiming Timing { get; init; } = FolderWatchTiming.Default;

    /// <summary>Nouveaux fichiers vidéo, sur le fil de la surveillance.</summary>
    public event Action<IReadOnlyList<string>>? Found;

    /// <summary>Dossiers que les réglages demandent de surveiller (vide si la surveillance est désactivée).</summary>
    public IReadOnlyList<string> Folders { get; private set; } = [];

    public bool IsWatching => _watcher is not null;

    /// <summary>Dossiers réellement surveillés : la surveillance s'arme en arrière-plan, peu après <see cref="Restart"/>.</summary>
    public IReadOnlyList<string> Watching => _watcher?.Watching ?? [];

    /// <summary>Dossiers absents au dernier passage (disque débranché, partage injoignable).</summary>
    public IReadOnlyList<string> Unavailable => _watcher?.Unavailable ?? [];

    /// <summary>(Re)lit les réglages et relance la surveillance ; à l'ouverture du catalogue et après les réglages.</summary>
    public void Restart()
    {
        Stop();
        var watch = WatchSettings.Load(settings);
        if (!watch.Enabled)
        {
            return;
        }

        var folders = files.ScanRoots().Select(r => r.Path).Where(watch.Watches).ToList();
        if (folders.Count == 0)
        {
            return;
        }

        Folders = folders;
        var watcher = new FolderWatcher(folders, ScanSettings.Load(settings).ToScanOptions(), files.AttachedPaths, Timing);
        watcher.Found += paths => Found?.Invoke(paths);
        _watcher = watcher;
        watcher.Start();
    }

    public void Stop()
    {
        Folders = [];
        _watcher?.Dispose();
        _watcher = null;
    }

    public void Dispose() => Stop();
}
