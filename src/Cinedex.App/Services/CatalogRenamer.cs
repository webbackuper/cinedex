using Cinedex.Core;
using Cinedex.Core.Localization;
using Cinedex.Data;
using Microsoft.Data.Sqlite;

namespace Cinedex.App.Services;

/// <summary>Issue d'un renommage de catalogue : le nom en vigueur après coup et le message à montrer.</summary>
public sealed record CatalogRenameOutcome(bool Done, string Name, string Message, int DumpsRenamed = 0, string? Safety = null);

/// <summary>
/// Renommage complet d'un catalogue fermé : copie de sécurité de la base, dossier renommé (base, -wal/-shm,
/// images, réglages en base), catalogue courant mémorisé, sauvegardes .zip renommées pour rester dans sa liste
/// de restauration et sa rotation, ligne au journal. Un échec laisse le catalogue sous son ancien nom et
/// donne la cause, avec les programmes qui bloquent quand Windows sait les nommer.
/// </summary>
public sealed class CatalogRenamer(CatalogManager manager)
{
    public CatalogRenameOutcome Rename(string oldName, string newName)
    {
        var from = AppPaths.SanitizeName(oldName);
        if (manager.RenameProblem(from, newName) is { } problem)
        {
            return new CatalogRenameOutcome(false, from, problem);
        }

        var to = AppPaths.SanitizeName(newName);
        var paths = manager.Paths;
        string? safety = null;
        string[] dumpFolders;
        try
        {
            // Avant de toucher au dossier : où sont ses sauvegardes .zip, et une copie de la base.
            var database = new CatalogDatabase(manager.DatabasePath(from));
            var configured = BackupSettings.Load(new SettingsStore(database)).Folder;
            dumpFolders = [.. new[] { configured, Path.Combine(paths.BackupsDirectory, "dumps") }
                .OfType<string>()
                .Where(f => f.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)];
            using (var connection = database.Open())
            {
                safety = database.BackupTo(connection, paths.BackupsDirectory, "avant-renommage-" + from);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
        {
            return new CatalogRenameOutcome(false, from, Tr.F("Le catalogue « {0} » n'a pas été renommé : la copie de sécurité de sa base a échoué ({1}).", from, ex.Message));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
        }

        try
        {
            to = manager.Rename(from, to, openCatalog: null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            var lockers = FileLockers.InFolder(paths.CatalogDirectory(from));
            var why = lockers.Count > 0
                ? Tr.F("Fichiers utilisés par : {0}.", string.Join(", ", lockers))
                : Tr.T("Un autre programme utilise sans doute encore son dossier : une autre fenêtre de Cinedex, l'explorateur de fichiers ouvert dessus, un antivirus ou un logiciel de sauvegarde.");
            ActivityJournal.Current.Write($"Renommage du catalogue « {from} » en « {to} » impossible : {ex.Message} {string.Join(", ", lockers)}");
            return new CatalogRenameOutcome(false, from, Tr.F("Le catalogue « {0} » n'a pas pu être renommé, il garde son nom.\n\n{1}\n\n{2}", from, ex.Message, why), Safety: safety);
        }

        var dumps = 0;
        var notes = new List<string>();
        foreach (var folder in dumpFolders)
        {
            try
            {
                dumps += BackupService.RenameDumps(folder, from, to);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                notes.Add(ex.Message);
            }
        }

        ActivityJournal.Current.Write($"Catalogue « {from} » renommé en « {to} » ({dumps} sauvegarde(s) .zip renommée(s), copie de la base : {safety})");
        var message = dumps > 0
            ? Tr.F("Catalogue « {0} » renommé en « {1} ». {2} sauvegarde(s) renommée(s) avec lui.", from, to, dumps)
            : Tr.F("Catalogue « {0} » renommé en « {1} ».", from, to);
        if (notes.Count > 0)
        {
            message += " " + Tr.F("Des sauvegardes n'ont pas pu être renommées : {0}", string.Join(" ; ", notes));
        }

        return new CatalogRenameOutcome(true, to, message, dumps, safety);
    }
}
