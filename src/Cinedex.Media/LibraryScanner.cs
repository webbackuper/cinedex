using Cinedex.Core.Localization;

namespace Cinedex.Media;

public sealed record ScanOptions
{
    public bool Recursive { get; init; } = true;

    /// <summary>Extensions des fichiers vidéo retenus (avec le point), modifiables dans les réglages.</summary>
    public IReadOnlySet<string> VideoExtensions { get; init; } = FileNameParser.VideoExtensions;

    /// <summary>Fichiers ignorés s'ils contiennent l'un de ces mots (bandes-annonces, échantillons...).</summary>
    public IReadOnlyList<string> IgnoreKeywords { get; init; } = ["sample", "trailer", "-ts.", "featurette"];

    /// <summary>Termes retirés des titres (liste complète, modifiable dans les réglages).</summary>
    public IReadOnlyList<string> NoiseWords { get; init; } = FileNameParser.DefaultNoiseWords;

    /// <summary>Ignorer le contenu entre ( ), [ ] et { } dans les noms (l'année y est lue avant).</summary>
    public bool IgnoreBracketed { get; init; } = true;

    /// <summary>Taille minimale d'un fichier vidéo retenu (les petits fichiers sont souvent des extraits).</summary>
    public long MinimumBytes { get; init; } = 20L * 1024 * 1024;

    public int MaxFiles { get; init; } = 50_000;

    /// <summary>Lire le fichier .nfo placé à côté de la vidéo (titre, année, identifiants TMDb et IMDb), s'il existe.</summary>
    public bool ReadNfo { get; init; } = true;
}

/// <summary>Fichier vidéo trouvé, avec ce qu'on en déduit localement (nom, .nfo, jaquette).</summary>
public sealed record ScanCandidate(
    string FullPath,
    long SizeBytes,
    ParsedName Parsed,
    NfoInfo? Nfo,
    string? LocalCoverPath)
{
    public string BestTitle => Nfo?.Title ?? Parsed.Title;

    public int? BestYear => Nfo?.Year ?? Parsed.Year;

    public string? ImdbId => Nfo?.ImdbId ?? Parsed.ImdbId;
}

/// <summary>
/// Parcourt un dossier à la recherche de fichiers vidéo. Ne suit pas les liens symboliques ni les points
/// de jonction (boucles, sorties de l'arborescence), ignore les dossiers système et cachés, et tolère les
/// dossiers illisibles. Les structures DVD/Blu-ray (VIDEO_TS, BDMV) donnent un seul candidat par disque.
/// </summary>
public static class LibraryScanner
{
    private static readonly string[] CoverNames = ["folder.jpg", "cover.jpg", "poster.jpg"];

    public static IReadOnlyList<ScanCandidate> Scan(string root, ScanOptions? options = null, ISet<string>? knownPaths = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        options ??= new ScanOptions();
        var rootDir = new DirectoryInfo(Path.GetFullPath(root));
        if (!rootDir.Exists)
        {
            throw new DirectoryNotFoundException(Tr.F("Dossier introuvable : {0}", root));
        }

        var enumeration = new EnumerationOptions
        {
            RecurseSubdirectories = false,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
        };

        var results = new List<ScanCandidate>();
        var pending = new Stack<DirectoryInfo>();
        pending.Push(rootDir);
        while (pending.Count > 0 && results.Count < options.MaxFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var dir = pending.Pop();

            if (DiscStructure(dir) is { } disc)
            {
                AddCandidate(results, disc, dir.Name, options, knownPaths);
                continue;
            }

            foreach (var file in dir.EnumerateFiles("*", enumeration))
            {
                if (FileNameParser.IsVideo(file.Name, options.VideoExtensions) && !Ignored(file.Name, options) && file.Length >= options.MinimumBytes)
                {
                    AddCandidate(results, file, null, options, knownPaths);
                }
            }

            if (options.Recursive)
            {
                foreach (var sub in dir.EnumerateDirectories("*", enumeration).OrderByDescending(d => d.Name, StringComparer.OrdinalIgnoreCase))
                {
                    pending.Push(sub);
                }
            }
        }

        return results.OrderBy(r => r.FullPath, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Candidats à partir de fichiers choisis un par un (ou d'éléments déposés : un dossier déposé est scanné).
    /// Mêmes règles que le scan (nom, .nfo, jaquette locale, fichiers déjà connus ignorés), sans taille minimale :
    /// un fichier choisi explicitement est toujours proposé, à condition d'être une vidéo.
    /// </summary>
    public static IReadOnlyList<ScanCandidate> FromPaths(IEnumerable<string> paths, ScanOptions? options = null, ISet<string>? knownPaths = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        options ??= new ScanOptions();
        var results = new List<ScanCandidate>();
        foreach (var path in paths.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Directory.Exists(path))
            {
                results.AddRange(Scan(path, options, knownPaths, cancellationToken));
            }
            else if (File.Exists(path) && FileNameParser.IsVideo(path, options.VideoExtensions))
            {
                AddCandidate(results, new FileInfo(path), null, options, knownPaths);
            }
        }

        return results
            .GroupBy(r => r.FullPath, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(r => r.FullPath, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void AddCandidate(List<ScanCandidate> results, FileInfo file, string? nameOverride, ScanOptions options, ISet<string>? knownPaths)
    {
        if (knownPaths?.Contains(file.FullName) == true)
        {
            return;
        }

        var parsed = FileNameParser.Parse(nameOverride is null ? file.Name : nameOverride + ".iso", options.NoiseWords, options.IgnoreBracketed);

        // Le dossier porte souvent l'année que le fichier n'a pas (« Heat (1995)/Heat.mkv »), ou le titre
        // entier quand le fichier ne dit rien (« Heat (1995)/movie.mkv »). On ne s'en sert que dans ces deux
        // cas : sans quoi un dossier daté comme « Films 2024 » rebaptisait tous les films qu'il contient.
        if (nameOverride is null && parsed.Year is null && file.Directory is { } parent && parent.Name.Length > 3)
        {
            var fromFolder = FileNameParser.Parse(parent.Name + ".mkv", options.NoiseWords, options.IgnoreBracketed);
            if (fromFolder.Year is not null && (Vague(parsed.Title) || SameFilm(parsed.Title, fromFolder.Title)))
            {
                parsed = parsed with { Title = fromFolder.Title, Year = fromFolder.Year };
            }
        }

        var nfoPath = options.ReadNfo ? NfoReader.FindFor(file.FullName) : null;
        var cover = Path.Combine(file.DirectoryName!, Path.GetFileNameWithoutExtension(file.Name) + ".jpg");
        var localCover = File.Exists(cover)
            ? cover
            : CoverNames.Select(n => Path.Combine(file.DirectoryName!, n)).FirstOrDefault(File.Exists);
        results.Add(new ScanCandidate(file.FullName, file.Length, parsed, nfoPath is null ? null : NfoReader.Read(nfoPath), localCover));
    }

    /// <summary>
    /// Un nom de fichier qui ne nomme pas le film : « movie.mkv », « film », « VTS_01_1.VOB », un numéro seul.
    /// Ce sont les cas où le dossier en dit plus que le fichier.
    /// </summary>
    private static bool Vague(string title)
    {
        var compact = Compact(title);
        return VagueNames.Contains(compact)
            // Pistes d'un DVD (VTS_01_1.VOB) ou d'un Blu-ray (00001.m2ts) : un numéro, pas un titre.
            || compact.StartsWith("vts", StringComparison.Ordinal)
            || !compact.Any(char.IsLetter);
    }

    /// <summary>Noms comparés sous forme compacte : ni espace, ni ponctuation, ni casse.</summary>
    private static readonly HashSet<string> VagueNames = new(StringComparer.Ordinal)
    {
        "movie", "movies", "film", "video", "videos", "main", "maintitle", "title", "fichier", "full", "complete",
        "disc", "disk", "dvd", "bluray", "index", "playlist", "untitled", "sanstitre", "videots",
    };

    /// <summary>
    /// Le dossier et le fichier parlent-ils du même film ? L'un porte le titre de l'autre, aux mots de bruit
    /// près : « Heat (1995)/Heat.mkv », mais pas « Films 2024/Heat.mkv ».
    /// </summary>
    private static bool SameFilm(string fileTitle, string folderTitle)
    {
        var a = Compact(fileTitle);
        var b = Compact(folderTitle);
        return a.Length > 0 && b.Length > 0 && (a.Contains(b, StringComparison.Ordinal) || b.Contains(a, StringComparison.Ordinal));
    }

    private static string Compact(string text) =>
        string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    private static FileInfo? DiscStructure(DirectoryInfo dir)
    {
        var videoTs = Path.Combine(dir.FullName, "VIDEO_TS", "VIDEO_TS.IFO");
        if (File.Exists(videoTs))
        {
            return new FileInfo(videoTs);
        }

        var bdmv = Path.Combine(dir.FullName, "BDMV", "index.bdmv");
        return File.Exists(bdmv) ? new FileInfo(bdmv) : null;
    }

    internal static bool Ignored(string name, ScanOptions options) =>
        options.IgnoreKeywords.Any(k => name.Contains(k, StringComparison.OrdinalIgnoreCase));
}
