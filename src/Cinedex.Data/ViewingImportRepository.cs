using System.Globalization;
using Cinedex.Core.Localization;
using Cinedex.Core.Titles;
using Dapper;

namespace Cinedex.Data;

/// <summary>
/// Import de visionnages venus d'ailleurs (Jellyfin, Emby, Letterboxd) : rapprochement avec les films du
/// catalogue, aperçu, puis écriture de l'aperçu seulement.
/// <para>
/// Rapprochement, du plus sûr au moins sûr : identifiant TMDb, identifiant IMDb, chemin du fichier (après la
/// correspondance des chemins), nom du fichier s'il est unique, puis titre et année s'ils désignent un seul film.
/// Plusieurs candidats : le visionnage est signalé, jamais attribué au hasard.
/// </para>
/// <para>
/// Règle de conflit : la source ne fait qu'ajouter. Un visionnage daté est ajouté sauf si le titre en a déjà un
/// le même jour (UTC), quelle que soit son origine ; un « vu » sans date seulement si le titre n'a encore aucun
/// visionnage. Rien n'est retiré ni modifié : deux passages donnent le même résultat.
/// </para>
/// </summary>
public sealed class ViewingImportRepository(CatalogDatabase database)
{
    public ViewingImportPlan Plan(IReadOnlyList<ExternalViewing> viewings, PathMapping? mapping = null, bool matchTitleAndYear = true)
    {
        ArgumentNullException.ThrowIfNull(viewings);
        using var connection = database.Open();
        var matcher = new Matcher(connection, mapping ?? PathMapping.None, matchTitleAndYear);

        var existing = connection.Query<(long TitleId, string? Day)>(
            "SELECT title_id, substr(viewed_at, 1, 10) FROM viewing WHERE title_id IS NOT NULL;")
            .ToList();
        var days = existing.Where(v => v.Day is not null).Select(v => (v.TitleId, v.Day!)).ToHashSet();
        var seen = existing.Select(v => v.TitleId).ToHashSet();

        var toAdd = new List<ViewingMatch>();
        var present = new List<ViewingMatch>();
        var unmatched = new List<UnmatchedViewing>();
        foreach (var viewing in viewings)
        {
            var (titleId, by, reason) = matcher.Match(viewing);
            if (titleId is null)
            {
                unmatched.Add(new UnmatchedViewing(viewing, reason!));
                continue;
            }

            var movie = matcher.Movies[titleId.Value];
            var when = viewing.WatchedAt is { } at ? FormatTimestamp(at) : null;
            var match = new ViewingMatch(viewing, movie.Id, movie.Title, movie.Year, by, when);
            var duplicate = when is null ? seen.Contains(movie.Id) : days.Contains((movie.Id, when[..10]));
            if (duplicate)
            {
                present.Add(match);
                continue;
            }

            toAdd.Add(match);
            seen.Add(movie.Id);
            if (when is not null)
            {
                days.Add((movie.Id, when[..10]));
            }
        }

        return new ViewingImportPlan(toAdd, present, unmatched);
    }

    /// <summary>
    /// Aperçu des notes à reprendre : une note ne remplit que « Ma note » vide. Une note différente déjà dans
    /// Cinedex est gardée et signalée ; deux passages donnent le même résultat.
    /// </summary>
    public RatingImportPlan PlanRatings(IReadOnlyList<ExternalRating> ratings)
    {
        ArgumentNullException.ThrowIfNull(ratings);
        using var connection = database.Open();
        var matcher = new Matcher(connection, PathMapping.None, matchTitleAndYear: true);
        var current = connection.Query<(long Id, double? Rating)>("SELECT id, user_rating FROM title WHERE kind = 'movie';").ToDictionary(r => r.Id, r => r.Rating);

        var toSet = new List<RatingMatch>();
        var kept = new List<RatingMatch>();
        var unmatched = new List<UnmatchedViewing>();
        var planned = new HashSet<long>();
        foreach (var rating in ratings)
        {
            var source = new ExternalViewing(rating.SourceId, rating.Name, rating.Year, null, null, null, null);
            var (titleId, by, reason) = matcher.Match(source);
            if (titleId is null)
            {
                unmatched.Add(new UnmatchedViewing(source, reason!));
                continue;
            }

            var movie = matcher.Movies[titleId.Value];
            var match = new RatingMatch(rating, movie.Id, movie.Title, movie.Year, by, current.GetValueOrDefault(movie.Id));
            if (match.Current is null && planned.Add(movie.Id))
            {
                toSet.Add(match);
            }
            else
            {
                kept.Add(match);
            }
        }

        return new RatingImportPlan(toSet, kept, unmatched);
    }

    /// <summary>Écrit les notes de l'aperçu, seulement là où « Ma note » est encore vide. Renvoie le nombre écrit.</summary>
    public int ApplyRatings(RatingImportPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction();
        var written = 0;
        foreach (var match in plan.ToSet)
        {
            written += connection.Execute(
                "UPDATE title SET user_rating = @Rating, updated_at = strftime('%Y-%m-%dT%H:%M:%fZ', 'now') WHERE id = @TitleId AND user_rating IS NULL;",
                new { match.Source.Rating, match.TitleId },
                transaction);
        }

        transaction.Commit();
        return written;
    }

    /// <summary>
    /// Rapprochement d'un visionnage venu d'ailleurs avec un film du catalogue, du plus sûr au moins sûr :
    /// identifiant TMDb, IMDb, chemin du fichier, nom du fichier s'il est unique, titre et année s'ils ne
    /// désignent qu'un film.
    /// </summary>
    private sealed class Matcher
    {
        private readonly ILookup<int, MovieRow> _byTmdb;
        private readonly ILookup<string, MovieRow> _byImdb;
        private readonly ILookup<string, long> _byTitleYear;
        private readonly ILookup<string, long> _byPath;
        private readonly ILookup<string, long> _byFileName;
        private readonly PathMapping _mapping;
        private readonly bool _matchTitleAndYear;

        public Matcher(System.Data.IDbConnection connection, PathMapping mapping, bool matchTitleAndYear)
        {
            _mapping = mapping;
            _matchTitleAndYear = matchTitleAndYear;
            Movies = connection.Query<MovieRow>(
                "SELECT id AS Id, title AS Title, original_title AS OriginalTitle, year AS Year, tmdb_id AS TmdbId, imdb_id AS ImdbId FROM title WHERE kind = 'movie';")
                .ToDictionary(m => m.Id);
            _byTmdb = Movies.Values.Where(m => m.TmdbId is not null).ToLookup(m => m.TmdbId!.Value);
            _byImdb = Movies.Values.Where(m => m.ImdbId is not null).ToLookup(m => m.ImdbId!, StringComparer.OrdinalIgnoreCase);
            _byTitleYear = Movies.Values
                .SelectMany(m => new[] { m.Title, m.OriginalTitle }.Where(t => !string.IsNullOrWhiteSpace(t)).Distinct().Select(t => (Key: TitleKey(t!, m.Year), m.Id)))
                .ToLookup(x => x.Key, x => x.Id);

            var files = connection.Query<FileRow>(
                """
                SELECT c.title_id AS TitleId, coalesce(sr.path || '/', '') || mf.path AS Path
                FROM media_file mf
                JOIN copy c ON c.id = mf.copy_id
                LEFT JOIN scan_root sr ON sr.id = mf.scan_root_id;
                """)
                .Where(f => Movies.ContainsKey(f.TitleId) && !string.IsNullOrWhiteSpace(f.Path))
                .ToList();
            _byPath = files.ToLookup(f => PathMapping.Normalize(f.Path), f => f.TitleId);
            _byFileName = files.ToLookup(f => PathMapping.FileName(f.Path!), f => f.TitleId);
        }

        public Dictionary<long, MovieRow> Movies { get; }

        public (long? TitleId, MatchKind By, string? Reason) Match(ExternalViewing v)
        {
            if (v.TmdbId is { } tmdb && Single(_byTmdb[tmdb].Select(m => m.Id)) is { } a)
            {
                return (a, MatchKind.Tmdb, null);
            }

            if (v.ImdbId is { } imdb && Single(_byImdb[imdb].Select(m => m.Id)) is { } b)
            {
                return (b, MatchKind.Imdb, null);
            }

            if (_mapping.Map(v.Path) is { } local)
            {
                if (Single(_byPath[local]) is { } c)
                {
                    return (c, MatchKind.Path, null);
                }

                var name = PathMapping.FileName(local);
                var candidates = _byFileName[name].Distinct().ToList();
                if (candidates.Count == 1)
                {
                    return (candidates[0], MatchKind.FileName, null);
                }

                if (candidates.Count > 1)
                {
                    return (null, MatchKind.FileName, Tr.F("Plusieurs films ont un fichier nommé « {0} »", name));
                }
            }

            if (_matchTitleAndYear && !string.IsNullOrWhiteSpace(v.Name))
            {
                var candidates = _byTitleYear[TitleKey(v.Name, v.Year)].Distinct().ToList();
                if (candidates.Count == 1)
                {
                    return (candidates[0], MatchKind.TitleYear, null);
                }

                if (candidates.Count > 1)
                {
                    return (null, MatchKind.TitleYear, Tr.T("Plusieurs films ont ce titre et cette année"));
                }
            }

            return (null, MatchKind.TitleYear, Tr.T("Aucun film du catalogue ne correspond"));
        }
    }

    /// <summary>
    /// Écrit les visionnages de l'aperçu (source « import »), en une transaction. Le doublon est revérifié au
    /// moment d'écrire : un aperçu ancien, ou appliqué deux fois, n'ajoute rien de plus. Renvoie le nombre ajouté.
    /// </summary>
    public int Apply(ViewingImportPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction();
        var added = 0;
        foreach (var match in plan.ToAdd)
        {
            added += match.WatchedAt is null
                ? connection.Execute(
                    "INSERT INTO viewing (title_id, viewed_at, source) SELECT @TitleId, NULL, 'import' WHERE NOT EXISTS (SELECT 1 FROM viewing WHERE title_id = @TitleId);",
                    new { match.TitleId },
                    transaction)
                : connection.Execute(
                    """
                    INSERT INTO viewing (title_id, viewed_at, source)
                    SELECT @TitleId, @WatchedAt, 'import'
                    WHERE NOT EXISTS (SELECT 1 FROM viewing WHERE title_id = @TitleId AND substr(viewed_at, 1, 10) = substr(@WatchedAt, 1, 10));
                    """,
                    new { match.TitleId, match.WatchedAt },
                    transaction);
        }

        transaction.Commit();
        return added;
    }

    private static long? Single(IEnumerable<long> ids)
    {
        var list = ids.Distinct().Take(2).ToList();
        return list.Count == 1 ? list[0] : null;
    }

    /// <summary>Titre replié (sans accents, minuscules, sans ponctuation ni article initial) et année.</summary>
    internal static string TitleKey(string title, int? year)
    {
        var folded = TitleRepository.Fold(title);
        var letters = new string(folded.Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray());
        var words = letters.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (words.Count > 1 && words[0] is "the" or "a" or "an" or "le" or "la" or "les" or "l" or "un" or "une")
        {
            words.RemoveAt(0);
        }

        return string.Join(' ', words) + "|" + year?.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Même format que les visionnages saisis dans Cinedex.</summary>
    internal static string FormatTimestamp(DateTimeOffset when) =>
        when.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private sealed class MovieRow
    {
        public long Id { get; set; }

        public string Title { get; set; } = string.Empty;

        public string? OriginalTitle { get; set; }

        public int? Year { get; set; }

        public int? TmdbId { get; set; }

        public string? ImdbId { get; set; }
    }

    private sealed class FileRow
    {
        public long TitleId { get; set; }

        public string? Path { get; set; }
    }
}
