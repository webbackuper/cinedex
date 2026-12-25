using Cinedex.Core.Metadata;

namespace Cinedex.Core.Titles;

/// <summary>
/// Champs d'une fiche protégés des mises à jour (TMDb, .nfo) : posés d'office quand l'utilisateur les
/// modifie dans la fiche, retirés en décochant la case. La fiche entière se verrouille à part (<see cref="TitleDetail.IsLocked"/>).
/// </summary>
[Flags]
public enum LockedFields
{
    None = 0,

    /// <summary>Titre et titre original (et donc la clé de tri).</summary>
    Title = 1,

    /// <summary>Synopsis et accroche.</summary>
    Overview = 2,

    Poster = 4,

    Genres = 8,
}

public static class LockedFieldsExtensions
{
    /// <summary>Les options d'import privées de ce que les verrous protègent.</summary>
    public static ImportOptions Respecting(this ImportOptions options, LockedFields locked)
    {
        ArgumentNullException.ThrowIfNull(options);
        return locked == LockedFields.None
            ? options
            : options with
            {
                UpdateTitle = options.UpdateTitle && !locked.HasFlag(LockedFields.Title),
                UpdateOverview = options.UpdateOverview && !locked.HasFlag(LockedFields.Overview),
                UpdateGenres = options.UpdateGenres && !locked.HasFlag(LockedFields.Genres),
                DownloadPoster = options.DownloadPoster && !locked.HasFlag(LockedFields.Poster),
            };
    }
}
