using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Cinedex.Data;

namespace Cinedex.App.Services;

/// <summary>Fréquence des sauvegardes automatiques.</summary>
public enum BackupSchedule
{
    None,
    AtStartup,
    Daily,
    Weekly,
    Monthly,
}

/// <summary>Réglages des sauvegardes (dumps) du catalogue : contenu, dossier, planification, nombre gardé.</summary>
public sealed record BackupSettings
{
    public const string FolderKey = "backup.folder";
    public const string DatabaseKey = "backup.includeDatabase";
    public const string ImagesKey = "backup.includeImages";
    public const string PreferencesKey = "backup.includePreferences";
    public const string ScheduleKey = "backup.schedule";
    public const string KeepKey = "backup.keep";
    public const string LastRunKey = "backup.lastRun";

    /// <summary>Dossier des sauvegardes ; vide : sous-dossier « dumps » des sauvegardes de Cinedex.</summary>
    public string? Folder { get; init; }

    /// <summary>Base seule : fiches, notes, prêts, fichiers, réglages du catalogue.</summary>
    public bool IncludeDatabase { get; init; } = true;

    /// <summary>Images : affiches, fonds, photos des acteurs, décors des collections.</summary>
    public bool IncludeImages { get; init; } = true;

    /// <summary>Préférences communes (apparence, langue, fenêtre, journal).</summary>
    public bool IncludePreferences { get; init; } = true;

    public BackupSchedule Schedule { get; init; } = BackupSchedule.None;

    /// <summary>Nombre de sauvegardes gardées dans le dossier ; les plus anciennes sont effacées (0 : toutes gardées).</summary>
    public int Keep { get; init; } = 10;

    public DateTime? LastRunUtc { get; init; }

    public static BackupSettings Load(SettingsStore settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new BackupSettings
        {
            Folder = settings.Get(FolderKey) is { Length: > 0 } folder ? folder : null,
            IncludeDatabase = settings.Get(DatabaseKey) != "false",
            IncludeImages = settings.Get(ImagesKey) != "false",
            IncludePreferences = settings.Get(PreferencesKey) != "false",
            Schedule = Enum.TryParse<BackupSchedule>(settings.Get(ScheduleKey), out var schedule) ? schedule : BackupSchedule.None,
            Keep = int.TryParse(settings.Get(KeepKey), NumberStyles.None, CultureInfo.InvariantCulture, out var keep) ? Math.Clamp(keep, 0, 999) : 10,
            LastRunUtc = DateTime.TryParse(settings.Get(LastRunKey), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var last) ? last : null,
        };
    }

    public void Save(SettingsStore settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Set(FolderKey, Folder ?? string.Empty);
        settings.Set(DatabaseKey, ScanSettings.Flag(IncludeDatabase));
        settings.Set(ImagesKey, ScanSettings.Flag(IncludeImages));
        settings.Set(PreferencesKey, ScanSettings.Flag(IncludePreferences));
        settings.Set(ScheduleKey, Schedule.ToString());
        settings.Set(KeepKey, Math.Clamp(Keep, 0, 999).ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Une sauvegarde automatique est-elle due (au démarrage, ou selon l'ancienneté de la dernière) ?</summary>
    public bool IsDue(DateTime nowUtc, bool atStartup) => Schedule switch
    {
        BackupSchedule.AtStartup => atStartup,
        BackupSchedule.Daily => LastRunUtc is not { } d || nowUtc - d >= TimeSpan.FromDays(1),
        BackupSchedule.Weekly => LastRunUtc is not { } w || nowUtc - w >= TimeSpan.FromDays(7),
        BackupSchedule.Monthly => LastRunUtc is not { } m || nowUtc - m >= TimeSpan.FromDays(30),
        _ => false,
    } && (IncludeDatabase || IncludeImages || IncludePreferences);
}

/// <summary>Une sauvegarde présente dans le dossier : fichier, date, taille et contenu.</summary>
public sealed record DumpInfo(string Path, DateTime CreatedUtc, long SizeBytes, bool HasDatabase, bool HasImages, bool HasPreferences, int? Titles)
{
    public string FileName => System.IO.Path.GetFileName(Path);
}

/// <summary>
/// Sauvegardes complètes (dumps) du catalogue ouvert : une archive .zip qui contient, au choix, la base
/// (copie cohérente par l'API de sauvegarde de SQLite), les images et les préférences communes, avec un
/// manifeste. Création à la demande ou planifiée, rotation des anciennes, restauration.
/// </summary>
public sealed partial class BackupService(MaintenanceRepository maintenance, SettingsStore settings, string catalog, string dataRoot, string backupsDirectory, string imagesDirectory)
{
    private const string Manifest = "manifest.json";
    private const string DatabaseEntry = "database/cinedex.db";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public string Catalog => catalog;

    public string DefaultFolder => Path.Combine(backupsDirectory, "dumps");

    public BackupSettings LoadSettings() => BackupSettings.Load(settings);

    public void SaveSettings(BackupSettings value)
    {
        ArgumentNullException.ThrowIfNull(value);
        value.Save(settings);
    }

    public string FolderOf(BackupSettings value) => value?.Folder is { Length: > 0 } folder ? folder : DefaultFolder;

    /// <summary>Crée une sauvegarde selon les réglages donnés ; renvoie le chemin de l'archive.</summary>
    public string CreateDump(BackupSettings options, IProgress<string>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!options.IncludeDatabase && !options.IncludeImages && !options.IncludePreferences)
        {
            throw new InvalidOperationException(Cinedex.Core.Localization.Tr.T("Choisissez au moins un contenu à sauvegarder."));
        }

        var folder = FolderOf(options);
        Directory.CreateDirectory(folder);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var target = Path.Combine(folder, $"cinedex-{Safe(catalog)}-{stamp}.zip");
        var temp = target + ".tmp";
        var work = Path.Combine(Path.GetTempPath(), "cinedex-dump-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                if (options.IncludeDatabase)
                {
                    progress?.Report(Cinedex.Core.Localization.Tr.T("Copie de la base…"));
                    var copy = maintenance.Backup(work, "dump");
                    zip.CreateEntryFromFile(copy, DatabaseEntry, CompressionLevel.Optimal);
                }

                var images = 0;
                if (options.IncludeImages && Directory.Exists(imagesDirectory))
                {
                    progress?.Report(Cinedex.Core.Localization.Tr.T("Copie des images…"));
                    foreach (var file in Directory.EnumerateFiles(imagesDirectory, "*", SearchOption.AllDirectories))
                    {
                        var relative = Path.GetRelativePath(imagesDirectory, file).Replace('\\', '/');
                        // Images déjà compressées (JPEG, PNG, WebP) : stockées telles quelles, bien plus vite.
                        zip.CreateEntryFromFile(file, "images/" + relative, CompressionLevel.NoCompression);
                        images++;
                    }
                }

                if (options.IncludePreferences && Directory.Exists(dataRoot))
                {
                    foreach (var file in Directory.EnumerateFiles(dataRoot, "*.json", SearchOption.TopDirectoryOnly))
                    {
                        zip.CreateEntryFromFile(file, "preferences/" + Path.GetFileName(file), CompressionLevel.Optimal);
                    }
                }

                var info = maintenance.Info();
                var manifest = new DumpManifest(
                    typeof(BackupService).Assembly.GetName().Version?.ToString() ?? "?",
                    catalog,
                    DateTime.UtcNow,
                    options.IncludeDatabase,
                    options.IncludeImages,
                    options.IncludePreferences,
                    info.Titles,
                    images);
                using var stream = zip.CreateEntry(Manifest).Open();
                JsonSerializer.Serialize(stream, manifest, Json);
            }

            File.Move(temp, target, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }

            if (Directory.Exists(work))
            {
                Directory.Delete(work, recursive: true);
            }
        }

        settings.Set(BackupSettings.LastRunKey, DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        Prune(folder, options.Keep);
        return target;
    }

    /// <summary>Sauvegardes du catalogue présentes dans le dossier, de la plus récente à la plus ancienne.</summary>
    public IReadOnlyList<DumpInfo> List(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        return [.. DumpsOf(folder, catalog)
            .Select(Describe)
            .OfType<DumpInfo>()
            .OrderByDescending(d => d.CreatedUtc)];
    }

    /// <summary>Lit le manifeste d'une sauvegarde ; null si ce n'est pas une sauvegarde Cinedex lisible.</summary>
    public static DumpInfo? Describe(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var manifest = zip.GetEntry(Manifest) is { } entry
                ? JsonSerializer.Deserialize<DumpManifest>(entry.Open())
                : null;
            return new DumpInfo(
                path,
                manifest?.CreatedUtc ?? File.GetLastWriteTimeUtc(path),
                new FileInfo(path).Length,
                zip.GetEntry(DatabaseEntry) is not null,
                zip.Entries.Any(e => e.FullName.StartsWith("images/", StringComparison.Ordinal)),
                zip.Entries.Any(e => e.FullName.StartsWith("preferences/", StringComparison.Ordinal)),
                manifest?.Titles);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Lance la sauvegarde planifiée si elle est due ; renvoie son chemin, ou null.</summary>
    public string? RunIfDue(bool atStartup)
    {
        var options = LoadSettings();
        return options.IsDue(DateTime.UtcNow, atStartup) ? CreateDump(options) : null;
    }

    /// <summary>Plafond d'entrées d'une sauvegarde : une archive qui en annonce davantage n'est pas une sauvegarde Cinedex.</summary>
    internal const int MaxEntries = 2_000_000;

    /// <summary>Marge laissée libre sur le disque du catalogue pendant une restauration.</summary>
    internal const long FreeSpaceMargin = 64L * 1024 * 1024;

    /// <summary>
    /// Restaure une sauvegarde dans le catalogue (fermé). Rien n'est touché tant que l'archive n'est pas vérifiée :
    /// nombre d'entrées, taille décompressée comparée à la place libre, puis la base extraite à côté est contrôlée
    /// (SQLite lisible, intégrité, schéma connu de cette version, voir <see cref="CatalogDatabase.ProblemWith"/>).
    /// Ensuite seulement la base en place est copiée en sécurité puis remplacée d'un seul déplacement ; ses fichiers
    /// -wal et -shm sont mis de côté et remis si ce déplacement échoue. Les images de la sauvegarde sont ajoutées à
    /// celles du catalogue (rangées par empreinte, elles ne se remplacent jamais à tort). Les préférences communes
    /// ne sont pas touchées. Une archive refusée lève <see cref="InvalidDataException"/> avec la raison.
    /// </summary>
    public static string? Restore(string dumpPath, string databasePath, string imagesDir, string safetyDirectory)
    {
        using var zip = ZipFile.OpenRead(dumpPath);
        var root = Path.GetFullPath(imagesDir) + Path.DirectorySeparatorChar;
        var images = zip.Entries
            .Where(e => e.FullName.StartsWith("images/", StringComparison.Ordinal) && e.Name.Length > 0)
            .Select(e => (Entry: e, Target: Path.GetFullPath(Path.Combine(imagesDir, e.FullName["images/".Length..]))))
            .Where(i => i.Target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) // Chemin hors du dossier des images : ignoré.
            .ToList();
        var database = zip.GetEntry(DatabaseEntry);
        CheckSize(zip, database, images.Where(i => !File.Exists(i.Target)).Sum(i => i.Entry.Length), databasePath);

        string? safety = null;
        if (database is not null)
        {
            var temp = databasePath + ".restore";
            try
            {
                database.ExtractToFile(temp, overwrite: true);
                if (CatalogDatabase.ProblemWith(temp) is { } problem)
                {
                    throw new InvalidDataException(Cinedex.Core.Localization.Tr.F("La sauvegarde ne contient pas une base utilisable : {0}. Le catalogue n'a pas été modifié.", problem));
                }

                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); // La vérification ne doit plus tenir le fichier.
                Directory.CreateDirectory(safetyDirectory);
                safety = Path.Combine(safetyDirectory, $"{Path.GetFileNameWithoutExtension(databasePath)}-{DateTime.UtcNow:yyyyMMdd-HHmmss}-avant-restauration.db");
                if (File.Exists(databasePath))
                {
                    File.Copy(databasePath, safety, overwrite: true);
                }
                else
                {
                    safety = null;
                }

                Replace(temp, databasePath);
            }
            finally
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }
            }
        }

        foreach (var (entry, target) in images)
        {
            if (!File.Exists(target))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target);
            }
        }

        return safety;
    }

    /// <summary>
    /// Refuse une archive démesurée avant toute écriture : trop d'entrées, ou plus de données à écrire (base et
    /// images absentes) que la place libre du disque du catalogue, la copie de sécurité comprise.
    /// </summary>
    private static void CheckSize(ZipArchive zip, ZipArchiveEntry? database, long newImages, string databasePath)
    {
        if (zip.Entries.Count > MaxEntries)
        {
            throw new InvalidDataException(Cinedex.Core.Localization.Tr.F("Cette archive contient {0} éléments : ce n'est pas une sauvegarde Cinedex. Le catalogue n'a pas été modifié.", zip.Entries.Count));
        }

        var current = File.Exists(databasePath) ? new FileInfo(databasePath).Length : 0;
        var needed = (database?.Length ?? 0) + (database is null ? 0 : current) + newImages + FreeSpaceMargin;
        if (FreeSpace(databasePath) is { } free && needed > free)
        {
            throw new InvalidDataException(Cinedex.Core.Localization.Tr.F(
                "Place insuffisante pour restaurer cette sauvegarde : {0} Mo nécessaires, {1} Mo libres. Le catalogue n'a pas été modifié.",
                needed / (1024 * 1024),
                free / (1024 * 1024)));
        }
    }

    private static long? FreeSpace(string path)
    {
        try
        {
            return Path.GetPathRoot(Path.GetFullPath(path)) is { Length: > 0 } drive ? new DriveInfo(drive).AvailableFreeSpace : null;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null; // Lecteur réseau ou chemin que DriveInfo ne sait pas décrire : la vérification est sautée.
        }
    }

    /// <summary>
    /// Remplace la base par la nouvelle en un déplacement. Les fichiers -wal et -shm de l'ancienne ne vont pas avec la
    /// nouvelle : ils sont mis de côté, effacés après le succès, remis en place si le déplacement échoue.
    /// </summary>
    private static void Replace(string source, string databasePath)
    {
        var aside = new List<(string From, string To)>();
        try
        {
            foreach (var suffix in new[] { "-wal", "-shm" })
            {
                if (File.Exists(databasePath + suffix))
                {
                    var to = databasePath + suffix + ".avant-restauration";
                    File.Move(databasePath + suffix, to, overwrite: true);
                    aside.Add((databasePath + suffix, to));
                }
            }

            File.Move(source, databasePath, overwrite: true);
        }
        catch
        {
            foreach (var (from, to) in aside)
            {
                if (File.Exists(to))
                {
                    File.Move(to, from, overwrite: true);
                }
            }

            throw;
        }

        foreach (var (_, to) in aside)
        {
            File.Delete(to);
        }
    }

    /// <summary>Garde les <paramref name="keep"/> sauvegardes les plus récentes du catalogue (0 : toutes).</summary>
    private void Prune(string folder, int keep)
    {
        if (keep <= 0)
        {
            return;
        }

        foreach (var old in DumpsOf(folder, catalog).OrderByDescending(f => f, StringComparer.Ordinal).Skip(keep))
        {
            File.Delete(old);
        }
    }

    /// <summary>
    /// Sauvegardes d'un catalogue dans un dossier : <c>cinedex-{nom}-{aaaammjj-hhmmss}[-n].zip</c>, et rien d'autre. Le
    /// nom exact compte : les sauvegardes de « Films » ne sont pas celles de « Films-2024 ».
    /// </summary>
    public static IEnumerable<string> DumpsOf(string folder, string catalog)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var prefix = $"cinedex-{Safe(catalog)}-";
        return Directory.EnumerateFiles(folder, prefix + "*.zip")
            .Where(f => Path.GetFileName(f) is var name
                && name.StartsWith(prefix, StringComparison.Ordinal)
                && DumpStamp().IsMatch(name[prefix.Length..]));
    }

    /// <summary>
    /// Renomme les sauvegardes d'un catalogue qui change de nom, pour qu'elles restent dans sa liste de
    /// restauration et dans sa rotation. Une sauvegarde dont le nouveau nom est déjà pris est laissée telle
    /// quelle. Renvoie le nombre de sauvegardes renommées.
    /// </summary>
    public static int RenameDumps(string folder, string oldCatalog, string newCatalog)
    {
        var oldPrefix = $"cinedex-{Safe(oldCatalog)}-";
        var newPrefix = $"cinedex-{Safe(newCatalog)}-";
        if (oldPrefix == newPrefix)
        {
            return 0;
        }

        var renamed = 0;
        foreach (var dump in DumpsOf(folder, oldCatalog).ToList())
        {
            var target = Path.Combine(folder, newPrefix + Path.GetFileName(dump)[oldPrefix.Length..]);
            if (File.Exists(target) && !string.Equals(target, dump, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            File.Move(dump, target);
            renamed++;
        }

        return renamed;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^\d{8}-\d{6}(-\d+)?\.zip$", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex DumpStamp();

    private static string Safe(string name) => string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == ' ' ? '_' : c));

    private sealed record DumpManifest(string Version, string Catalog, DateTime CreatedUtc, bool Database, bool Images, bool Preferences, int Titles, int ImageFiles);
}
