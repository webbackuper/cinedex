using Cinedex.App.Services;
using Cinedex.App.ViewModels;
using Cinedex.Core;
using Cinedex.Core.Titles;
using Cinedex.Data;
using Microsoft.Data.Sqlite;

namespace Cinedex.Tests;

/// <summary>
/// Renommer un catalogue touche tout ce qui porte son nom : son dossier (base, images), le catalogue courant
/// mémorisé et ses sauvegardes .zip, qui doivent rester dans sa liste de restauration et dans sa rotation.
/// </summary>
public sealed class CatalogRenameTests
{
    private static (CatalogManager Manager, AppPaths Paths) Setup(TempDirectory temp, params string[] names)
    {
        var paths = new AppPaths(temp.Path, isPortable: false);
        paths.EnsureCreated();
        var manager = new CatalogManager(paths);
        foreach (var name in names)
        {
            manager.Create(name);
        }

        return (manager, paths);
    }

    private static string Stamp(string folder, string catalog, string stamp)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"cinedex-{catalog}-{stamp}.zip");
        File.WriteAllBytes(path, [1, 2, 3]);
        return path;
    }

    [Fact]
    public void A_closed_catalog_moves_with_its_images_and_its_backups()
    {
        using var temp = new TempDirectory();
        var (manager, paths) = Setup(temp, "A", "B", "B-2");
        manager.SetCurrent("A");
        new TitleRepository(new CatalogDatabase(manager.DatabasePath("B"))).Add(new NewTitle(TitleKind.Movie, "Heat", 1995));
        Directory.CreateDirectory(paths.CatalogImagesDirectory("B"));
        File.WriteAllBytes(Path.Combine(paths.CatalogImagesDirectory("B"), "affiche.jpg"), [1]);
        SqliteConnection.ClearAllPools();

        var dumps = Path.Combine(paths.BackupsDirectory, "dumps");
        Stamp(dumps, "B", "20261224-101010");
        var other = Stamp(dumps, "B-2", "20261224-101010"); // celle du catalogue « B-2 » : pas touchée

        var outcome = new CatalogRenamer(manager).Rename("B", "Cadeaux");

        Assert.True(outcome.Done, outcome.Message);
        Assert.Equal("Cadeaux", outcome.Name);
        Assert.Equal(["A", "B-2", "Cadeaux"], manager.List().Select(c => c.Name));
        Assert.False(Directory.Exists(paths.CatalogDirectory("B")));
        Assert.Equal(1, new TitleRepository(new CatalogDatabase(manager.DatabasePath("Cadeaux"))).Count());
        Assert.True(File.Exists(Path.Combine(paths.CatalogImagesDirectory("Cadeaux"), "affiche.jpg")));

        Assert.Equal(1, outcome.DumpsRenamed);
        Assert.True(File.Exists(Path.Combine(dumps, "cinedex-Cadeaux-20261224-101010.zip")));
        Assert.True(File.Exists(other));
        Assert.Contains("1", outcome.Message, StringComparison.Ordinal);

        // Copie de sécurité de la base, faite avant, au nom de l'ancien catalogue.
        Assert.NotNull(outcome.Safety);
        Assert.True(File.Exists(outcome.Safety));
        Assert.Contains("avant-renommage-B", outcome.Safety, StringComparison.Ordinal);

        // Le catalogue courant n'a pas changé.
        Assert.Equal("A", new CatalogManager(paths).Current);
    }

    [Fact]
    public void Renaming_the_current_catalog_updates_the_remembered_one()
    {
        using var temp = new TempDirectory();
        var (manager, paths) = Setup(temp, "catalogue", "Autre");
        manager.SetCurrent("catalogue");

        var outcome = new CatalogRenamer(manager).Rename("catalogue", "Films de Papa");

        Assert.True(outcome.Done, outcome.Message);
        Assert.Equal("Films de Papa", new CatalogManager(paths).Current);
    }

    [Fact]
    public void Only_the_case_can_change()
    {
        using var temp = new TempDirectory();
        var (manager, paths) = Setup(temp, "films");
        manager.SetCurrent("films");
        var dumps = Path.Combine(paths.BackupsDirectory, "dumps");
        Stamp(dumps, "films", "20261201-080000");

        var outcome = new CatalogRenamer(manager).Rename("films", "Films");

        Assert.True(outcome.Done, outcome.Message);
        Assert.Equal(["Films"], manager.List().Select(c => c.Name));
        Assert.Equal("Films", new CatalogManager(paths).Current);
        Assert.Equal(["cinedex-Films-20261201-080000.zip"], Directory.GetFiles(dumps).Select(Path.GetFileName));
    }

    [Fact]
    public void A_taken_empty_same_or_invalid_name_is_explained_and_nothing_moves()
    {
        using var temp = new TempDirectory();
        var (manager, _) = Setup(temp, "A", "Cadeaux");
        var renamer = new CatalogRenamer(manager);

        Assert.Contains("existe déjà", renamer.Rename("A", "cadeaux").Message, StringComparison.Ordinal);
        Assert.Contains("Saisissez", renamer.Rename("A", "  ").Message, StringComparison.Ordinal);
        Assert.Contains("déjà", renamer.Rename("A", "A").Message, StringComparison.Ordinal);
        Assert.False(renamer.Rename("A", "...").Done);
        Assert.Equal(["A", "Cadeaux"], manager.List().Select(c => c.Name));
    }

    [Fact]
    public void A_reserved_windows_name_gets_a_suffix()
    {
        Assert.Equal("CON_", AppPaths.SanitizeName("CON"));
        Assert.Equal("nul.txt_", AppPaths.SanitizeName("nul.txt"));
        Assert.Equal("Console", AppPaths.SanitizeName("Console"));
    }

    /// <summary>
    /// Le verrou est rendu au premier refus, pendant l'attente du renommage : sans dépendre d'un délai ni de la
    /// charge du poste, le test prouve qu'un refus passager est attendu puis que le renommage aboutit.
    /// </summary>
    [Fact]
    public void A_briefly_locked_file_is_waited_for()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Seul Windows refuse de déplacer un dossier dont un fichier est ouvert.");
        using var temp = new TempDirectory();
        var (manager, paths) = Setup(temp, "A", "B");
        var lockFile = Path.Combine(paths.CatalogDirectory("B"), "verrou.tmp");
        var locked = new FileStream(lockFile, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        var refusals = new List<int>();
        manager.RetryObserved = attempt =>
        {
            refusals.Add(attempt);
            locked.Dispose();
        };

        var outcome = new CatalogRenamer(manager).Rename("B", "C");
        locked.Dispose();

        Assert.True(outcome.Done, outcome.Message);
        Assert.Equal([1], refusals); // refusé une fois, attendu, puis déplacé
        Assert.Equal(["A", "C"], manager.List().Select(c => c.Name));
    }

    [Fact]
    public void A_file_kept_open_gives_a_message_and_the_old_name_stays()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Seul Windows refuse de déplacer un dossier dont un fichier est ouvert.");
        using var temp = new TempDirectory();
        var (manager, paths) = Setup(temp, "A", "B");
        var dumps = Path.Combine(paths.BackupsDirectory, "dumps");
        var dump = Stamp(dumps, "B", "20261224-101010");
        CatalogRenameOutcome outcome;
        using (new FileStream(Path.Combine(paths.CatalogDirectory("B"), "verrou.tmp"), FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            outcome = new CatalogRenamer(manager).Rename("B", "C");
        }

        Assert.False(outcome.Done);
        Assert.Equal("B", outcome.Name);
        Assert.Contains("garde son nom", outcome.Message, StringComparison.Ordinal);
        Assert.Equal(["A", "B"], manager.List().Select(c => c.Name));
        Assert.True(File.Exists(dump)); // ses sauvegardes gardent aussi leur nom
    }

    [Fact]
    public void Renamed_backups_are_listed_restorable_and_pruned()
    {
        using var temp = new TempDirectory();
        var (manager, paths) = Setup(temp, "A", "B");
        var database = new CatalogDatabase(manager.DatabasePath("B"));
        new TitleRepository(database).Add(new NewTitle(TitleKind.Movie, "Heat", 1995));
        var before = new BackupService(new MaintenanceRepository(database), new SettingsStore(database), "B", paths.DataRoot, paths.BackupsDirectory, paths.CatalogImagesDirectory("B"));
        var options = new BackupSettings { IncludeImages = false, IncludePreferences = false, Keep = 1 };
        var first = before.CreateDump(options);
        SqliteConnection.ClearAllPools();

        Assert.True(new CatalogRenamer(manager).Rename("B", "C").Done);

        var renamed = new CatalogDatabase(manager.DatabasePath("C"));
        var after = new BackupService(new MaintenanceRepository(renamed), new SettingsStore(renamed), "C", paths.DataRoot, paths.BackupsDirectory, paths.CatalogImagesDirectory("C"));
        var listed = Assert.Single(after.List(after.DefaultFolder));
        Assert.Equal(Path.GetFileName(first).Replace("cinedex-B-", "cinedex-C-", StringComparison.Ordinal), Path.GetFileName(listed.Path));

        // Restaurable dans le catalogue renommé.
        new TitleRepository(renamed).Add(new NewTitle(TitleKind.Movie, "Ajouté après", 2024));
        SqliteConnection.ClearAllPools();
        BackupService.Restore(listed.Path, manager.DatabasePath("C"), paths.CatalogImagesDirectory("C"), paths.BackupsDirectory);
        SqliteConnection.ClearAllPools();
        Assert.Equal(1, new TitleRepository(new CatalogDatabase(manager.DatabasePath("C"))).Count());

        // La rotation (garder 1) reconnaît l'ancienne sauvegarde comme la sienne.
        Thread.Sleep(1100);
        var second = after.CreateDump(options);
        Assert.Equal([Path.GetFileName(second)], Directory.GetFiles(after.DefaultFolder).Select(Path.GetFileName));
    }

    [Fact]
    public void The_catalogs_window_renames_the_open_catalog_and_explains_what_is_missing()
    {
        using var temp = new TempDirectory();
        var (manager, _) = Setup(temp, "catalogue", "Autre");
        var settings = new SettingsStore(new CatalogDatabase(manager.DatabasePath("catalogue")));
        string? renamedTo = null;
        var vm = new CatalogsViewModel(manager, "catalogue", _ => { }, settings, name => renamedTo = name);

        // Le catalogue ouvert est choisi d'emblée, et le bouton n'est jamais grisé sans raison.
        Assert.Equal("catalogue", vm.Selected?.Name);
        Assert.True(vm.RenameCommand.CanExecute(null));

        vm.RenameCommand.Execute(null);
        Assert.Contains("Saisissez le nouveau nom", vm.Message!, StringComparison.Ordinal);
        Assert.Null(renamedTo);

        vm.NameText = "autre";
        vm.RenameCommand.Execute(null);
        Assert.Contains("existe déjà", vm.Message!, StringComparison.Ordinal);

        vm.NameText = "Films de Papa";
        vm.RenameCommand.Execute(null);
        Assert.Equal("Films de Papa", renamedTo);
        Assert.True(vm.Switched);
    }

    [Fact]
    public void The_catalogs_window_renames_a_closed_catalog_in_place()
    {
        using var temp = new TempDirectory();
        var (manager, _) = Setup(temp, "catalogue", "Autre");
        var settings = new SettingsStore(new CatalogDatabase(manager.DatabasePath("catalogue")));
        var vm = new CatalogsViewModel(manager, "catalogue", _ => { }, settings);
        vm.Selected = vm.Catalogs.Single(c => c.Name == "Autre");
        vm.NameText = "Noël 2026";

        vm.RenameCommand.Execute(null);

        Assert.Contains("Noël 2026", vm.Message!, StringComparison.Ordinal);
        Assert.Equal("Noël 2026", vm.Selected?.Name);
        Assert.False(vm.Switched);
        Assert.Equal(["catalogue", "Noël 2026"], manager.List().Select(c => c.Name));
    }
}
