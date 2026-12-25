using System.Collections.Concurrent;
using System.Diagnostics;
using Cinedex.App.Services;
using Cinedex.App.ViewModels;
using Cinedex.Core;
using Cinedex.Data;
using Cinedex.Media;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cinedex.Tests;

/// <summary>
/// Dossiers surveillés : un fichier vidéo copié dans un dossier surveillé est proposé une fois sa copie terminée,
/// une seule fois, sans rien écrire ; un dossier absent est repris à son retour.
/// </summary>
public sealed class FolderWatcherTests : IDisposable
{
    private static readonly FolderWatchTiming Fast = new(TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(200));

    private readonly TempDirectory _temp = new();
    private readonly string _root;
    private readonly ConcurrentQueue<string> _found = new();

    public FolderWatcherTests()
    {
        _root = Directory.CreateDirectory(Path.Combine(_temp.Path, "Films")).FullName;
    }

    public void Dispose() => _temp.Dispose();

    private FolderWatcher Watch(string? root = null, ScanOptions? options = null, ISet<string>? known = null, FolderWatchTiming? timing = null)
    {
        var watcher = new FolderWatcher([root ?? _root], options ?? new ScanOptions { MinimumBytes = 0 }, () => known ?? new HashSet<string>(), timing ?? Fast);
        watcher.Found += paths =>
        {
            foreach (var p in paths)
            {
                _found.Enqueue(p);
            }
        };
        watcher.Start();
        return watcher;
    }

    private static void WaitFor(Func<bool> condition, int seconds = 10)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(seconds), "délai dépassé");
            Thread.Sleep(20);
        }
    }

    /// <summary>Le temps qu'un fichier écrit soit vu, attende sa stabilité puis soit proposé, plusieurs fois.</summary>
    private static void Quiet() => Thread.Sleep(1500);

    private static List<string> Snapshot(string folder) =>
        [.. Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories)
            .Select(p => new FileInfo(p))
            .Select(f => $"{f.FullName}|{(f.Attributes.HasFlag(FileAttributes.Directory) ? -1 : f.Length)}|{f.LastWriteTimeUtc.Ticks}")
            .Order(StringComparer.Ordinal)];

    [Fact]
    public void A_copied_video_is_proposed_once_its_copy_is_finished_and_only_once()
    {
        using var watcher = Watch();
        WaitFor(() => watcher.Watching.Count == 1);
        var heat = Path.Combine(_root, "Heat (1995).mkv");
        using (var copy = new FileStream(heat, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            copy.Write(new byte[4096]);
            copy.Flush();

            // Copie en cours (fichier ouvert en écriture, taille stable) : rien n'est proposé.
            Quiet();
            Assert.Empty(_found);
        }

        WaitFor(() => !_found.IsEmpty);
        Assert.Equal([heat], _found);

        // Modifié après coup (nouvelles balises, .nfo à côté) : pas proposé une deuxième fois.
        var before = Snapshot(_root);
        File.AppendAllText(heat, "x");
        File.WriteAllText(Path.Combine(_root, "Heat (1995).nfo"), "<movie />");
        Quiet();
        Assert.Equal([heat], _found);

        // Lecture seule : la surveillance n'a rien écrit (seuls nos deux changements diffèrent).
        Assert.Equal(before.Count + 1, Snapshot(_root).Count);
    }

    [Fact]
    public void Only_videos_that_pass_the_scan_rules_and_are_not_in_the_catalog_are_proposed()
    {
        var known = Path.Combine(_root, "Ran (1985).mkv");
        File.WriteAllBytes(known, new byte[2048]);
        using var watcher = Watch(options: new ScanOptions { MinimumBytes = 1000 }, known: new HashSet<string>([known], StringComparer.OrdinalIgnoreCase));
        WaitFor(() => watcher.Watching.Count == 1);

        File.WriteAllBytes(Path.Combine(_root, "Heat-sample.mkv"), new byte[2048]);
        File.WriteAllBytes(Path.Combine(_root, "Petit (2001).mkv"), new byte[10]);
        File.WriteAllBytes(Path.Combine(_root, "Affiche.jpg"), new byte[2048]);
        File.AppendAllText(known, "x");
        var alien = Path.Combine(_root, "Alien (1979).mp4");
        File.WriteAllBytes(alien, new byte[2048]);

        WaitFor(() => !_found.IsEmpty);
        Quiet();
        Assert.Equal([alien], _found);
    }

    [Fact]
    public void A_folder_moved_into_a_watched_folder_brings_its_videos()
    {
        var outside = Directory.CreateDirectory(Path.Combine(_temp.Path, "Ailleurs", "Heat (1995)")).FullName;
        File.WriteAllBytes(Path.Combine(outside, "Heat.mkv"), new byte[2048]);
        using var watcher = Watch();
        WaitFor(() => watcher.Watching.Count == 1);

        Directory.Move(outside, Path.Combine(_root, "Heat (1995)"));

        WaitFor(() => !_found.IsEmpty);
        Assert.Equal([Path.Combine(_root, "Heat (1995)", "Heat.mkv")], _found);
    }

    [Fact]
    public void An_unplugged_folder_is_taken_up_again_when_it_comes_back()
    {
        var disk = Path.Combine(_temp.Path, "Disque USB");
        using var watcher = Watch(disk);

        // Absent au lancement : signalé, sans erreur.
        WaitFor(() => watcher.Unavailable.Count == 1);
        Assert.Empty(watcher.Watching);

        // Branché avec un film arrivé entre-temps : repris au retour.
        Directory.CreateDirectory(disk);
        var heat = Path.Combine(disk, "Heat (1995).mkv");
        File.WriteAllBytes(heat, new byte[2048]);
        WaitFor(() => _found.Contains(heat));
        Assert.Equal([disk], watcher.Watching);

        // Débranché en pleine surveillance, puis rebranché avec un autre film.
        Directory.Delete(disk, recursive: true);
        WaitFor(() => watcher.Unavailable.Count == 1);
        Directory.CreateDirectory(disk);
        var alien = Path.Combine(disk, "Alien (1979).mkv");
        File.WriteAllBytes(alien, new byte[2048]);
        WaitFor(() => _found.Contains(alien));
        Assert.Equal(2, _found.Count);
    }

    /// <summary>Critère de l'audit, au rythme réel : un fichier copié est proposé en moins d'une minute.</summary>
    [Fact]
    public void With_the_real_timing_a_copied_file_is_proposed_in_less_than_a_minute()
    {
        using var watcher = Watch(timing: FolderWatchTiming.Default);
        WaitFor(() => watcher.Watching.Count == 1);
        var clock = Stopwatch.StartNew();
        File.WriteAllBytes(Path.Combine(_root, "Heat (1995).mkv"), new byte[4096]);
        WaitFor(() => !_found.IsEmpty, seconds: 60);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), clock.Elapsed.ToString());
    }

    [Fact]
    public void Watching_is_off_by_default_and_each_folder_can_be_left_out()
    {
        var db = new CatalogDatabase(Path.Combine(_temp.Path, "cinedex.db"));
        db.Initialize(_temp.Path);
        var settings = new SettingsStore(db);
        var files = new MediaFileRepository(db);
        var other = Directory.CreateDirectory(Path.Combine(_temp.Path, "Séries")).FullName;
        files.AddScanRoot(_root, "movies");
        files.AddScanRoot(other, "movies");

        using var service = new FolderWatchService(settings, files) { Timing = Fast };
        service.Restart();
        Assert.False(service.IsWatching);

        // Réglages : activée, « Séries » décoché.
        var vm = new SettingsViewModel(new NoVault(), settings, _temp.Path) { WatchFolders = [.. files.ScanRoots().Select(r => r.Path)] };
        Assert.False(vm.WatchEnabled);
        Assert.All(vm.WatchFolderRows, r => Assert.True(r.IsWatched));
        vm.WatchEnabled = true;
        vm.WatchFolderRows.Single(r => r.Path == other).IsWatched = false;
        Assert.True(vm.Save());

        service.Restart();
        Assert.True(service.IsWatching);
        Assert.Equal([_root], service.Folders);

        var reopened = new SettingsViewModel(new NoVault(), settings, _temp.Path) { WatchFolders = [.. files.ScanRoots().Select(r => r.Path)] };
        Assert.True(reopened.WatchEnabled);
        Assert.False(reopened.WatchFolderRows.Single(r => r.Path == other).IsWatched);

        // Désactivée : plus rien n'est surveillé.
        reopened.WatchEnabled = false;
        Assert.True(reopened.Save());
        service.Restart();
        Assert.False(service.IsWatching);
    }

    [Fact]
    public async Task New_files_are_offered_in_the_import_window_and_nothing_is_imported_on_its_own()
    {
        var db = new CatalogDatabase(Path.Combine(_temp.Path, "cinedex.db"));
        db.Initialize(_temp.Path);
        var settings = new SettingsStore(db);
        new WatchSettings { Enabled = true }.Save(settings);
        settings.Set(ScanSettings.MinimumMegabytesKey, "0");
        var titles = new TitleRepository(db);
        var files = new MediaFileRepository(db);
        files.AddScanRoot(_root, "movies");
        var import = new LibraryImportService(titles, files, new ImageStore(db, Path.Combine(_temp.Path, "img")), null,
            () => new MediaProbe("absent", "absent"), NullLogger<LibraryImportService>.Instance);
        var dialogs = new MainWindowViewModelTests.FakeDialogs();
        ImportFolderViewModel? shown = null;
        dialogs.OnImportFolder = window =>
        {
            shown = window;
            return false;
        };
        using var watch = new FolderWatchService(settings, files) { Timing = Fast };
        var main = new MainWindowViewModel(titles, new AppPaths(_temp.Path, isPortable: false), dialogs, media: new MediaContext(files, import, settings),
            extras: new CatalogExtras(Watch: watch));
        main.Load();
        var before = DatabaseDump.Of(db);

        main.StartWatching();
        // La surveillance s'arme en arrière-plan : attendre qu'elle le soit, pas un délai fixe. Avec 300 ms, un
        // fichier écrit avant l'armement passait inaperçu quand la suite complète chargeait le poste.
        Assert.Single(watch.Folders);
        WaitFor(() => watch.Watching.Count == 1);
        var heat = Path.Combine(_root, "Heat (1995).mkv");
        File.WriteAllBytes(heat, new byte[4096]);
        WaitFor(() => main.HasNewFiles);
        Assert.Equal([heat], main.NewFiles);
        Assert.Contains("1", main.NewFilesLabel, StringComparison.Ordinal);

        // Proposé deux fois (deux événements) : une seule ligne.
        main.ProposeNewFiles([heat]);
        Assert.Single(main.NewFiles);

        // Rien d'importé tant qu'on n'a rien demandé.
        DatabaseDump.AssertSame(before, DatabaseDump.Of(db));

        await main.ImportNewFilesCommand.ExecuteAsync(null);
        Assert.NotNull(shown);
        Assert.Equal([heat], shown.Candidates.Select(c => c.Path));
        Assert.True(shown.Candidates.Single().IsSelected);

        // Fenêtre refermée sans importer : plus proposé, base intacte.
        Assert.False(main.HasNewFiles);
        DatabaseDump.AssertSame(before, DatabaseDump.Of(db));
    }

    private sealed class NoVault : Cinedex.App.Security.ISecretStore
    {
        public string? Read(string name) => null;

        public void Write(string name, string secret)
        {
        }

        public void Delete(string name)
        {
        }
    }
}
