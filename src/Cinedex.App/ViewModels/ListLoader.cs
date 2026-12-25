using Cinedex.Core.Titles;
using Cinedex.Data;

namespace Cinedex.App.ViewModels;

/// <summary>
/// Comment la relecture de la liste s'exécute : dans l'application, la requête part en arrière-plan et la
/// relecture d'une vue est regroupée sur le prochain tour du répartiteur ; sans application (tests du modèle
/// seul), rien ne viendrait exécuter la suite, donc tout se fait sur place. Le chemin est le même.
/// </summary>
internal interface IListScheduler
{
    Task<T> Read<T>(Func<T> read);

    void Post(Func<Task> work);
}

/// <summary>Dans l'application : requête hors du fil d'interface, regroupement par le répartiteur.</summary>
internal sealed class BackgroundListScheduler : IListScheduler
{
    public static readonly BackgroundListScheduler Instance = new();

    public Task<T> Read<T>(Func<T> read) => Task.Run(read);

    public void Post(Func<Task> work) => Avalonia.Threading.Dispatcher.UIThread.Post(async () => await work());
}

/// <summary>Sans application (tests du modèle seul) : lecture et relecture sur place, terminées au retour.</summary>
internal sealed class InlineListScheduler : IListScheduler
{
    public static readonly InlineListScheduler Instance = new();

    public Task<T> Read<T>(Func<T> read)
    {
        try
        {
            return Task.FromResult(read());
        }
        catch (Exception ex)
        {
            return Task.FromException<T>(ex);
        }
    }

    public void Post(Func<Task> work) => work().GetAwaiter().GetResult();
}

/// <summary>Ce que la fenêtre principale fournit à la relecture de sa liste, et ce qu'elle fait du résultat.</summary>
internal interface IListHost
{
    /// <summary>Faux tant que le catalogue n'est pas chargé : les propriétés initialisées dans le constructeur relisent trop tôt.</summary>
    bool IsLoaded { get; }

    /// <summary>Filtre, tri, recherche et entrée du bandeau courants.</summary>
    TitleQuery CurrentQuery { get; }

    string Status { get; set; }

    IReadOnlyList<long> SelectedIds { get; }

    /// <summary>Les lignes affichées.</summary>
    IReadOnlyList<TitleSummary> Rows { get; }

    /// <summary>Ligne prête à afficher (affiche, ligne secondaire) ; appelée hors du fil d'interface.</summary>
    TitleSummary Prepare(TitleSummary title);

    /// <summary>Ce qui place une ligne dans le tri courant ; deux valeurs égales : la ligne n'a pas bougé de rang.</summary>
    object? SortKey(TitleSummary title);

    /// <summary>Titres à vérifier (revue des correspondances), compté avec la liste, hors du fil d'interface.</summary>
    int CountReviews();

    /// <summary>Installe une liste lue en entier : lignes, sélection gardée, compte rendu si <paramref name="announce"/>.</summary>
    void Install(IReadOnlyList<TitleSummary> rows, int reviews, IReadOnlyList<long> keep, bool announce);

    /// <summary>Remplace en place quelques lignes (absentes de <paramref name="fresh"/> : retirées), puis pose la sélection.</summary>
    void Replace(IReadOnlyDictionary<long, int> current, IReadOnlyDictionary<long, TitleSummary> fresh, IReadOnlyList<long> keep);
}

/// <summary>
/// Relecture de la liste principale, extraite de MainWindowViewModel (ARC-01, étape 3). Un seul chemin,
/// asynchrone, pour les trois demandes : une action qui relit tout (<see cref="Refresh"/>), un changement de
/// vue regroupé (<see cref="RefreshView"/>), une recherche (<see cref="RefreshAsync"/>). Une lecture dépassée
/// par une demande plus récente est interrompue, et son résultat n'est jamais installé. Une action qui ne
/// touche que quelques titres ne relit qu'eux (<see cref="Touch"/>).
/// </summary>
internal sealed class ListLoader(TitleRepository titles, IListHost host, Func<IListScheduler> scheduler)
{
    /// <summary>Au-delà de ce nombre de titres touchés, relire toute la liste coûte moins que les remplacer un par un.</summary>
    public const int TargetedRefreshLimit = 200;

    /// <summary>Numéro de la dernière demande : une lecture qui n'est plus la dernière n'est pas installée.</summary>
    private int _generation;

    private IReadOnlyList<long>? _viewSelect;

    private int _viewGeneration;

    private bool _viewRefreshScheduled;

    /// <summary>Interrompt la lecture de liste en cours (une délégation, pas le jeton : rien à libérer ici).</summary>
    private Action? _cancelRead;

    /// <summary>
    /// Dernière relecture demandée ; terminée quand la liste affichée correspond au filtre, au tri et au bandeau
    /// courants. Les tests d'interface l'attendent, l'application n'en a pas besoin.
    /// </summary>
    public Task ViewRefresh { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Relit toute la liste après une action. Dans l'application, la relecture part en arrière-plan (de l'ordre
    /// de la seconde à 12 000 titres, de 5 s à 50 000) : le message que l'action affiche juste après cet appel
    /// reste à l'écran.
    /// </summary>
    public void Refresh(IReadOnlyList<long> keep)
    {
        if (host.IsLoaded)
        {
            ViewRefresh = RefreshAsync(keep, statusAtRequest: host.Status);
        }
    }

    /// <summary>
    /// Relit la liste après un changement de vue : filtre, tri, entrée du bandeau, recherche effacée. Plusieurs
    /// changements dans la même foulée (un filtre qui en relâche un autre) ne donnent qu'une requête.
    /// </summary>
    public void RefreshView(IReadOnlyList<long>? selectIds = null)
    {
        if (!host.IsLoaded)
        {
            return;
        }

        _viewSelect = selectIds;
        _viewGeneration = ++_generation;
        if (_viewRefreshScheduled)
        {
            return;
        }

        _viewRefreshScheduled = true;
        var done = new TaskCompletionSource();
        ViewRefresh = done.Task;
        scheduler().Post(async () =>
        {
            _viewRefreshScheduled = false;
            try
            {
                // Une relecture passée entre-temps a déjà mis la liste à jour : ne pas la défaire.
                if (_viewGeneration == _generation)
                {
                    await RefreshAsync(_viewSelect ?? []);
                }
            }
            finally
            {
                done.TrySetResult();
            }
        });
    }

    /// <summary>
    /// Lit la liste et l'installe si elle est toujours la plus récente demandée. <paramref name="select"/> donne
    /// la sélection à poser ; sans lui, celle du moment est gardée. <paramref name="statusAtRequest"/> : message
    /// affiché au moment de la demande ; s'il a changé entre-temps (« 3 titre(s) supprimé(s) »), le compte des
    /// titres ne le remplace pas.
    /// </summary>
    public async Task RefreshAsync(IReadOnlyList<long>? select, string? statusAtRequest = null)
    {
        if (!host.IsLoaded)
        {
            return;
        }

        var generation = ++_generation;
        var query = host.CurrentQuery;
        List<TitleSummary> rows;
        int reviews;

        // La lecture précédente est dépassée : elle est interrompue au lieu de tourner jusqu'au bout pour rien
        // (« r », « ro », « rob » tapés vite lançaient trois requêtes de plusieurs secondes en parallèle).
        _cancelRead?.Invoke();
        using var cancel = new CancellationTokenSource();
        Action cancelThis = cancel.Cancel;
        _cancelRead = cancelThis;
        try
        {
            (rows, reviews) = await scheduler().Read(() =>
                (titles.QueryCancellable(query, cancel.Token).Select(host.Prepare).ToList(), host.CountReviews()));
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            host.Status = ex.Message;
            return;
        }
        finally
        {
            if (_cancelRead == cancelThis)
            {
                _cancelRead = null;
            }
        }

        if (generation == _generation)
        {
            host.Install(rows, reviews, select ?? host.SelectedIds, announce: statusAtRequest is null || host.Status == statusAtRequest);
        }
    }

    /// <summary>
    /// Relit ce qu'une action a modifié : les seules lignes touchées quand elles sont peu nombreuses (une
    /// demi-milliseconde au lieu d'une relecture de tout le catalogue), la liste entière sinon.
    /// </summary>
    public void Touch(IReadOnlyList<long> ids, IReadOnlyList<long>? selectIds = null)
    {
        if (ids.Count == 0)
        {
            Refresh(selectIds ?? ids);
        }
        else
        {
            RefreshTitles(ids, selectIds);
        }
    }

    /// <summary>
    /// Met à jour quelques titres de la liste sans tout relire (favori, vu, prêt) : chaque ligne est remplacée en
    /// place, ou retirée si elle ne correspond plus au filtre. Si un titre doit apparaître dans la liste, ou si sa
    /// valeur de tri a changé, toute la liste est relue pour le placer au bon rang ; de même au-delà de
    /// <see cref="TargetedRefreshLimit"/> titres.
    /// </summary>
    public void RefreshTitles(IReadOnlyList<long> ids, IReadOnlyList<long>? selectIds = null)
    {
        if (!host.IsLoaded)
        {
            return;
        }

        // Au-delà de la limite, la relecture complète : favori ou « vu » sur 5 000 titres sélectionnés remplaçaient
        // 5 000 lignes une à une, et la liste, qui suit chaque remplacement, restait figée près de deux minutes.
        if (ids.Count > TargetedRefreshLimit)
        {
            Refresh(selectIds ?? ids);
            return;
        }

        var rows = host.Rows;
        var wanted = ids.ToHashSet();
        var current = rows.Select((t, i) => (t.Id, i)).Where(x => wanted.Contains(x.Id)).ToDictionary(x => x.Id, x => x.i);
        var fresh = titles.Query(host.CurrentQuery with { Ids = ids }).ToDictionary(t => t.Id);

        // Un titre qui doit apparaître, ou dont la valeur de tri a changé (un titre renommé, une année
        // corrigée), n'est plus à sa place : seule la relecture complète le range au bon rang.
        if (fresh.Keys.Any(id => !current.ContainsKey(id)) ||
            fresh.Values.Any(title => !Equals(host.SortKey(title), host.SortKey(rows[current[title.Id]]))))
        {
            Refresh(selectIds ?? ids);
            return;
        }

        host.Replace(current, fresh, selectIds ?? ids);
    }
}
