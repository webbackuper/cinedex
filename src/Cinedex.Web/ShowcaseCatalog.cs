using System.Globalization;
using Cinedex.Core.Localization;
using Cinedex.Core.Titles;
using Cinedex.Data;

namespace Cinedex.Web;

/// <summary>Une vignette d'une rangée : un titre, ou une collection (<see cref="IsCollection"/>).</summary>
public sealed record ShowcaseItem(long Id, string Title, int? Year, bool HasPoster, double? Rating, bool IsSeries, bool IsCollection = false);

/// <summary>Une rangée horizontale de la page d'accueil.</summary>
public sealed record ShowcaseRow(string Key, string Title, IReadOnlyList<ShowcaseItem> Items, int Total);

/// <summary>Le grand bandeau du haut de la page.</summary>
public sealed record ShowcaseHero(long Id, string Title, string? Meta, string? Overview, bool HasBackdrop, bool HasPoster, string? Trailer);

public sealed record ShowcaseHome(string Name, ShowcaseHero? Hero, IReadOnlyList<ShowcaseRow> Rows);

public sealed record ShowcaseRatings(double? Imdb, double? Tmdb, int? Metascore, int? Tomatometer);

public sealed record ShowcasePerson(string Name, string? Character);

public sealed record ShowcaseCollectionLink(long Id, string Name);

/// <summary>La fiche en surimpression. Ni chemin de fichier, ni prêt, ni prix, ni commentaire : rien qui ne soit pas fait pour être montré.</summary>
public sealed record ShowcaseDetail(
    long Id,
    string Title,
    string? OriginalTitle,
    int? Year,
    string? Runtime,
    string? Certification,
    IReadOnlyList<string> Genres,
    string? Tagline,
    string? Overview,
    ShowcaseRatings Ratings,
    IReadOnlyList<string> Directors,
    IReadOnlyList<ShowcasePerson> Cast,
    string? Trailer,
    bool HasBackdrop,
    bool HasPoster,
    bool IsSeries,
    ShowcaseCollectionLink? Collection,
    IReadOnlyList<ShowcaseItem> Similar);

public sealed record ShowcaseSaga(long Id, string Name, IReadOnlyList<ShowcaseItem> Items);

/// <summary>
/// Ce que montre l'affichage web, lu sur une base ouverte en lecture seule. Seuls les titres possédés y
/// figurent (la liste de souhaits reste privée), et les titres pour adultes suivent le réglage de
/// l'application. Le contenu est recalculé au plus une fois par minute : la page se recharge souvent, le
/// catalogue change rarement.
/// </summary>
public sealed class ShowcaseCatalog
{
    /// <summary>Vignettes par rangée sur l'accueil ; « Tout voir » donne la rangée entière.</summary>
    public const int RowPreview = 40;

    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(1);

    private readonly CatalogDatabase _database;
    private readonly TitleRepository _titles;
    private readonly HomeRepository _home;
    private readonly ImageStore _images;
    private readonly Func<bool> _hideAdult;
    private readonly Func<IReadOnlyCollection<string>> _mountedLabels;
    private readonly TimeProvider _clock;
    private readonly Lock _gate = new();
    private Snapshot? _snapshot;

    public ShowcaseCatalog(
        CatalogDatabase database,
        string imagesDirectory,
        string name,
        Func<bool>? hideAdult = null,
        Func<IReadOnlyCollection<string>>? mountedLabels = null,
        TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
        _titles = new TitleRepository(database);
        _home = new HomeRepository(database);
        _images = new ImageStore(database, imagesDirectory);
        Name = name;
        _hideAdult = hideAdult ?? (() => false);
        _mountedLabels = mountedLabels ?? (() => Volumes.Current().Labels);
        _clock = clock ?? TimeProvider.System;
    }

    public string Name { get; }

    /// <summary>Oublie le contenu calculé : la prochaine page le relit.</summary>
    public void Invalidate()
    {
        lock (_gate)
        {
            _snapshot = null;
        }
    }

    public ShowcaseHome Home()
    {
        var snapshot = Current();
        var rows = snapshot.Rows
            .Where(r => r.Items.Count > 0)
            .Select(r => r with { Items = [.. r.Items.Take(RowPreview)] })
            .ToList();
        return new ShowcaseHome(Name, PickHero(snapshot), rows);
    }

    /// <summary>Une rangée entière (« Tout voir »), ou les films, ou les séries.</summary>
    public ShowcaseRow? Row(string key)
    {
        var snapshot = Current();
        return key switch
        {
            "movies" => Full("movies", Tr.T("Films"), snapshot.All.Where(t => t.Kind == TitleKind.Movie).Select(Item)),
            "series" => Full("series", Tr.T("Séries"), snapshot.All.Where(t => t.Kind == TitleKind.Series).Select(Item)),
            _ => snapshot.Rows.FirstOrDefault(r => string.Equals(r.Key, key, StringComparison.Ordinal)),
        };
    }

    /// <summary>Recherche dans les titres montrés : titre ou titre original, sans tenir compte des accents ni de la casse.</summary>
    public IReadOnlyList<ShowcaseItem> Search(string? text, int limit = 120)
    {
        var query = (text ?? string.Empty).Trim();
        if (query.Length == 0)
        {
            return [];
        }

        if (query.Length > 100)
        {
            query = query[..100];
        }

        var compare = CultureInfo.InvariantCulture.CompareInfo;
        const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        bool Matches(string? value) => value is not null && compare.IndexOf(value, query, Loose) >= 0;
        return Current().All
            .Where(t => Matches(t.Title) || Matches(t.OriginalTitle))
            .OrderBy(t => compare.IsPrefix(t.Title, query, Loose) ? 0 : 1)
            .ThenBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase)
            .Take(limit)
            .Select(Item)
            .ToList();
    }

    public ShowcaseDetail? Detail(long id)
    {
        var snapshot = Current();
        if (!snapshot.ById.TryGetValue(id, out var summary) || _titles.Get(id) is not { } detail)
        {
            return null;
        }

        var credits = _titles.Credits(id);
        var directors = credits.Where(c => c.Role == "director").Select(c => c.Name).Distinct(StringComparer.Ordinal).ToList();
        var cast = credits.Where(c => c.Role == "actor").Take(12).Select(c => new ShowcasePerson(c.Name, Blank(c.Character))).ToList();
        ShowcaseCollectionLink? collection = null;
        if (new CollectionRepository(_database).ForTitle(id) is { } owner && summary.CollectionName is { } collectionName &&
            snapshot.Collections.ContainsKey(owner.Id))
        {
            collection = new ShowcaseCollectionLink(owner.Id, collectionName);
        }

        var similar = new RecommendationRepository(_database).For(id, 24)
            .Select(r => snapshot.ById.GetValueOrDefault(r.TitleId))
            .OfType<TitleSummary>()
            .Take(12)
            .Select(Item)
            .ToList();
        return new ShowcaseDetail(
            id,
            detail.Title,
            string.Equals(detail.OriginalTitle, detail.Title, StringComparison.Ordinal) ? null : Blank(detail.OriginalTitle),
            detail.Year,
            Blank(detail.RuntimeText),
            Blank(detail.Certification),
            [.. _titles.GenreLabels(id).Select(Tr.T)],
            Blank(detail.Tagline),
            Blank(detail.Overview),
            new ShowcaseRatings(detail.ImdbRating, detail.TmdbRating, detail.Metascore, detail.Tomatometer),
            directors,
            cast,
            Trailers.YouTubeId(detail.TrailerUrl),
            snapshot.Backdrops.Contains(id),
            summary.PosterRelativePath is not null,
            summary.Kind == TitleKind.Series,
            collection,
            similar);
    }

    public ShowcaseSaga? Collection(long id)
    {
        var snapshot = Current();
        if (!snapshot.Collections.TryGetValue(id, out var summary))
        {
            return null;
        }

        var members = new CollectionRepository(_database).Members(id)
            .Select(m => snapshot.ById.GetValueOrDefault(m.TitleId))
            .OfType<TitleSummary>()
            .Select(Item)
            .ToList();
        return new ShowcaseSaga(id, summary.Name, members);
    }

    /// <summary>
    /// Fichier image d'un titre montré (« poster » ou « backdrop »), résolu dans le dossier des images
    /// seulement. Un titre qui n'est pas montré n'a pas d'image : on ne devine rien par les numéros.
    /// </summary>
    public string? TitleImage(long id, string role)
    {
        if (role is not ("poster" or "backdrop") || !Current().ById.ContainsKey(id))
        {
            return null;
        }

        return Allowed(_images.PathFor(id, role));
    }

    public string? CollectionImage(long id) =>
        Current().Collections.TryGetValue(id, out var summary) && summary.PosterRelativePath is { } relative
            ? Allowed(_images.ResolveInside(relative))
            : null;

    private static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png", ".webp", ".gif"];

    private static string? Allowed(string? path) =>
        path is not null && ImageExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) ? path : null;

    private ShowcaseHero? PickHero(Snapshot snapshot)
    {
        // Un décor et un synopsis d'abord, une bande-annonce de préférence, et une bonne note.
        var withBackdrop = snapshot.All.Where(t => snapshot.Backdrops.Contains(t.Id) && !string.IsNullOrWhiteSpace(t.Overview)).ToList();
        var withTrailer = withBackdrop.Where(t => snapshot.Trailers.ContainsKey(t.Id)).ToList();
        var candidates = (withTrailer.Count > 0 ? withTrailer : withBackdrop)
            .OrderByDescending(t => Rating(t) ?? 0)
            .Take(24)
            .ToList();
        if (candidates.Count == 0)
        {
            candidates = [.. snapshot.All.Where(t => t.PosterRelativePath is not null).OrderByDescending(t => Rating(t) ?? 0).Take(24)];
        }

        if (candidates.Count == 0)
        {
            return null;
        }

#pragma warning disable CA5394 // Tirage d'agrément, pas d'usage cryptographique.
        var pick = candidates[Random.Shared.Next(candidates.Count)];
#pragma warning restore CA5394
        var overview = _titles.Get(pick.Id)?.Overview ?? pick.Overview;
        return new ShowcaseHero(
            pick.Id,
            pick.Title,
            Meta(pick),
            Blank(overview),
            snapshot.Backdrops.Contains(pick.Id),
            pick.PosterRelativePath is not null,
            snapshot.Trailers.GetValueOrDefault(pick.Id));
    }

    private static string? Meta(TitleSummary title)
    {
        var parts = new List<string>(4);
        if (title.Year is { } year)
        {
            parts.Add(year.ToString(CultureInfo.InvariantCulture));
        }

        if (TitleText.FormatRuntime(title.RuntimeMinutes) is { Length: > 0 } runtime)
        {
            parts.Add(runtime);
        }

        if (title.GenresText.Length > 0)
        {
            parts.Add(title.GenresText);
        }

        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    private Snapshot Current()
    {
        lock (_gate)
        {
            var now = _clock.GetUtcNow();
            if (_snapshot is { } existing && now - existing.At < Lifetime)
            {
                return existing;
            }

            _snapshot = Build(now);
            return _snapshot;
        }
    }

    private Snapshot Build(DateTimeOffset now)
    {
        var all = _titles.Query(new TitleQuery(Filter: QuickFilter.Owned, HideAdult: _hideAdult()));
        var byId = all.ToDictionary(t => t.Id);
        var backdrops = _home.WithImage("backdrop");
        var trailers = new Dictionary<long, string>();
        foreach (var (id, url) in TrailerUrls())
        {
            if (byId.ContainsKey(id) && Trailers.YouTubeId(url) is { } video)
            {
                trailers[id] = video;
            }
        }

        var collections = new CollectionRepository(_database).List()
            .Where(c => c.Owned > 0)
            .ToDictionary(c => c.Id);
        var day = DateOnly.FromDateTime(now.LocalDateTime);
        var rows = new List<ShowcaseRow>();
        ShowcaseRow Ids(string key, string title, IEnumerable<long> ids) =>
            Full(key, title, ids.Select(byId.GetValueOrDefault).OfType<TitleSummary>().Select(Item));

        rows.Add(Ids("tonight", Tr.T("À voir ce soir"), _home.Tonight(_mountedLabels(), day, 40)));
        rows.Add(Ids("added", Tr.T("Récemment ajoutés"), _home.JustAdded(80)));
        var recommendations = new RecommendationRepository(_database);
        foreach (var seen in _home.RecentlyViewed(2))
        {
            if (byId.TryGetValue(seen, out var source))
            {
                var key = "like-" + seen.ToString(CultureInfo.InvariantCulture);
                rows.Add(Ids(key, Tr.F("Vous aimerez aussi, après « {0} »", source.Title), recommendations.For(seen, 40).Select(r => r.TitleId)));
            }
        }

        rows.Add(Ids("saga", Tr.T("Reprendre une saga"), _home.ResumeSaga(40)));
        rows.Add(Full("top", Tr.T("Les mieux notés"), all.Where(t => Rating(t) is not null).OrderByDescending(t => Rating(t)).Take(80).Select(Item)));
        var references = new ReferenceListRepository(_database);
        foreach (var list in references.All().Where(l => l.Owned > 0))
        {
            // Dans l'ordre du classement : les titres possédés seulement, la liste de souhaits reste privée.
            rows.Add(Ids(
                "ref-" + list.Id.ToString(CultureInfo.InvariantCulture),
                Tr.T(list.Name),
                references.Entries(list.Id).Where(e => e.OwnedTitleId is not null).Select(e => e.OwnedTitleId!.Value).Distinct()));
        }

        foreach (var group in _titles.Groups().Where(g => g.Count > 0))
        {
            rows.Add(Ids("list-" + Slug(group.Name), group.Name, _titles.GroupOrder(group.Name)));
        }

        rows.Add(Full(
            "collections",
            Tr.T("Collections"),
            collections.Values
                .OrderByDescending(c => c.Owned)
                .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(c => new ShowcaseItem(c.Id, c.Name, null, c.PosterRelativePath is not null, null, false, IsCollection: true))));
        rows.Add(Full("series", Tr.T("Séries"), all.Where(t => t.Kind == TitleKind.Series).OrderByDescending(t => Rating(t) ?? 0).Select(Item)));

        var genres = all
            .SelectMany(t => (t.Genres ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(g => (Genre: g, Title: t)))
            .GroupBy(x => x.Genre, StringComparer.Ordinal)
            .Where(g => g.Count() >= 3)
            .OrderByDescending(g => g.Count());
        foreach (var genre in genres)
        {
            rows.Add(Full(
                "genre-" + Slug(genre.Key),
                Tr.T(genre.Key),
                genre.Select(x => x.Title).OrderByDescending(t => Rating(t) ?? 0).ThenBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase).Select(Item)));
        }

        rows.Add(Ids("forgotten", Tr.T("À redécouvrir"), _home.Forgotten(day, 40)));
        return new Snapshot(now, all, byId, backdrops, trailers, collections, rows);
    }

    private List<(long Id, string Url)> TrailerUrls()
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, trailer_url FROM title WHERE coalesce(trailer_url, '') <> '';";
        using var reader = command.ExecuteReader();
        var list = new List<(long Id, string Url)>();
        while (reader.Read())
        {
            list.Add((reader.GetInt64(0), reader.GetString(1)));
        }

        return list;
    }

    private static ShowcaseRow Full(string key, string title, IEnumerable<ShowcaseItem> items)
    {
        var list = items.ToList();
        return new ShowcaseRow(key, title, list, list.Count);
    }

    private static ShowcaseItem Item(TitleSummary t) =>
        new(t.Id, t.Title, t.Year, t.PosterRelativePath is not null, Rating(t), t.Kind == TitleKind.Series);

    private static double? Rating(TitleSummary t) => t.ImdbRating ?? t.TmdbRating;

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>Clé de rangée stable et sûre dans une adresse : lettres et chiffres, le reste en tirets.</summary>
    internal static string Slug(string text)
    {
        var chars = text.Normalize(System.Text.NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            .Select(c => char.IsAsciiLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-');
        var slug = string.Join('-', new string([.. chars]).Split('-', StringSplitOptions.RemoveEmptyEntries));
        // Un nom fait seulement d'autres écritures (chinois, arabe…) garde une clé, tirée de son empreinte.
        return slug.Length > 0 ? slug : "x" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..12];
    }

    private sealed record Snapshot(
        DateTimeOffset At,
        IReadOnlyList<TitleSummary> All,
        IReadOnlyDictionary<long, TitleSummary> ById,
        IReadOnlySet<long> Backdrops,
        IReadOnlyDictionary<long, string> Trailers,
        IReadOnlyDictionary<long, CollectionSummary> Collections,
        IReadOnlyList<ShowcaseRow> Rows);
}
