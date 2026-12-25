using System.Text.Json;
using Cinedex.Core;
using Microsoft.Data.Sqlite;
using Cinedex.Core.Localization;

namespace Cinedex.Data;

public sealed record CatalogEntry(string Name, long SizeBytes, DateTime LastModifiedUtc);

/// <summary>
/// Plusieurs catalogues indépendants (comme les bases multiples d'EMDB) : un dossier par catalogue, avec sa base
/// et ses images. Le catalogue courant est mémorisé dans <c>state.json</c>. Supprimer un catalogue le déplace
/// dans les sauvegardes au lieu de l'effacer.
/// </summary>
public sealed class CatalogManager(AppPaths paths)
{
    private string StateFile => Path.Combine(paths.DataRoot, "state.json");

    public IReadOnlyList<CatalogEntry> List()
    {
        if (!Directory.Exists(paths.CatalogsDirectory))
        {
            return [];
        }

        return new DirectoryInfo(paths.CatalogsDirectory).EnumerateDirectories()
            .Select(d => (Dir: d, Db: new FileInfo(Path.Combine(d.FullName, AppPaths.DatabaseFileName))))
            .Where(x => x.Db.Exists)
            .Select(x => new CatalogEntry(x.Dir.Name, x.Db.Length, x.Db.LastWriteTimeUtc))
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Catalogue à ouvrir : celui mémorisé s'il existe encore, sinon le premier, sinon le catalogue par défaut.</summary>
    public string Current
    {
        get
        {
            var catalogs = List();
            var remembered = ReadState();
            if (remembered is not null && catalogs.Any(c => c.Name == remembered))
            {
                return remembered;
            }

            return catalogs.FirstOrDefault()?.Name ?? AppPaths.DefaultCatalogName;
        }
    }

    public void SetCurrent(string name)
    {
        var safe = AppPaths.SanitizeName(name);
        if (!Exists(safe))
        {
            throw new DirectoryNotFoundException(Tr.F("Catalogue introuvable : {0}", safe));
        }

        Directory.CreateDirectory(paths.DataRoot);
        File.WriteAllText(StateFile, JsonSerializer.Serialize(new State(safe)));
    }

    public string DatabasePath(string name) => paths.CatalogDatabasePath(AppPaths.SanitizeName(name));

    public bool Exists(string name) => File.Exists(paths.CatalogDatabasePath(AppPaths.SanitizeName(name)));

    /// <summary>Crée un catalogue vide (schéma à jour) ; renvoie son nom normalisé.</summary>
    public string Create(string name)
    {
        var safe = AppPaths.SanitizeName(name);
        if (Exists(safe))
        {
            throw new InvalidOperationException(Tr.F("Le catalogue « {0} » existe déjà.", safe));
        }

        new CatalogDatabase(paths.CatalogDatabasePath(safe)).Initialize(paths.BackupsDirectory);
        SqliteConnection.ClearAllPools();
        return safe;
    }

    public AppPaths Paths => paths;

    /// <summary>
    /// Ce qui empêche de renommer <paramref name="oldName"/> en <paramref name="newName"/>, sous la forme d'un
    /// message à montrer ; null si le renommage peut se faire. Changer seulement la casse est permis.
    /// </summary>
    public string? RenameProblem(string oldName, string? newName)
    {
        if (string.IsNullOrWhiteSpace(newName))
        {
            return Tr.T("Saisissez le nouveau nom du catalogue.");
        }

        string to;
        try
        {
            to = AppPaths.SanitizeName(newName);
        }
        catch (ArgumentException)
        {
            return Tr.T("Ce nom ne peut pas servir de nom de catalogue.");
        }

        var from = AppPaths.SanitizeName(oldName);
        if (to == from)
        {
            return Tr.F("Le catalogue s'appelle déjà « {0} ».", to);
        }

        if (!Exists(from))
        {
            return Tr.F("Catalogue introuvable : {0}", from);
        }

        var caseOnly = string.Equals(from, to, StringComparison.OrdinalIgnoreCase);
        var taken = caseOnly
            ? !OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS() && Directory.Exists(paths.CatalogDirectory(to))
            : Directory.Exists(paths.CatalogDirectory(to)) || List().Any(c => string.Equals(c.Name, to, StringComparison.OrdinalIgnoreCase));
        return taken ? Tr.F("Le catalogue « {0} » existe déjà.", to) : null;
    }

    /// <summary>
    /// Renomme un catalogue fermé (le catalogue ouvert doit d'abord être quitté) : son dossier, avec la base,
    /// ses fichiers -wal/-shm et les images, change de nom, et le catalogue courant mémorisé suit. Un
    /// déplacement refusé (antivirus, indexeur) est retenté pendant environ trois secondes. Renvoie le nom final.
    /// </summary>
    public string Rename(string oldName, string newName, string? openCatalog)
    {
        var from = AppPaths.SanitizeName(oldName);
        if (from == openCatalog)
        {
            throw new InvalidOperationException("Ouvrez un autre catalogue avant de renommer celui-ci.");
        }

        if (RenameProblem(from, newName) is { } problem)
        {
            throw new InvalidOperationException(problem);
        }

        var to = AppPaths.SanitizeName(newName);
        SqliteConnection.ClearAllPools();
        var source = paths.CatalogDirectory(from);
        var target = paths.CatalogDirectory(to);
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
        {
            // Seule la casse change : un nom intermédiaire, que tous les systèmes de fichiers acceptent.
            var temp = target + ".renommage-" + Guid.NewGuid().ToString("N")[..8];
            MoveWithRetry(source, temp);
            try
            {
                MoveWithRetry(temp, target);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Directory.Move(temp, source);
                throw;
            }
        }
        else
        {
            MoveWithRetry(source, target);
        }

        if (ReadState() == from)
        {
            SetCurrent(to);
        }

        return to;
    }

    /// <summary>Appelé à chaque refus retenté, avec son numéro, avant l'attente (tests : libérer le verrou au bon moment).</summary>
    internal Action<int>? RetryObserved { get; set; }

    /// <summary>Déplace un dossier ; un refus passager est retenté (0,2 s, 0,4 s, 0,8 s, 1,6 s), puis l'erreur remonte.</summary>
    private void MoveWithRetry(string source, string target)
    {
        var delay = 200;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Move(source, target);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 5 && Directory.Exists(source) && !Directory.Exists(target))
            {
                RetryObserved?.Invoke(attempt);
                Thread.Sleep(delay);
                delay *= 2;
            }
        }
    }

    /// <summary>Retire un catalogue fermé en le déplaçant dans les sauvegardes ; renvoie l'emplacement de la copie.</summary>
    public string Remove(string name, string? openCatalog)
    {
        var safe = AppPaths.SanitizeName(name);
        if (safe == openCatalog)
        {
            throw new InvalidOperationException("Impossible de supprimer le catalogue ouvert.");
        }

        if (!Exists(safe))
        {
            throw new DirectoryNotFoundException(Tr.F("Catalogue introuvable : {0}", safe));
        }

        SqliteConnection.ClearAllPools();
        var target = Path.Combine(paths.BackupsDirectory, "catalogues-supprimes", $"{safe}-{DateTime.UtcNow:yyyyMMdd-HHmmss}");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        Directory.Move(paths.CatalogDirectory(safe), target);
        return target;
    }

    private string? ReadState()
    {
        try
        {
            return File.Exists(StateFile) ? JsonSerializer.Deserialize<State>(File.ReadAllText(StateFile))?.Current : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record State(string Current);
}
