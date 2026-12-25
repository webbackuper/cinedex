using Cinedex.App.Services;
using Cinedex.App.ViewModels;
using Cinedex.Core;
using Cinedex.Core.Titles;
using Cinedex.Data;
using Cinedex.Media;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cinedex.Tests;

/// <summary>
/// Gel des opérations sur les fichiers vues de la fenêtre principale (ARC-01, étape 4) : renommage, .nfo,
/// vérification des fichiers, infos techniques, copie des chemins. Tous les fichiers sont dans un dossier
/// temporaire. « Mettre à jour les .nfo » est déjà gelé par NfoUpdateTests, la présence par FilePresenceTests.
/// </summary>
public sealed class FileOperationsFlowTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly CatalogDatabase _db;
    private readonly TitleRepository _titles;
    private readonly MediaFileRepository _files;
    private readonly MainWindowViewModelTests.FakeDialogs _dialogs = new();

    public FileOperationsFlowTests()
    {
        _db = new CatalogDatabase(Path.Combine(_temp.Path, "cinedex.db"));
        _db.Initialize(_temp.Path);
        _titles = new TitleRepository(_db);
        _files = new MediaFileRepository(_db) { VolumeProvider = () => new Volumes([]) };
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        _temp.Dispose();
    }

    private (long Id, string Path) Film(string title, int year, string fileName, bool onDisk = true)
    {
        var path = Path.Combine(_temp.Path, "Films", fileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (onDisk)
        {
            File.WriteAllBytes(path, new byte[512]);
        }

        var id = _titles.Add(new NewTitle(TitleKind.Movie, title, year));
        _files.Attach(id, path, 512);
        return (id, path);
    }

    private MainWindowViewModel Vm(bool renames = true)
    {
        var settings = new SettingsStore(_db);
        var images = new ImageStore(_db, Path.Combine(_temp.Path, "img"));
        var import = new LibraryImportService(_titles, _files, images, null, () => new MediaProbe("absent", "absent"), NullLogger<LibraryImportService>.Instance);
        var nfo = new NfoService(_titles, new MetadataRepository(_db), _files, settings, NullLogger<NfoService>.Instance);
        var vm = new MainWindowViewModel(_titles, new AppPaths(_temp.Path, isPortable: false), _dialogs,
            media: new MediaContext(_files, import, settings, Nfo: nfo),
            extras: new CatalogExtras(Renames: renames ? new FileRenameService(_titles, _files) : null))
        {
            MediaRoots = () => [],
        };
        vm.Load();
        return vm;
    }

    private static void SelectAll(MainWindowViewModel vm)
    {
        foreach (var row in vm.Titles.ToList())
        {
            vm.SelectedTitles.Add(row);
        }
    }

    [Fact]
    public async Task Renaming_shows_the_plan_and_renames_only_once_accepted()
    {
        var (id, path) = Film("Heat", 1995, "heat.1995.1080p.mkv");
        var vm = Vm();
        Assert.False(vm.RenameFilesCommand.CanExecute(null));
        SelectAll(vm);
        Assert.True(vm.RenameFilesCommand.CanExecute(null));
        string? question = null;
        _dialogs.Confirmed = m => question = m;

        _dialogs.Answer = false;
        await vm.RenameFilesCommand.ExecuteAsync(null);
        Assert.True(File.Exists(path));
        Assert.NotNull(question);
        Assert.Contains("Renommer 1 fichier(s)", question, StringComparison.Ordinal);
        Assert.Contains("heat.1995.1080p.mkv", question, StringComparison.Ordinal);
        Assert.Contains("ne se défait pas", question, StringComparison.Ordinal);

        _dialogs.Answer = true;
        await vm.RenameFilesCommand.ExecuteAsync(null);
        Assert.False(File.Exists(path));
        var renamed = Assert.Single(_files.FilesOf(id)).FullPath;
        Assert.True(File.Exists(renamed));
        Assert.Equal("1 fichier(s) renommé(s)", vm.Status);

        // Déjà au bon nom : rien à faire, et rien n'est demandé.
        var asked = _dialogs.Confirmations;
        await vm.RenameFilesCommand.ExecuteAsync(null);
        Assert.Equal(asked, _dialogs.Confirmations);
        Assert.StartsWith("Rien à renommer", vm.Status, StringComparison.Ordinal);
    }

    [Fact]
    public void Renaming_is_offered_only_when_the_catalog_offers_it()
    {
        Film("Heat", 1995, "heat.mkv");
        var vm = Vm(renames: false);
        SelectAll(vm);
        Assert.False(vm.RenameFilesCommand.CanExecute(null));
    }

    [Fact]
    public void Writing_nfo_covers_the_selection_or_else_every_shown_title()
    {
        var (_, heat) = Film("Heat", 1995, "Heat (1995).mkv");
        var (_, alien) = Film("Alien", 1979, "Alien (1979).mkv");
        var vm = Vm();

        vm.SelectedTitles.Add(vm.Titles.Single(t => t.Title == "Heat"));
        vm.WriteNfoCommand.Execute(null);
        Assert.True(File.Exists(Path.ChangeExtension(heat, ".nfo")));
        Assert.False(File.Exists(Path.ChangeExtension(alien, ".nfo")));
        Assert.Equal("1 fichier(s) .nfo créé(s) ou complété(s)", vm.Status);

        // Sans sélection : tous les titres affichés. Le .nfo de Heat, déjà complet, n'est pas réécrit.
        vm.SelectedTitles.Clear();
        vm.WriteNfoCommand.Execute(null);
        Assert.True(File.Exists(Path.ChangeExtension(alien, ".nfo")));
        Assert.Equal("1 fichier(s) .nfo créé(s) ou complété(s)", vm.Status);
    }

    [Fact]
    public async Task Checking_files_counts_what_is_missing_and_releases_the_busy_bar()
    {
        Film("Heat", 1995, "Heat (1995).mkv");
        Film("Absent", 2001, "Absent (2001).mkv", onDisk: false);
        var vm = Vm();

        await vm.CheckFilesCommand.ExecuteAsync(null);

        // Le compte rendu reste affiché : la relecture de la liste qui suit ne le remplace pas par le compte des titres.
        Assert.StartsWith("1 fichier(s) introuvable(s)", vm.Status, StringComparison.Ordinal);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Technical_details_without_mediainfo_say_so_and_release_the_busy_bar()
    {
        Film("Heat", 1995, "Heat (1995).mkv");
        var vm = Vm();
        SelectAll(vm);

        await vm.RefreshTechnicalCommand.ExecuteAsync(null);

        Assert.False(vm.IsBusy);
        Assert.False(string.IsNullOrEmpty(vm.Status));
        Assert.Single(vm.Titles);
    }

    [Fact]
    public async Task Copying_paths_puts_one_line_per_file_on_the_clipboard()
    {
        var (_, heat) = Film("Heat", 1995, "Heat (1995).mkv");
        var (_, alien) = Film("Alien", 1979, "Alien (1979).mkv");
        _titles.Add(new NewTitle(TitleKind.Movie, "Sans fichier", 2000));
        var vm = Vm();

        vm.SelectedTitles.Add(vm.Titles.Single(t => t.Title == "Sans fichier"));
        await vm.CopyPathsCommand.ExecuteAsync(null);
        Assert.Equal("Aucun fichier vidéo dans la sélection.", vm.Status);
        Assert.Null(_dialogs.Copied);

        vm.SelectedTitles.Clear();
        vm.SelectedTitles.Add(vm.Titles.Single(t => t.Title == "Heat"));
        vm.SelectedTitles.Add(vm.Titles.Single(t => t.Title == "Alien"));
        await vm.CopyPathsCommand.ExecuteAsync(null);
        Assert.Equal("2 chemin(s) copié(s)", vm.Status);
        Assert.Equal([heat, alien], _dialogs.Copied!.Split(Environment.NewLine).Order(StringComparer.Ordinal).Reverse());
    }
}
