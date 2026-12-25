using System.IO.Compression;

namespace Cinedex.Data;

/// <summary>
/// Catalogue en consultation sur un autre appareil (téléphone Android) : copie importée d'une sauvegarde .zip faite
/// par Cinedex (base dans « database/cinedex.db », images dans « images/ »). L'import remplace la copie précédente.
/// </summary>
public sealed class PortableCatalog(string root)
{
    private const string DatabaseEntry = "database/cinedex.db";
    private const string ImagesPrefix = "images/";

    /// <summary>Même limite que la restauration sur l'ordinateur : au-delà, ce n'est pas une sauvegarde Cinedex.</summary>
    internal const int MaxEntries = 2_000_000;

    /// <summary>Place laissée libre après l'import.</summary>
    private const long FreeSpaceMargin = 64L * 1024 * 1024;

    public string Root { get; } = Path.GetFullPath(root);

    public string CatalogDirectory => Path.Combine(Root, "catalog");

    public string DatabasePath => Path.Combine(CatalogDirectory, Core.AppPaths.DatabaseFileName);

    public string ImagesDirectory => Path.Combine(CatalogDirectory, "images");

    public bool Exists => File.Exists(DatabasePath);

    /// <summary>Importe une sauvegarde ; renvoie le nombre d'images copiées. La copie précédente n'est remplacée qu'en cas de succès.</summary>
    public int Import(Stream archive)
    {
        ArgumentNullException.ThrowIfNull(archive);
        Directory.CreateDirectory(Root);
        var staging = Path.Combine(Root, "import-" + Guid.NewGuid().ToString("N"));
        try
        {
            var images = Extract(archive, staging);
            // Les connexions SQLite gardées en réserve tiennent le fichier ouvert : elles sont fermées avant le remplacement.
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            var previous = Path.Combine(Root, "previous-" + Guid.NewGuid().ToString("N"));
            if (Directory.Exists(CatalogDirectory))
            {
                Directory.Move(CatalogDirectory, previous);
            }

            Directory.Move(staging, CatalogDirectory);
            if (Directory.Exists(previous))
            {
                Directory.Delete(previous, recursive: true);
            }

            return images;
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }
        }
    }

    /// <summary>Ouvre la copie importée (mise au schéma courant si elle vient d'une version plus ancienne).</summary>
    public CatalogDatabase Open()
    {
        if (!Exists)
        {
            throw new FileNotFoundException(Core.Localization.Tr.T("Aucun catalogue importé."), DatabasePath);
        }

        var database = new CatalogDatabase(DatabasePath);
        database.Initialize(Path.Combine(Root, "backups"));
        return database;
    }

    private static int Extract(Stream archive, string target)
    {
        using var zip = new ZipArchive(archive, ZipArchiveMode.Read, leaveOpen: true);
        var database = zip.GetEntry(DatabaseEntry)
            ?? throw new InvalidDataException(Core.Localization.Tr.T("Cette archive n'est pas une sauvegarde Cinedex contenant la base du catalogue."));

        // Mêmes contrôles que la restauration sur l'ordinateur, avant de remplacer quoi que ce soit : taille de
        // l'archive, place libre, puis la base elle-même (SQLite intègre, schéma connu, table des titres).
        if (zip.Entries.Count > MaxEntries)
        {
            throw new InvalidDataException(Core.Localization.Tr.F("Cette archive contient {0} éléments : ce n'est pas une sauvegarde Cinedex. Le catalogue n'a pas été modifié.", zip.Entries.Count));
        }

        var needed = zip.Entries.Where(e => e == database || e.FullName.StartsWith(ImagesPrefix, StringComparison.Ordinal)).Sum(e => e.Length) + FreeSpaceMargin;
        if (FreeSpace(Path.GetDirectoryName(target)!) is { } free && needed > free)
        {
            throw new InvalidDataException(Core.Localization.Tr.F("Pas assez de place sur le téléphone : il faut {0} Mo, {1} Mo sont libres. Le catalogue n'a pas été modifié.", needed / (1024 * 1024), free / (1024 * 1024)));
        }

        Directory.CreateDirectory(target);
        var databasePath = Path.Combine(target, Core.AppPaths.DatabaseFileName);
        database.ExtractToFile(databasePath);
        if (CatalogDatabase.ProblemWith(databasePath) is { } problem)
        {
            throw new InvalidDataException(Core.Localization.Tr.F("La sauvegarde ne contient pas une base utilisable : {0}. Le catalogue n'a pas été modifié.", problem));
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); // La vérification ne doit plus tenir le fichier.

        var imagesRoot = Path.GetFullPath(Path.Combine(target, "images")) + Path.DirectorySeparatorChar;
        var images = 0;
        foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith(ImagesPrefix, StringComparison.Ordinal) && e.Name.Length > 0))
        {
            // Jamais d'écriture hors du dossier des images, quel que soit le chemin inscrit dans l'archive.
            var destination = Path.GetFullPath(Path.Combine(imagesRoot, entry.FullName[ImagesPrefix.Length..]));
            if (!destination.StartsWith(imagesRoot, StringComparison.Ordinal))
            {
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            entry.ExtractToFile(destination);
            images++;
        }

        return images;
    }

    private static long? FreeSpace(string folder)
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder)) ?? folder).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
