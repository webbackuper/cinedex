using Cinedex.Core.Localization;
using Cinedex.Core.Titles;
using Cinedex.Data;
using Cinedex.Media;

namespace Cinedex.App.Services;

/// <summary>
/// Un renommage prévu : le fichier d'origine, le nom qu'il prendrait, et la raison qui l'en empêche.
/// Un <see cref="Problem"/> non nul veut dire que rien ne sera fait pour ce fichier.
/// </summary>
public sealed record PlannedRename(MediaFileEntry File, string NewPath, string? Problem)
{
    public string OldName => Path.GetFileName(File.FullPath);

    public string NewName => Path.GetFileName(NewPath);

    public bool CanRename => Problem is null;
}

/// <summary>
/// Renomme les fichiers vidéo d'après la fiche : « Titre (Année).mkv ». Les fichiers qui l'accompagnent suivent,
/// sans quoi un lecteur comme Kodi ou Jellyfin ne les retrouverait plus : le .nfo, les sous-titres
/// (« Film.srt », « Film.fr.forced.srt »…) et les images au format Kodi (« Film-poster.jpg »…). Le renommage
/// est préparé entièrement avant d'être appliqué, pour que l'utilisateur voie ce qui va se passer ; chaque
/// film est renommé en entier ou pas du tout : au moindre échec, ce qui avait été déplacé pour lui est remis.
/// </summary>
public sealed class FileRenameService(TitleRepository titles, MediaFileRepository files)
{
    /// <summary>Extensions des fichiers qui accompagnent une vidéo sous le même nom : fiche, sous-titres, images.</summary>
    private static readonly HashSet<string> SidecarExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".nfo", ".srt", ".ass", ".ssa", ".sub", ".idx", ".vtt", ".sup", ".smi", ".jpg", ".jpeg", ".png", ".tbn", ".webp",
    };

    /// <summary>Suffixes des images Kodi : « Film-poster.jpg », « Film-fanart.jpg »…</summary>
    private static readonly string[] ArtSuffixes = ["-poster", "-fanart", "-thumb", "-landscape", "-banner", "-clearlogo", "-clearart", "-discart", "-logo"];

    /// <summary>Caractères qu'un nom de fichier ne peut pas porter, remplacés par un espace.</summary>
    private static readonly char[] Forbidden = [.. Path.GetInvalidFileNameChars(), ':', '*', '?', '"', '<', '>', '|'];

    /// <summary>
    /// Prépare le renommage des fichiers de ces titres. Rien n'est touché : le résultat dit ce qui serait
    /// renommé et ce qui ne le serait pas, avec sa raison.
    /// </summary>
    public IReadOnlyList<PlannedRename> Plan(IEnumerable<long> titleIds)
    {
        ArgumentNullException.ThrowIfNull(titleIds);
        var planned = new List<PlannedRename>();
        var taken = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var titleId in titleIds)
        {
            if (titles.Get(titleId) is not { } detail)
            {
                continue;
            }

            var ordered = files.FilesOf(titleId).OrderBy(f => f.Part).ThenBy(f => f.Id).ToList();
            foreach (var file in ordered)
            {
                // Plusieurs fichiers pour un même film : le numéro les distingue, sans quoi ils se chasseraient.
                var suffix = ordered.Count > 1 ? Tr.F(" - {0}", file.Part) : string.Empty;
                var target = Path.Combine(
                    Path.GetDirectoryName(file.FullPath) ?? string.Empty,
                    NameOf(detail) + suffix + Path.GetExtension(file.FullPath));
                planned.Add(new PlannedRename(file, target, ProblemWith(file, target, taken)));
                taken.Add(target);
            }
        }

        return planned;
    }

    /// <summary>
    /// Applique les renommages possibles ; renvoie le nombre de fichiers vidéo effectivement renommés. Pour
    /// chacun : la vidéo, puis ses fichiers annexes, puis la base. Si l'un échoue, les déplacements déjà faits
    /// pour ce fichier sont défaits dans l'ordre inverse et la base n'est pas touchée.
    /// </summary>
    public int Apply(IEnumerable<PlannedRename> planned, out IReadOnlyList<string> problems)
    {
        ArgumentNullException.ThrowIfNull(planned);
        var failures = new List<string>();
        var done = 0;
        foreach (var rename in planned.Where(p => p.CanRename))
        {
            var moved = new List<(string From, string To)>();
            try
            {
                var sidecars = SidecarsOf(rename.File.FullPath, rename.NewPath);
                Move(rename.File.FullPath, rename.NewPath, moved);
                foreach (var (from, to) in sidecars)
                {
                    Move(from, to, moved);
                }

                files.SetPath(rename.File.Id, rename.NewPath);
                done++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
            {
                var undone = Undo(moved);
                failures.Add(undone
                    ? Tr.F("{0} : {1} (rien n'a été renommé pour ce fichier)", rename.OldName, ex.Message)
                    : Tr.F("{0} : {1} (le retour en arrière a échoué : vérifiez le dossier {2})", rename.OldName, ex.Message, Path.GetDirectoryName(rename.File.FullPath) ?? string.Empty));
            }
        }

        problems = failures;
        return done;
    }

    /// <summary>
    /// Fichiers annexes d'une vidéo et leur nouveau nom : même radical suivi d'un point (« Film.nfo »,
    /// « Film.fr.srt ») ou d'un suffixe d'image Kodi (« Film-poster.jpg »), avec une extension de fiche, de
    /// sous-titres ou d'image. Une cible déjà prise laisse le fichier annexe à sa place, comme avant.
    /// </summary>
    private static List<(string From, string To)> SidecarsOf(string video, string newVideo)
    {
        var directory = Path.GetDirectoryName(video) ?? string.Empty;
        var stem = Path.GetFileNameWithoutExtension(video);
        var newStem = Path.GetFileNameWithoutExtension(newVideo);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var result = new List<(string, string)>();
        if (!Directory.Exists(directory))
        {
            return result;
        }

        foreach (var file in Directory.EnumerateFiles(directory, stem + "*"))
        {
            var name = Path.GetFileName(file);
            if (string.Equals(file, video, comparison) || !SidecarExtensions.Contains(Path.GetExtension(name)) || !name.StartsWith(stem, comparison))
            {
                continue;
            }

            var rest = name[stem.Length..];
            var sidecar = rest.StartsWith('.') || ArtSuffixes.Any(s => rest.StartsWith(s + ".", StringComparison.OrdinalIgnoreCase));
            var target = Path.Combine(Path.GetDirectoryName(newVideo) ?? directory, newStem + rest);
            if (sidecar && !string.Equals(file, target, StringComparison.Ordinal) && (!File.Exists(target) || SameFile(file, target)))
            {
                result.Add((file, target));
            }
        }

        return result;
    }

    /// <summary>Déplace en notant le mouvement ; un changement de casse seule passe par un nom provisoire.</summary>
    private static void Move(string from, string to, List<(string From, string To)> moved)
    {
        if (SameFile(from, to))
        {
            var temporary = to + ".renommage";
            File.Move(from, temporary);
            moved.Add((from, temporary));
            File.Move(temporary, to);
            moved[^1] = (from, to);
        }
        else
        {
            File.Move(from, to);
            moved.Add((from, to));
        }
    }

    /// <summary>Défait les déplacements, du dernier au premier ; faux si l'un d'eux n'a pas pu l'être.</summary>
    private static bool Undo(List<(string From, string To)> moved)
    {
        var ok = true;
        for (var i = moved.Count - 1; i >= 0; i--)
        {
            try
            {
                File.Move(moved[i].To, moved[i].From);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ok = false;
            }
        }

        return ok;
    }

    /// <summary>
    /// Deux chemins qui ne diffèrent que par la casse désignent-ils le même fichier ? Toujours sous Windows ; sous macOS
    /// (APFS et HFS+ le sont d'ordinaire) comme sous Linux, cela dépend du disque : on le lui demande.
    /// </summary>
    private static bool SameFile(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.Ordinal) || !string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (OperatingSystem.IsWindows())
        {
            return true;
        }

        // Disque sensible à la casse : b n'existe pas, ou c'est un autre fichier qui porte exactement ce nom.
        if (!File.Exists(b) || Path.GetDirectoryName(b) is not { Length: > 0 } folder)
        {
            return false;
        }

        var name = Path.GetFileName(b);
        try
        {
            return !Directory.EnumerateFileSystemEntries(folder).Any(entry => string.Equals(Path.GetFileName(entry), name, StringComparison.Ordinal));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>« Titre (Année) », débarrassé de ce qu'un système de fichiers refuse.</summary>
    public static string NameOf(TitleDetail detail)
    {
        ArgumentNullException.ThrowIfNull(detail);
        var name = detail.Year is { } year
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{detail.Title} ({year})")
            : detail.Title;
        foreach (var c in Forbidden)
        {
            name = name.Replace(c, ' ');
        }

        // Un nom ne se termine pas par un point ni par une espace : Windows le refuse.
        return string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.');
    }

    private static string? ProblemWith(MediaFileEntry file, string target, HashSet<string> taken)
    {
        // Seule la casse change (« heat (1995).mkv ») : c'est un vrai renommage, fait par un nom provisoire.
        if (string.Equals(file.FullPath, target, StringComparison.Ordinal))
        {
            return Tr.T("déjà au bon nom");
        }

        if (!File.Exists(file.FullPath))
        {
            return Tr.T("fichier introuvable");
        }

        if (Path.GetFileNameWithoutExtension(target).Length == 0)
        {
            return Tr.T("le titre ne donne aucun nom de fichier");
        }

        return (File.Exists(target) && !SameFile(file.FullPath, target)) || taken.Contains(target) ? Tr.T("un fichier porte déjà ce nom") : null;
    }
}
