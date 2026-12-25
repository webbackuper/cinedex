using Cinedex.Core.Titles;

namespace Cinedex.Media;

/// <summary>Rythme de la surveillance des dossiers.</summary>
/// <param name="Poll">Intervalle entre deux examens des fichiers en attente.</param>
/// <param name="Settle">Temps sans changement de taille avant de tenir une copie pour terminée.</param>
/// <param name="Retry">Intervalle entre deux recherches d'un dossier absent (disque débranché, partage réseau éteint).</param>
public sealed record FolderWatchTiming(TimeSpan Poll, TimeSpan Settle, TimeSpan Retry)
{
    /// <summary>Un fichier est proposé 10 à 15 secondes après la fin de sa copie ; un dossier absent est recherché chaque minute.</summary>
    public static FolderWatchTiming Default { get; } = new(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(1));
}

/// <summary>
/// Surveille des dossiers et signale les nouveaux fichiers vidéo une fois leur copie terminée. Ne fait que lire :
/// aucun fichier n'est ouvert en écriture, renommé, déplacé ou supprimé, et rien n'est importé ici (c'est à
/// l'utilisateur de le faire, à partir de <see cref="Found"/>).
/// <para>
/// Un dossier absent (disque débranché, chemin réseau injoignable) est recherché à intervalle régulier. À son
/// retour, ou après une perte d'événements (tampon plein, coupure réseau), ses fichiers créés ou modifiés depuis
/// la perte sont repris : les événements du système ne sont pas fiables sur un partage réseau.
/// </para>
/// </summary>
public sealed class FolderWatcher : IDisposable
{
    private static readonly StringComparer Comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly Lock _lock = new();
    private readonly List<Root> _roots;
    private readonly Dictionary<string, Pending> _pending = new(Comparer);
    private readonly HashSet<string> _proposed = new(Comparer);
    private readonly ScanOptions _options;
    private readonly Func<ISet<string>> _known;
    private readonly FolderWatchTiming _timing;
    private readonly CancellationTokenSource _stop = new();
    private readonly CancellationToken _token;
    private Task? _loop;
    private bool _disposed;

    /// <param name="roots">Dossiers à surveiller.</param>
    /// <param name="options">Fichiers retenus : extensions, mots ignorés, taille minimale, sous-dossiers.</param>
    /// <param name="known">Chemins déjà au catalogue, relus au moment de proposer : un fichier connu n'est jamais proposé.</param>
    /// <param name="timing">Rythme ; <see cref="FolderWatchTiming.Default"/> si nul.</param>
    public FolderWatcher(IEnumerable<string> roots, ScanOptions options, Func<ISet<string>> known, FolderWatchTiming? timing = null)
    {
        ArgumentNullException.ThrowIfNull(roots);
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _known = known ?? throw new ArgumentNullException(nameof(known));
        _timing = timing ?? FolderWatchTiming.Default;
        _token = _stop.Token;
        var now = DateTime.UtcNow;

        // Rien n'est touché ici : la recherche des dossiers se fait sur le fil de la surveillance, car un chemin
        // réseau injoignable peut faire attendre de longues secondes.
        _roots = [.. roots.Where(r => !string.IsNullOrWhiteSpace(r)).Select(Path.GetFullPath).Distinct(Comparer).Select(p => new Root(p, now))];
    }

    /// <summary>Nouveaux fichiers vidéo (chemins complets), signalés une seule fois chacun, sur le fil de la surveillance.</summary>
    public event Action<IReadOnlyList<string>>? Found;

    /// <summary>Dossiers absents au dernier passage.</summary>
    public IReadOnlyList<string> Unavailable
    {
        get
        {
            lock (_lock)
            {
                return [.. _roots.Where(r => r.Watcher is null && r.Checked).Select(r => r.Path)];
            }
        }
    }

    /// <summary>Dossiers effectivement surveillés au dernier passage.</summary>
    public IReadOnlyList<string> Watching
    {
        get
        {
            lock (_lock)
            {
                return [.. _roots.Where(r => r.Watcher is not null).Select(r => r.Path)];
            }
        }
    }

    public void Start()
    {
        if (_loop is not null)
        {
            return;
        }

        var token = _token;
        _loop = Task.Run(
            async () =>
            {
                while (!token.IsCancellationRequested)
                {
                    Tick();
                    try
                    {
                        await Task.Delay(_timing.Poll, token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                }
            },
            token);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stop.Cancel();
        lock (_lock)
        {
            foreach (var root in _roots)
            {
                root.Detach();
            }
        }

        try
        {
            _loop?.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
            // Arrêt : une erreur du dernier passage n'a plus personne à qui être signalée.
        }

        _stop.Dispose();
    }

    /// <summary>Un passage : dossiers absents ou en erreur, puis fichiers dont la copie est terminée.</summary>
    internal void Tick()
    {
        var now = DateTime.UtcNow;
        foreach (var root in Snapshot())
        {
            if (_token.IsCancellationRequested)
            {
                return;
            }

            CheckRoot(root, now);
        }

        var ready = Ready(DateTime.UtcNow);
        if (ready.Count == 0)
        {
            return;
        }

        // Rien n'est proposé deux fois, ni ce qui est déjà au catalogue, ni ce qui ne passe pas les règles du scan
        // (extensions, mots ignorés comme « sample », taille minimale).
        lock (_lock)
        {
            ready.RemoveAll(_proposed.Contains);
            _proposed.UnionWith(ready);
        }

        ready.RemoveAll(p => LibraryScanner.Ignored(Path.GetFileName(p), _options));
        if (ready.Count == 0)
        {
            return;
        }

        var found = LibraryScanner.FromPaths(ready, _options, _known(), _token)
            .Where(c => c.SizeBytes >= _options.MinimumBytes)
            .Select(c => c.FullPath)
            .ToList();
        if (found.Count > 0)
        {
            Found?.Invoke(found);
        }
    }

    private List<Root> Snapshot()
    {
        lock (_lock)
        {
            return [.. _roots];
        }
    }

    private void CheckRoot(Root root, DateTime now)
    {
        bool attached;
        DateTime? lostSince;
        lock (_lock)
        {
            attached = root.Watcher is not null && !root.Broken;
            lostSince = root.Broken ? root.LostSince : null;
            if (!attached && root.Watcher is null && now < root.NextTry)
            {
                return;
            }
        }

        if (attached)
        {
            if (Exists(root.Path))
            {
                return;
            }

            // Disque débranché ou partage éteint sans que le système l'ait signalé.
            lock (_lock)
            {
                root.Detach();
                root.LostSince = now;
                root.NextTry = now + _timing.Retry;
                root.Checked = true;
            }

            return;
        }

        if (lostSince is not null)
        {
            // Événements perdus : on repart d'une surveillance neuve et on reprend ce qui a pu passer inaperçu.
            lock (_lock)
            {
                root.Detach();
                root.LostSince = lostSince.Value;
            }
        }

        if (!Exists(root.Path))
        {
            lock (_lock)
            {
                root.NextTry = now + _timing.Retry;
                root.Checked = true;
            }

            return;
        }

        FileSystemWatcher watcher;
        try
        {
            watcher = new FileSystemWatcher(root.Path)
            {
                IncludeSubdirectories = _options.Recursive,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite,
                InternalBufferSize = 64 * 1024,
            };
            watcher.Created += (_, e) => Seen(e.FullPath, arrived: true);
            watcher.Changed += (_, e) => Seen(e.FullPath, arrived: false);
            watcher.Renamed += (_, e) => Seen(e.FullPath, arrived: true);
            watcher.Error += (_, _) => Lost(root);
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            lock (_lock)
            {
                root.NextTry = now + _timing.Retry;
                root.Checked = true;
            }

            return;
        }

        DateTime? catchUpFrom;
        lock (_lock)
        {
            if (_token.IsCancellationRequested)
            {
                watcher.Dispose();
                return;
            }

            // Absent dès le départ : on reprend aussi ce qui y est arrivé depuis le lancement de la surveillance.
            catchUpFrom = root.Checked || root.Broken ? root.LostSince : null;
            root.Watcher = watcher;
            root.Broken = false;
            root.Checked = true;
        }

        if (catchUpFrom is { } since)
        {
            CatchUp(root.Path, since - TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>Fichiers vidéo créés ou modifiés depuis <paramref name="since"/> : mis en attente comme s'ils venaient d'arriver.</summary>
    private void CatchUp(string folder, DateTime since)
    {
        var enumeration = new EnumerationOptions { RecurseSubdirectories = _options.Recursive, IgnoreInaccessible = true };
        try
        {
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", enumeration))
            {
                if (_token.IsCancellationRequested)
                {
                    return;
                }

                if (FileNameParser.IsVideo(file.Name, _options.VideoExtensions) && (file.CreationTimeUtc >= since || file.LastWriteTimeUtc >= since))
                {
                    Seen(file.FullName, arrived: false);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            // Disque arraché pendant la reprise : le passage suivant le verra absent.
        }
    }

    private void Lost(Root root)
    {
        lock (_lock)
        {
            if (!root.Broken)
            {
                root.Broken = true;
                root.LostSince = DateTime.UtcNow;
            }
        }
    }

    /// <summary>
    /// Événement du système : un fichier vidéo à suivre, ou un dossier arrivé d'un coup (<paramref name="arrived"/> :
    /// créé, déplacé ou renommé ; un dossier simplement modifié n'est pas reparcouru).
    /// </summary>
    private void Seen(string path, bool arrived)
    {
        if (_token.IsCancellationRequested)
        {
            return;
        }

        if (FileNameParser.IsVideo(path, _options.VideoExtensions))
        {
            lock (_lock)
            {
                if (!_proposed.Contains(path))
                {
                    _pending.TryAdd(path, new Pending(DateTime.UtcNow));
                }
            }

            return;
        }

        if (!arrived || !Directory.Exists(path))
        {
            return;
        }

        // Un dossier déplacé d'un coup ne signale que lui-même : on regarde ce qu'il contient.
        var enumeration = new EnumerationOptions { RecurseSubdirectories = _options.Recursive, IgnoreInaccessible = true };
        try
        {
            foreach (var file in Directory.EnumerateFiles(path, "*", enumeration))
            {
                if (FileNameParser.IsVideo(file, _options.VideoExtensions))
                {
                    Seen(file, arrived: false);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Dossier disparu entre-temps.
        }
    }

    /// <summary>Fichiers en attente dont la taille ne bouge plus et qu'aucun programme n'écrit encore.</summary>
    private List<string> Ready(DateTime now)
    {
        List<KeyValuePair<string, Pending>> pending;
        lock (_lock)
        {
            pending = [.. _pending];
        }

        var ready = new List<string>();
        foreach (var (path, state) in pending)
        {
            long? size;
            try
            {
                var info = new FileInfo(path);
                size = info.Exists ? info.Length : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                size = null;
            }

            lock (_lock)
            {
                if (size is null)
                {
                    // Supprimé, renommé ou disque arraché : un nouvel événement le remettra en attente.
                    _pending.Remove(path);
                }
                else if (size != state.Size)
                {
                    state.Size = size;
                    state.Changed = now;
                }
                else if (now - state.Changed >= _timing.Settle)
                {
                    if (StillWritten(path))
                    {
                        state.Changed = now;
                    }
                    else
                    {
                        _pending.Remove(path);
                        ready.Add(path);
                    }
                }
            }
        }

        return ready;
    }

    /// <summary>Vrai si un programme a encore le fichier ouvert en écriture (copie en cours) : l'ouvrir en lecture partagée échoue.</summary>
    private static bool StillWritten(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.None);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static bool Exists(string path)
    {
        try
        {
            return Directory.Exists(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private sealed class Root(string path, DateTime started)
    {
        public string Path { get; } = path;

        public FileSystemWatcher? Watcher { get; set; }

        /// <summary>Vrai une fois le dossier cherché au moins une fois.</summary>
        public bool Checked { get; set; }

        /// <summary>Événements perdus : surveillance à refaire au prochain passage.</summary>
        public bool Broken { get; set; }

        /// <summary>Depuis quand les événements de ce dossier ne sont plus reçus.</summary>
        public DateTime LostSince { get; set; } = started;

        public DateTime NextTry { get; set; } = DateTime.MinValue;

        public void Detach()
        {
            if (Watcher is { } watcher)
            {
                Watcher = null;
                watcher.EnableRaisingEvents = false;
                watcher.Dispose();
            }
        }
    }

    private sealed class Pending(DateTime seen)
    {
        public long? Size { get; set; }

        public DateTime Changed { get; set; } = seen;
    }
}
