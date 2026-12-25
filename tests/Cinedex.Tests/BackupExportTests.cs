using System.IO.Compression;
using Cinedex.App.Services;
using Cinedex.Core.Titles;
using Cinedex.Data;
using Dapper;

namespace Cinedex.Tests;

/// <summary>Sauvegardes (dumps), export de la liste, colonnes de la liste et style de l'apparence.</summary>
public sealed class BackupExportTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly CatalogDatabase _db;
    private readonly TitleRepository _titles;
    private readonly SettingsStore _settings;
    private readonly string _images;
    private readonly string _dataRoot;

    public BackupExportTests()
    {
        _dataRoot = Directory.CreateDirectory(Path.Combine(_temp.Path, "data")).FullName;
        _db = new CatalogDatabase(Path.Combine(_temp.Path, "catalogue", "cinedex.db"));
        _db.Initialize(_temp.Path);
        _titles = new TitleRepository(_db);
        _settings = new SettingsStore(_db);
        _images = Directory.CreateDirectory(Path.Combine(_temp.Path, "catalogue", "images", "ab")).Parent!.FullName;
        File.WriteAllText(Path.Combine(_images, "ab", "abcd.jpg"), "image");
        File.WriteAllText(Path.Combine(_dataRoot, "appearance.json"), "{}");
    }

    public void Dispose() => _temp.Dispose();

    private BackupService Service() =>
        new(new MaintenanceRepository(_db), _settings, "Mes films", _dataRoot, Path.Combine(_temp.Path, "backups"), _images);

    [Fact]
    public void A_dump_contains_what_was_chosen_and_old_ones_are_pruned()
    {
        _titles.Add(new NewTitle(TitleKind.Movie, "Heat", 1995));
        var service = Service();

        var full = service.CreateDump(new BackupSettings());
        using (var zip = ZipFile.OpenRead(full))
        {
            Assert.NotNull(zip.GetEntry("database/cinedex.db"));
            Assert.NotNull(zip.GetEntry("images/ab/abcd.jpg"));
            Assert.NotNull(zip.GetEntry("preferences/appearance.json"));
            Assert.NotNull(zip.GetEntry("manifest.json"));
        }

        var info = Assert.Single(service.List(service.DefaultFolder));
        Assert.Equal((true, true, true, 1), (info.HasDatabase, info.HasImages, info.HasPreferences, info.Titles));
        Assert.NotNull(service.LoadSettings().LastRunUtc);

        // Base seule ; trois sauvegardes au plus.
        var options = new BackupSettings { IncludeImages = false, IncludePreferences = false, Keep = 3 };
        for (var i = 0; i < 4; i++)
        {
            var path = service.CreateDump(options);
            File.Move(path, path.Replace(".zip", $"-{i}.zip", StringComparison.Ordinal)); // noms distincts dans la même seconde
        }

        service.CreateDump(options);
        Assert.Equal(3, service.List(service.DefaultFolder).Count);
        Assert.Throws<InvalidOperationException>(() => service.CreateDump(new BackupSettings { IncludeDatabase = false, IncludeImages = false, IncludePreferences = false }));
    }

    [Fact]
    public void Schedule_decides_when_a_dump_is_due()
    {
        var now = new DateTime(2026, 11, 2, 12, 0, 0, DateTimeKind.Utc);
        Assert.False(new BackupSettings().IsDue(now, atStartup: true));
        Assert.True(new BackupSettings { Schedule = BackupSchedule.AtStartup }.IsDue(now, atStartup: true));
        Assert.False(new BackupSettings { Schedule = BackupSchedule.AtStartup }.IsDue(now, atStartup: false));
        Assert.True(new BackupSettings { Schedule = BackupSchedule.Daily }.IsDue(now, false));
        Assert.False(new BackupSettings { Schedule = BackupSchedule.Weekly, LastRunUtc = now.AddDays(-3) }.IsDue(now, false));
        Assert.True(new BackupSettings { Schedule = BackupSchedule.Weekly, LastRunUtc = now.AddDays(-8) }.IsDue(now, false));

        new BackupSettings { Schedule = BackupSchedule.Monthly, Keep = 5, Folder = "D:\\Sauvegardes" }.Save(_settings);
        var loaded = BackupSettings.Load(_settings);
        Assert.Equal((BackupSchedule.Monthly, 5, "D:\\Sauvegardes"), (loaded.Schedule, loaded.Keep, loaded.Folder));
    }

    [Fact]
    public void Restore_replaces_the_database_and_adds_missing_images()
    {
        _titles.Add(new NewTitle(TitleKind.Movie, "Avant", 2000));
        var dump = Service().CreateDump(new BackupSettings { IncludePreferences = false });
        _titles.Add(new NewTitle(TitleKind.Movie, "Après", 2001));
        File.Delete(Path.Combine(_images, "ab", "abcd.jpg"));
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        var safety = BackupService.Restore(dump, _db.DatabasePath, _images, Path.Combine(_temp.Path, "backups"));

        Assert.True(File.Exists(safety));
        Assert.True(File.Exists(Path.Combine(_images, "ab", "abcd.jpg")));
        Assert.Equal(["Avant"], new TitleRepository(new CatalogDatabase(_db.DatabasePath)).ListAll().Select(t => t.Title));
    }

    [Theory]
    [InlineData("pas-sqlite")]
    [InlineData("tronquee")]
    [InlineData("trop-recente")]
    [InlineData("pas-cinedex")]
    public void Restore_refuses_an_unusable_database_and_leaves_the_catalog_untouched(string kind)
    {
        _titles.Add(new NewTitle(TitleKind.Movie, "En place", 2000));
        var good = Service().CreateDump(new BackupSettings { IncludePreferences = false, IncludeImages = false });
        var entry = Path.Combine(_temp.Path, "entree.db");
        using (var zip = ZipFile.OpenRead(good))
        {
            zip.GetEntry("database/cinedex.db")!.ExtractToFile(entry);
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        switch (kind)
        {
            case "pas-sqlite":
                File.WriteAllText(entry, "ceci n'est pas une base");
                break;
            case "tronquee":
                var bytes = File.ReadAllBytes(entry);
                File.WriteAllBytes(entry, bytes[..(bytes.Length / 2)]);
                break;
            case "trop-recente":
                using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={entry};Pooling=False"))
                {
                    connection.Open();
                    connection.Execute($"PRAGMA user_version = {CatalogDatabase.LatestSchemaVersion + 1};");
                }

                break;
            case "pas-cinedex":
                File.Delete(entry);
                using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={entry};Pooling=False"))
                {
                    connection.Open();
                    connection.Execute("CREATE TABLE autre (x INTEGER);");
                }

                break;
        }

        var dump = Path.Combine(_temp.Path, "piegee.zip");
        using (var zip = ZipFile.Open(dump, ZipArchiveMode.Create))
        {
            zip.CreateEntryFromFile(entry, "database/cinedex.db");
            zip.CreateEntry("images/zz/nouvelle.jpg").Open().Dispose();
        }

        var before = File.ReadAllBytes(_db.DatabasePath);
        var backups = Path.Combine(_temp.Path, "securite");

        var error = Assert.Throws<InvalidDataException>(() => BackupService.Restore(dump, _db.DatabasePath, _images, backups));

        Assert.Contains("n'a pas été modifié", error.Message, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(_db.DatabasePath));
        Assert.False(File.Exists(_db.DatabasePath + ".restore"));
        Assert.False(Directory.Exists(backups));
        Assert.False(File.Exists(Path.Combine(_images, "zz", "nouvelle.jpg")));
        Assert.Equal(["En place"], new TitleRepository(new CatalogDatabase(_db.DatabasePath)).ListAll().Select(t => t.Title));
    }

    [Fact]
    public void A_database_this_version_can_open_passes_the_check()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Assert.Null(CatalogDatabase.ProblemWith(_db.DatabasePath));
        Assert.NotNull(CatalogDatabase.ProblemWith(Path.Combine(_temp.Path, "absente.db")));
    }

    [Theory]
    [InlineData("=HYPERLINK(\"http://exemple.test\")", "'=HYPERLINK")]
    [InlineData("+33 rue", "'+33 rue")]
    [InlineData("-1", "'-1")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("Heat", "Heat")]
    public void Csv_and_tsv_cells_that_would_be_formulas_are_neutralised(string title, string expectedStart)
    {
        var id = _titles.Add(new NewTitle(TitleKind.Movie, title, 1995));
        var columns = ExportRepository.Columns.Where(c => c.Key is "title" or "year").ToList();
        var tsv = Path.Combine(_temp.Path, "films.tsv");

        new ExportRepository(_db).Export(tsv, ExportFormat.Tsv, columns, [id]);

        var cells = File.ReadAllLines(tsv)[1].Split('\t');
        Assert.StartsWith(expectedStart, cells[0], StringComparison.Ordinal);
        Assert.Equal("1995", cells[1]); // Les nombres écrits par le code restent des nombres.
    }

    [Fact]
    public void Export_writes_csv_tsv_and_xlsx_in_the_given_order()
    {
        var heat = _titles.Add(new NewTitle(TitleKind.Movie, "Heat", 1995));
        var ran = _titles.Add(new NewTitle(TitleKind.Movie, "Ran; le chaos", 1985));
        using (var connection = _db.Open())
        {
            connection.Execute("UPDATE title SET imdb_rating = 8.3 WHERE id = @heat;", new { heat });
        }

        var export = new ExportRepository(_db);
        var columns = ExportRepository.Columns.Where(c => c.Key is "title" or "year" or "imdb_rating" or "seen").ToList();

        var csv = Path.Combine(_temp.Path, "films.csv");
        Assert.Equal(2, export.Export(csv, ExportFormat.Csv, columns, [ran, heat]));
        var lines = File.ReadAllLines(csv);
        var separator = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ListSeparator;
        Assert.Equal(3, lines.Length);
        Assert.StartsWith(separator == ";" ? "\"Ran; le chaos\"" : "Ran; le chaos", lines[1], StringComparison.Ordinal);

        var tsv = Path.Combine(_temp.Path, "films.tsv");
        export.Export(tsv, ExportFormat.Tsv, columns, [heat]);
        Assert.Equal(4, File.ReadAllLines(tsv)[1].Split('\t').Length);

        var xlsx = Path.Combine(_temp.Path, "films.xlsx");
        export.Export(xlsx, ExportFormat.Xlsx, columns, [heat, ran]);
        using var zip = ZipFile.OpenRead(xlsx);
        using var reader = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        var sheet = reader.ReadToEnd();
        Assert.Contains("<v>1995</v>", sheet, StringComparison.Ordinal);
        Assert.Contains("<v>8.3</v>", sheet, StringComparison.Ordinal);
        Assert.Contains(">Heat<", sheet, StringComparison.Ordinal);
        Assert.True(sheet.IndexOf(">Heat<", StringComparison.Ordinal) < sheet.IndexOf(">Ran; le chaos<", StringComparison.Ordinal));
        Assert.Equal(["A", "Z", "AA", "AZ", "BA"], ((int[])[0, 25, 26, 51, 52]).Select(ExportRepository.ColumnName));
    }

    [Fact]
    public void List_columns_compose_the_subtitle_and_are_remembered()
    {
        var title = new TitleSummary(1, TitleKind.Series, "Twin Peaks", 1990, 50, null, true, false, false, Medium: "DVD") { Genres = "Drame" };

        Assert.Equal("1990 · Série · DVD · 50 min", new ListColumns().Subtitle(title).Replace("Series", "Série", StringComparison.Ordinal));
        var custom = new ListColumns { Hidden = new HashSet<ListColumn> { ListColumn.Medium, ListColumn.Runtime } };
        Assert.Equal("1990 · Série · Drame", custom.Subtitle(title));

        custom.Save(_settings);
        Assert.False(ListColumns.Load(_settings).Shows(ListColumn.Medium));
        Assert.True(ListColumns.Load(_settings).Shows(ListColumn.Genres));
        Assert.False(new ListColumns().Imdb);
    }

    [Fact]
    public void Appearance_style_is_remembered_with_the_theme()
    {
        Assert.Equal(new AppearanceStyle(), Appearance.LoadStyle(_dataRoot));
        Appearance.Save(_dataRoot, AppTheme.Dark);
        Appearance.SaveStyle(_dataRoot, new AppearanceStyle { Icons = IconSet.Duotone, Menu = MenuColor.Sage, Accent = AccentColor.Blue, Font = "Georgia" });
        Appearance.Save(_dataRoot, AppTheme.Light);

        var style = Appearance.LoadStyle(_dataRoot);
        Assert.Equal((IconSet.Duotone, MenuColor.Sage, AccentColor.Blue, "Georgia"), (style.Icons, style.Menu, style.Accent, style.Font));
        Assert.Equal(AppTheme.Light, Appearance.Load(_dataRoot));
    }

    [Fact]
    public void Every_icon_has_a_drawn_version_for_the_coherent_sets() =>
        Assert.All(Cinedex.App.Controls.Icon.AllKinds, kind => Assert.True(Cinedex.App.Controls.Icon.HasPath(kind), kind));

    [Fact]
    public void People_are_shown_with_the_person_icon_in_every_set()
    {
        Assert.Contains("person", Cinedex.App.Controls.Icon.AllKinds);
        Assert.True(File.Exists(Path.Combine(RepositoryRoot(), "src", "Cinedex.App", "Assets", "Icons", "person.png")), "person.png (jeu Buddha)");
        foreach (var view in new[] { "MainWindow", "PersonWindow" })
        {
            var xaml = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "Cinedex.App", "Views", view + ".axaml"));
            Assert.Contains("Kind=\"person\"", xaml, StringComparison.Ordinal);
        }
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Cinedex.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }
}
