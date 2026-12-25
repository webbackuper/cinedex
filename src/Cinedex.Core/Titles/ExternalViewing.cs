using System.Globalization;
using Cinedex.Core.Localization;

namespace Cinedex.Core.Titles;

/// <summary>
/// Un visionnage venu d'ailleurs (Jellyfin, Emby, Letterboxd) : ce qu'il faut pour le rapprocher d'un titre du
/// catalogue, et sa date si elle est connue.
/// </summary>
/// <param name="SourceId">Identifiant chez la source, pour le rapport.</param>
/// <param name="Path">Chemin du fichier tel que le serveur le voit (Jellyfin), sinon null.</param>
/// <param name="WatchedAt">Date du visionnage ; null si la source dit seulement « vu ».</param>
public sealed record ExternalViewing(
    string SourceId,
    string Name,
    int? Year,
    int? TmdbId,
    string? ImdbId,
    string? Path,
    DateTimeOffset? WatchedAt);

/// <summary>
/// Correspondance de chemins entre le serveur et cet ordinateur : « /media/films » côté serveur correspond à
/// « \\NAS\films » ou « F:\Films » ici. Vide : les chemins sont comparés tels quels.
/// </summary>
public sealed record PathMapping(string? ServerPrefix, string? LocalPrefix)
{
    public static readonly PathMapping None = new(null, null);

    /// <summary>Le chemin du serveur traduit en chemin local, normalisé pour la comparaison (« / », minuscules).</summary>
    public string? Map(string? serverPath)
    {
        if (string.IsNullOrWhiteSpace(serverPath))
        {
            return null;
        }

        var path = Normalize(serverPath);
        var from = Normalize(ServerPrefix);
        if (from.Length > 0 && (path == from || path.StartsWith(from + "/", StringComparison.Ordinal)))
        {
            path = Normalize(LocalPrefix) + path[from.Length..];
        }

        return path;
    }

    /// <summary>Séparateurs unifiés, sans « / » final, en minuscules : Windows ne distingue pas la casse.</summary>
    public static string Normalize(string? path) =>
        (path ?? string.Empty).Trim().Replace('\\', '/').TrimEnd('/').ToLowerInvariant();

    /// <summary>Le nom du fichier, normalisé.</summary>
    public static string FileName(string path)
    {
        var normalized = Normalize(path);
        var slash = normalized.LastIndexOf('/');
        return slash < 0 ? normalized : normalized[(slash + 1)..];
    }
}

/// <summary>Par quoi un visionnage a été rapproché d'un titre, du plus sûr au moins sûr.</summary>
public enum MatchKind
{
    Tmdb,
    Imdb,
    Path,
    FileName,
    TitleYear,
}

/// <summary>Un visionnage rapproché d'un titre du catalogue.</summary>
/// <param name="WatchedAt">Horodatage UTC tel qu'il sera écrit (« 2024-05-01T20:00:00.000Z »), ou null.</param>
public sealed record ViewingMatch(ExternalViewing Source, long TitleId, string Title, int? Year, MatchKind By, string? WatchedAt)
{
    public string ByText => By switch
    {
        MatchKind.Tmdb => Tr.T("identifiant TMDb"),
        MatchKind.Imdb => Tr.T("identifiant IMDb"),
        MatchKind.Path => Tr.T("chemin du fichier"),
        MatchKind.FileName => Tr.T("nom du fichier"),
        _ => Tr.T("titre et année"),
    };
}

/// <summary>Un visionnage qu'aucun titre du catalogue n'a reconnu, ou que plusieurs titres pourraient revendiquer.</summary>
public sealed record UnmatchedViewing(ExternalViewing Source, string Reason);

/// <summary>
/// Aperçu d'un import de visionnages, avant toute écriture : ce qui sera ajouté, ce qui est déjà là, ce qui n'a
/// pas été reconnu. Règle : la source ne fait qu'ajouter ; rien n'est retiré ni modifié dans Cinedex.
/// </summary>
public sealed record ViewingImportPlan(
    IReadOnlyList<ViewingMatch> ToAdd,
    IReadOnlyList<ViewingMatch> AlreadyPresent,
    IReadOnlyList<UnmatchedViewing> Unmatched)
{
    public static readonly ViewingImportPlan Empty = new([], [], []);
}

/// <summary>Une note rapprochée d'un film ; <paramref name="Current"/> : « Ma note » actuelle dans Cinedex.</summary>
public sealed record RatingMatch(ExternalRating Source, long TitleId, string Title, int? Year, MatchKind By, double? Current)
{
    public string RatingText => Source.Rating.ToString("0.#", CultureInfo.CurrentCulture) + " / 10";

    public string CurrentText => Current is { } current ? Tr.F("Cinedex garde sa note : {0} / 10", current.ToString("0.#", CultureInfo.CurrentCulture)) : string.Empty;
}

/// <summary>Aperçu d'un import de notes : celles qui remplissent une note vide, celles gardées, celles non reconnues.</summary>
public sealed record RatingImportPlan(
    IReadOnlyList<RatingMatch> ToSet,
    IReadOnlyList<RatingMatch> Kept,
    IReadOnlyList<UnmatchedViewing> Unmatched)
{
    public static readonly RatingImportPlan Empty = new([], [], []);
}
