using System.Runtime.InteropServices;
using System.Text;
using Cinedex.Core;
using Cinedex.Core.Localization;
using Cinedex.Data;
using Microsoft.Data.Sqlite;

namespace Cinedex.App.Services;

/// <summary>Un titre dont un fichier n'est pas sur le disque du coffret.</summary>
public sealed record GiftOffDiskTitle(long TitleId, string Title, string Path);

/// <summary>
/// Ce que l'export vérifie avant d'écrire quoi que ce soit : les titres hors du disque, la place nécessaire
/// (arrondie à la taille d'unité d'allocation du volume) et la place libre, un coffret déjà présent.
/// </summary>
public sealed record GiftPlan(
    string TargetRoot,
    string Name,
    int TitleCount,
    IReadOnlyList<GiftOffDiskTitle> OffDisk,
    long RequiredBytes,
    long FreeBytes,
    long ClusterBytes,
    bool Replaces,
    bool HasPlayer,
    string? Problem)
{
    /// <summary>La place libre (plus celle du coffret remplacé) suffit.</summary>
    public bool HasRoom => RequiredBytes <= FreeBytes;

    /// <summary>Un dossier « Cinedex » qui n'est pas un coffret, un exécutable introuvable… : l'export est impossible.</summary>
    public bool CanExport => Problem is null && HasRoom;
}

/// <summary>Bilan d'un export.</summary>
public sealed record GiftResult(string TargetRoot, int Titles, int Files, int Images, long Bytes);

/// <summary>
/// Exporte le catalogue ouvert vers un « coffret » : un disque (USB, en général) qui porte déjà les films, et
/// sur lequel on ajoute <c>Cinedex.exe</c> en mode coffret, une copie nettoyée du catalogue aux chemins
/// relatifs, VLC, <c>Catalogue.html</c> et un <c>LISEZ-MOI.txt</c>. Les films ne sont jamais copiés ni
/// touchés : ils sont déjà sur le disque.
/// <para>
/// La base d'origine n'est pas modifiée, son schéma non plus : les chemins relatifs n'existent que dans la
/// copie. Les données personnelles (prêts, visionnages, notes, favoris, commentaires, prix, réglages, dossiers
/// surveillés) sont retirées de la copie.
/// </para>
/// </summary>
public sealed partial class GiftExportService
{
    public const string PageFileName = "Catalogue.html";
    public const string ReadMeFileName = "LISEZ-MOI.txt";
    public const string ExecutableFileName = "Cinedex.exe";
    public const string PlayerFolderName = "VLC";

    /// <summary>VLC est lancé en plein écran depuis un coffret.</summary>
    public const string PlayerArguments = "--fullscreen --play-and-exit %FILEPATH%";

    private readonly TitleRepository _titles;
    private readonly MediaFileRepository _files;
    private readonly CatalogDatabase _source;
    private readonly string _imagesDirectory;
    private readonly PeopleRepository? _people;

    public GiftExportService(TitleRepository titles, MediaFileRepository files, CatalogDatabase source, string imagesDirectory, PeopleRepository? people = null)
    {
        ArgumentNullException.ThrowIfNull(titles);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(imagesDirectory);
        _titles = titles;
        _files = files;
        _source = source;
        _imagesDirectory = imagesDirectory;
        _people = people;
    }

    /// <summary>Dossier, sous celui de l'application, où l'installation range l'exécutable « fichier unique » du coffret.</summary>
    public const string GiftExecutableFolder = "gift";

    /// <summary>L'exécutable autonome (un seul fichier) à copier sur le disque ; voir <see cref="ResolveExecutable"/>.</summary>
    public string? ExecutablePath { get; init; } = ResolveExecutable(Environment.ProcessPath, AppContext.BaseDirectory);

    /// <summary>
    /// L'exécutable à copier : celui qui tourne s'il est d'un seul fichier (version portable) ; sinon celui que
    /// l'installation range dans tools\gift (Cinedex installé est publié en dossier, avec ses bibliothèques à
    /// côté, et ne pourrait pas tourner seul à la racine d'un disque). Nul si aucun ne convient.
    /// </summary>
    public static string? ResolveExecutable(string? processPath, string baseDirectory)
    {
        if (processPath is not null && File.Exists(processPath) && IsSelfContained(processPath))
        {
            return processPath;
        }

        var bundled = Path.Combine(baseDirectory, "tools", GiftExecutableFolder, ExecutableFileName);
        return File.Exists(bundled) ? bundled : null;
    }

    /// <summary>Le VLC livré avec cette version (récupéré au build, comme MediaInfo).</summary>
    public string PlayerDirectory { get; init; } = Path.Combine(AppContext.BaseDirectory, "tools", PlayerFolderName);

    /// <summary>Place libre et taille d'unité d'allocation d'un volume ; remplaçable pour les tests.</summary>
    public Func<string, (long Free, long Cluster)> DiskInfo { get; init; } = ReadDiskInfo;

    /// <summary>Dossier des données du coffret, à côté de l'exécutable.</summary>
    public static string DataRoot(string targetRoot) => Path.Combine(targetRoot, AppPaths.GiftFolderName);

    /// <summary>Dossier où le nouveau coffret est préparé, à côté de l'ancien, avant la bascule.</summary>
    public static string StagingRoot(string targetRoot) => Path.Combine(targetRoot, AppPaths.GiftFolderName + ".nouveau");

    /// <summary>Place de l'ancien coffret pendant la bascule ; effacé une fois le nouveau en place.</summary>
    public static string PreviousRoot(string targetRoot) => Path.Combine(targetRoot, AppPaths.GiftFolderName + ".ancien");

    /// <summary>Marqueur du dossier de préparation : seul un dossier qui le porte est effacé par un nouvel export.</summary>
    public const string StagingMarker = "export-en-cours.flag";

    /// <summary>Vérifie tout avant d'écrire : rien n'est modifié ici.</summary>
    public GiftPlan Plan(string targetRoot, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetRoot);
        var root = WithSeparator(Path.GetFullPath(targetRoot));
        var titleNames = _titles.Query(new Core.Titles.TitleQuery()).ToDictionary(t => t.Id, t => t.Title);
        var offDisk = _files.AllFiles()
            .Where(f => titleNames.ContainsKey(f.TitleId) && !IsUnder(f.FullPath, root))
            .GroupBy(f => f.TitleId)
            .Select(g => new GiftOffDiskTitle(g.Key, titleNames[g.Key], g.First().FullPath))
            .OrderBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var (free, cluster) = DiskInfo(root);
        cluster = Math.Max(cluster, 512);
        var dataRoot = DataRoot(root);
        var replaces = File.Exists(Path.Combine(dataRoot, AppPaths.GiftMarker));
        string? problem = null;
        if (Directory.Exists(dataRoot) && !replaces)
        {
            problem = Tr.F("Le dossier « {0} » existe déjà sur ce disque et n'a pas été créé par un export de coffret : il n'est pas touché. Renommez-le ou choisissez un autre disque.", dataRoot);
        }
        else if ((ForeignFolder(StagingRoot(root), StagingMarker) ?? ForeignFolder(PreviousRoot(root), AppPaths.GiftMarker)) is { } foreign)
        {
            problem = Tr.F("Le dossier « {0} » existe déjà sur ce disque et n'a pas été créé par un export de coffret : il n'est pas touché. Renommez-le ou choisissez un autre disque.", foreign);
        }
        else if (ExecutablePath is not { } exe || !File.Exists(exe) || !IsSelfContained(exe))
        {
            problem = Tr.T("Cette installation de Cinedex ne contient pas l'exécutable à copier sur le disque (tools\\gift\\Cinedex.exe). Mettez Cinedex à jour ou réinstallez-le, ou lancez l'export depuis la version portable (archive Cinedex-…-win-x64.zip de la page des versions).");
        }

        var hasPlayer = File.Exists(Path.Combine(PlayerDirectory, "vlc.exe"));
        var required = 0L;
        long Rounded(long size) => (size + cluster - 1) / cluster * cluster;
        if (ExecutablePath is { } path && File.Exists(path))
        {
            required += Rounded(new FileInfo(path).Length);
        }

        required += SizeOf(hasPlayer ? PlayerDirectory : null, cluster);
        required += SizeOf(_imagesDirectory, cluster);
        required += Rounded(new FileInfo(_source.DatabasePath).Length);
        required += Rounded(64 * 1024 + (titleNames.Count * 4L * 1024)) + Rounded(8 * 1024) + (8 * cluster);

        // Le nouveau coffret est préparé à côté de l'ancien, qui n'est retiré qu'une fois le nouveau complet : les
        // deux coexistent un moment, la place de l'ancien ne compte donc pas. Seule une préparation interrompue,
        // effacée au départ, rend la sienne.
        var reclaimed = SizeOf(Directory.Exists(StagingRoot(root)) && ForeignFolder(StagingRoot(root), StagingMarker) is null ? StagingRoot(root) : null, cluster)
            + RoundedFile(Path.Combine(root, ExecutableFileName + ".nouveau"), cluster);
        return new GiftPlan(root, name, titleNames.Count - offDisk.Count, offDisk, required, free + reclaimed, cluster, replaces, hasPlayer, problem);
    }

    /// <summary>Le dossier s'il existe sans le marqueur attendu (donc pas créé par un export) ; sinon null.</summary>
    private static string? ForeignFolder(string folder, string marker) =>
        Directory.Exists(folder) && !File.Exists(Path.Combine(folder, marker)) ? folder : null;

    /// <summary>
    /// Écrit le coffret. <paramref name="excluded"/> : titres retirés de la copie (ceux hors du disque). Les films
    /// ne sont pas touchés. Le nouveau coffret est d'abord préparé entier dans <see cref="StagingRoot"/>, avec son
    /// exécutable sous un nom provisoire ; jusque-là, un échec ou une annulation n'efface que cette préparation et
    /// l'ancien coffret reste intact. Vient ensuite la bascule : l'ancien dossier est mis de côté, le nouveau prend
    /// sa place, puis l'exécutable ; si elle échoue, l'ancien est remis. L'ancien n'est effacé qu'à la fin.
    /// L'exécutable n'arrive à la racine qu'après le dossier marqué : il ne peut jamais y être seul, et démarrer
    /// alors en mode normal sur l'ordinateur du destinataire.
    /// </summary>
    public GiftResult Export(GiftPlan plan, IReadOnlyCollection<long> excluded, IProgress<string>? progress = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(excluded);
        if (!plan.CanExport)
        {
            throw new InvalidOperationException(plan.Problem ?? Tr.T("Pas assez de place sur le disque."));
        }

        var root = plan.TargetRoot;
        var remaining = plan.OffDisk.Select(t => t.TitleId).Except(excluded).ToList();
        if (remaining.Count > 0)
        {
            throw new InvalidOperationException(Tr.T("Des titres ont des fichiers hors du disque : excluez-les de l'export."));
        }

        var dataRoot = DataRoot(root);
        var staging = StagingRoot(root);
        var stagedExe = Path.Combine(root, ExecutableFileName + ".nouveau");
        RecoverInterruptedSwap(root);

        // Les connexions gardées en réserve sur une copie précédente tiennent ses fichiers ouverts.
        SqliteConnection.ClearAllPools();
        DeleteStaging(staging, stagedExe);
        Directory.CreateDirectory(staging);
        File.WriteAllText(Path.Combine(staging, StagingMarker), plan.Name, new UTF8Encoding(false));
        try
        {
            Prepare(plan, excluded, staging, stagedExe, progress, cancellation);
        }
        catch
        {
            SqliteConnection.ClearAllPools();
            DeleteStaging(staging, stagedExe);
            throw;
        }

        // Bascule : à partir d'ici, l'export ne s'interrompt plus.
        progress?.Report(Tr.T("Mise en place du coffret…"));
        SqliteConnection.ClearAllPools();
        var previous = PreviousRoot(root);
        if (Directory.Exists(dataRoot))
        {
            Directory.Move(dataRoot, previous);
        }

        try
        {
            Directory.Move(staging, dataRoot);
        }
        catch
        {
            if (Directory.Exists(previous) && !Directory.Exists(dataRoot))
            {
                Directory.Move(previous, dataRoot);
            }

            DeleteStaging(staging, stagedExe);
            throw;
        }

        File.Delete(Path.Combine(dataRoot, StagingMarker));
        File.Move(stagedExe, Path.Combine(root, ExecutableFileName), overwrite: true);

        // La page web et le mode d'emploi, une fois le dossier à sa place : la page pointe vers ses images.
        progress?.Report(Tr.T("Écriture de la page du catalogue…"));
        var paths = new AppPaths(dataRoot, isPortable: true, giftName: plan.Name);
        var copy = new CatalogDatabase(paths.CatalogDatabasePath(AppPaths.DefaultCatalogName));
        var relative = RelativePaths(excluded, root);
        var page = GiftCatalogPage.Build(
            plan.Name,
            new TitleRepository(copy),
            _people is null ? null : new PeopleRepository(copy),
            relative,
            new MediaFileRepository(copy),
            new ImageStore(copy, paths.CatalogImagesDirectory(AppPaths.DefaultCatalogName)),
            root);
        File.WriteAllText(Path.Combine(root, PageFileName), page, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(root, ReadMeFileName), ReadMe(plan.Name, plan.HasPlayer), new UTF8Encoding(true));
        var titles = new TitleRepository(copy).Query(new Core.Titles.TitleQuery()).Count;
        SqliteConnection.ClearAllPools();

        if (Directory.Exists(previous))
        {
            progress?.Report(Tr.T("Retrait du coffret précédent…"));
            Directory.Delete(previous, recursive: true);
        }

        var images = Directory.Exists(paths.CatalogImagesDirectory(AppPaths.DefaultCatalogName))
            ? Directory.EnumerateFiles(paths.CatalogImagesDirectory(AppPaths.DefaultCatalogName), "*", SearchOption.AllDirectories).Count()
            : 0;
        return new GiftResult(root, titles, relative.Count, images, SizeOf(dataRoot, 1));
    }

    /// <summary>Prépare le coffret complet dans le dossier provisoire, marqueur compris ; vérifie l'annulation entre les étapes et les fichiers.</summary>
    private void Prepare(GiftPlan plan, IReadOnlyCollection<long> excluded, string staging, string stagedExe, IProgress<string>? progress, CancellationToken cancellation)
    {
        var root = plan.TargetRoot;
        var paths = new AppPaths(staging, isPortable: true, giftName: plan.Name);
        paths.EnsureCreated();
        var databasePath = paths.CatalogDatabasePath(AppPaths.DefaultCatalogName);
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);

        // 1. La base : copie compacte, puis nettoyage. L'original n'est que lu.
        progress?.Report(Tr.T("Copie du catalogue…"));
        using (var connection = _source.Open())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "VACUUM INTO $path;";
            command.Parameters.AddWithValue("$path", databasePath);
            command.ExecuteNonQuery();
        }

        var copy = new CatalogDatabase(databasePath);
        copy.Initialize(paths.BackupsDirectory);
        if (excluded.Count > 0)
        {
            new TitleRepository(copy).Delete([.. excluded]);
        }

        Sanitize(copy, RelativePaths(excluded, root));
        cancellation.ThrowIfCancellationRequested();

        // 2. Les images, telles quelles : leurs chemins dans la base sont relatifs à leur dossier.
        progress?.Report(Tr.T("Copie des affiches et des photos…"));
        CopyDirectory(_imagesDirectory, paths.CatalogImagesDirectory(AppPaths.DefaultCatalogName), cancellation);

        // 3. Le lecteur et l'exécutable, sous son nom provisoire.
        if (plan.HasPlayer)
        {
            progress?.Report(Tr.T("Copie de VLC…"));
            CopyDirectory(PlayerDirectory, Path.Combine(staging, PlayerFolderName), cancellation);
        }

        progress?.Report(Tr.T("Copie de Cinedex.exe…"));
        File.Copy(ExecutablePath!, stagedExe, overwrite: true);
        cancellation.ThrowIfCancellationRequested();

        // 4. Le marqueur, en dernier : sans lui, le dossier n'est pas un coffret.
        File.WriteAllText(Path.Combine(staging, AppPaths.GiftMarker), plan.Name, new UTF8Encoding(false));
        SqliteConnection.ClearAllPools();
    }

    /// <summary>Chemins des fichiers du coffret, relatifs à la racine du disque.</summary>
    private Dictionary<long, string> RelativePaths(IReadOnlyCollection<long> excluded, string root) => _files.AllFiles()
        .Where(f => !excluded.Contains(f.TitleId) && IsUnder(f.FullPath, root))
        .ToDictionary(f => f.Id, f => Path.GetRelativePath(root, f.FullPath));

    /// <summary>
    /// Une bascule interrompue (disque arraché, coupure) peut laisser l'ancien coffret de côté : remis en place si
    /// le dossier du coffret manque, effacé sinon (le nouveau est complet, il était déjà en place).
    /// </summary>
    private static void RecoverInterruptedSwap(string root)
    {
        var previous = PreviousRoot(root);
        if (!File.Exists(Path.Combine(previous, AppPaths.GiftMarker)))
        {
            return;
        }

        SqliteConnection.ClearAllPools();
        if (Directory.Exists(DataRoot(root)))
        {
            Directory.Delete(previous, recursive: true);
        }
        else
        {
            Directory.Move(previous, DataRoot(root));
        }
    }

    /// <summary>Efface une préparation : seulement un dossier qui porte le marqueur de préparation.</summary>
    private static void DeleteStaging(string staging, string stagedExe)
    {
        if (Directory.Exists(staging) && File.Exists(Path.Combine(staging, StagingMarker)))
        {
            Directory.Delete(staging, recursive: true);
        }

        if (File.Exists(stagedExe))
        {
            File.Delete(stagedExe);
        }
    }

    /// <summary>
    /// Retire de la copie ce qui est personnel, et rend relatifs à la racine du disque les chemins des fichiers.
    /// Public pour les tests : c'est la garantie qu'aucune donnée privée ne part sur le disque offert.
    /// </summary>
    public static void Sanitize(CatalogDatabase copy, IReadOnlyDictionary<long, string> relativePaths)
    {
        ArgumentNullException.ThrowIfNull(copy);
        ArgumentNullException.ThrowIfNull(relativePaths);
        using var connection = copy.Open();
        using var transaction = connection.BeginTransaction();
        void Run(string sql)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        Run("DELETE FROM loan;");
        Run("DELETE FROM viewing;");
        Run("DELETE FROM match_review;");
        Run("DELETE FROM saved_filter;");
        Run("DELETE FROM undo_batch;"); // l'historique d'annulation garde des fiches supprimées : il ne part pas
        Run("UPDATE title SET is_favorite = 0, is_shortlisted = 0, user_rating = NULL, comments = NULL;");
        Run("UPDATE copy SET price_cents = NULL, currency = NULL, location = NULL;");

        using (var update = connection.CreateCommand())
        {
            update.Transaction = transaction;
            update.CommandText = "UPDATE media_file SET path = $path, scan_root_id = NULL WHERE id = $id;";
            var path = update.Parameters.Add("$path", SqliteType.Text);
            var id = update.Parameters.Add("$id", SqliteType.Integer);
            foreach (var (fileId, relative) in relativePaths)
            {
                path.Value = relative;
                id.Value = fileId;
                update.ExecuteNonQuery();
            }
        }

        // Un fichier qui n'a pas de chemin relatif n'est pas sur le disque : il ne doit pas pointer vers le PC d'origine.
        Run("DELETE FROM media_file WHERE scan_root_id IS NOT NULL OR path LIKE '_:%' OR path LIKE '\\%' OR path LIKE '/%';");
        Run("DELETE FROM scan_root;");

        // Réglages : rien de l'original (clés de recherche, dossiers, proxy, sauvegardes…), seulement le lecteur du coffret.
        Run("DELETE FROM setting;");
        using (var insert = connection.CreateCommand())
        {
            insert.Transaction = transaction;
            insert.CommandText = "INSERT INTO setting (key, value) VALUES ($key, $value);";
            var key = insert.Parameters.Add("$key", SqliteType.Text);
            var value = insert.Parameters.Add("$value", SqliteType.Text);
            foreach (var (k, v) in new[]
                     {
                         (MediaContext.PlayerKey, Path.Combine(AppPaths.GiftFolderName, PlayerFolderName, "vlc.exe")),
                         (MediaContext.PlayerArgsKey, PlayerArguments),
                     })
            {
                key.Value = k;
                value.Value = v;
                insert.ExecuteNonQuery();
            }
        }

        transaction.Commit();
        using var vacuum = connection.CreateCommand();
        vacuum.CommandText = "VACUUM;";
        vacuum.ExecuteNonQuery();
    }

    private static string ReadMe(string name, bool hasPlayer) => string.Join("\r\n",
    [
        Tr.F("{0} — vos films, avec leurs fiches", name),
        string.Empty,
        Tr.T("1. Double-cliquez sur Cinedex.exe, à la racine du disque."),
        Tr.T("   Windows peut afficher « Windows a protégé votre ordinateur » : cliquez sur « Informations complémentaires », puis sur « Exécuter quand même »."),
        Tr.T("   Rien n'est installé sur l'ordinateur : tout reste sur le disque."),
        hasPlayer
            ? Tr.T("2. Choisissez un film et cliquez sur « Lire » : il s'ouvre en plein écran dans VLC, fourni sur le disque (Échap pour quitter le plein écran).")
            : Tr.T("2. Choisissez un film et cliquez sur « Lire » : il s'ouvre avec le lecteur vidéo de l'ordinateur."),
        Tr.T("3. Vous pouvez marquer un film « vu », le mettre en favori ou le noter : c'est enregistré sur le disque."),
        string.Empty,
        Tr.T("Sur un Mac, ou si Cinedex.exe ne se lance pas : ouvrez Catalogue.html dans un navigateur. Vous y trouverez les fiches, et un lien vers chaque fichier vidéo (VLC le lit mieux qu'un navigateur)."),
        string.Empty,
        Tr.T("Ne déplacez et ne renommez ni le dossier « Cinedex » ni les dossiers des films : Cinedex retrouve les films par leur place sur le disque."),
        string.Empty,
        Tr.T("VLC est un logiciel libre de VideoLAN (licence GNU GPL, voir Cinedex\\VLC\\COPYING.txt) : https://www.videolan.org"),
        string.Empty,
    ]);

    private static bool IsUnder(string path, string root) =>
        path.StartsWith(root, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static string WithSeparator(string path) =>
        path.EndsWith(Path.DirectorySeparatorChar) ? path : path + Path.DirectorySeparatorChar;

    /// <summary>Un exécutable « fichier unique » : sans Cinedex.dll à côté (qui trahit une version de développement).</summary>
    private static bool IsSelfContained(string exe) =>
        !File.Exists(Path.Combine(Path.GetDirectoryName(exe) ?? ".", "Cinedex.dll"));

    private static long RoundedFile(string path, long cluster) =>
        File.Exists(path) ? (new FileInfo(path).Length + cluster - 1) / cluster * cluster : 0;

    private static long SizeOf(string? directory, long cluster)
    {
        if (directory is null || !Directory.Exists(directory))
        {
            return 0;
        }

        var total = 0L;
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            total += (new FileInfo(file).Length + cluster - 1) / cluster * cluster;
        }

        // Chaque dossier occupe au moins une unité d'allocation.
        total += (Directory.EnumerateDirectories(directory, "*", SearchOption.AllDirectories).LongCount() + 1) * cluster;
        return total;
    }

    private static int CopyDirectory(string source, string destination, CancellationToken cancellation = default)
    {
        Directory.CreateDirectory(destination);
        if (!Directory.Exists(source))
        {
            return 0;
        }

        var count = 0;
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            cancellation.ThrowIfCancellationRequested();
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
            count++;
        }

        return count;
    }

    private static (long Free, long Cluster) ReadDiskInfo(string root)
    {
        var free = new DriveInfo(Path.GetPathRoot(root) ?? root).AvailableFreeSpace;
        var cluster = 4096L;
        if (OperatingSystem.IsWindows() &&
            NativeMethods.GetDiskFreeSpaceW(Path.GetPathRoot(root) ?? root, out var sectorsPerCluster, out var bytesPerSector, out _, out _))
        {
            cluster = (long)sectorsPerCluster * bytesPerSector;
        }

        return (free, cluster);
    }

    private static partial class NativeMethods
    {
        [LibraryImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool GetDiskFreeSpaceW(string rootPathName, out uint sectorsPerCluster, out uint bytesPerSector, out uint freeClusters, out uint totalClusters);
    }
}
