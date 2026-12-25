using System.IO.Compression;
using Cinedex.App.ViewModels;
using Cinedex.Core.Titles;
using Cinedex.Data;
using Dapper;

namespace Cinedex.Tests;

/// <summary>
/// Import de l'historique Letterboxd : lecture de l'export, aperçu des correspondances, import qui ne fait
/// qu'ajouter (deux passages = un seul), rapport des lignes non rapprochées, annulation.
/// </summary>
public sealed class LetterboxdImportTests : IDisposable
{
    private const string DiaryCsv = """
        Date,Name,Year,Letterboxd URI,Rating,Rewatch,Tags,Watched Date
        2024-01-03,Heat,1995,https://boxd.it/a1,4.5,,,2024-01-02
        2024-06-10,Heat,1995,https://boxd.it/a2,5,Yes,"polar, nuit",2024-06-09
        2024-02-01,Alien,1979,https://boxd.it/a3,4,,,2024-02-01
        2024-03-01,"Crouching Tiger, Hidden Dragon",2000,https://boxd.it/a4,,,,2024-03-01
        2024-04-01,Les Misérables,2012,https://boxd.it/a5,3,,,2024-04-01
        2024-05-01,Film Inconnu,1999,https://boxd.it/a6,2,,,2024-05-01
        """;

    private const string WatchedCsv = """
        Date,Name,Year,Letterboxd URI
        2023-12-01,Heat,1995,https://boxd.it/f1
        2023-12-01,Ran,1985,https://boxd.it/f2
        2023-12-01,Film Inconnu,1999,https://boxd.it/f3
        """;

    private const string RatingsCsv = """
        Date,Name,Year,Letterboxd URI,Rating
        2024-06-10,Heat,1995,https://boxd.it/f1,5
        2024-02-01,Alien,1979,https://boxd.it/f4,4
        2024-02-01,Ran,1985,https://boxd.it/f2,4.5
        """;

    private readonly TempDirectory _temp = new();
    private readonly CatalogDatabase _db;
    private readonly TitleRepository _titles;
    private readonly long _heat;
    private readonly long _alien;
    private readonly long _ran;

    public LetterboxdImportTests()
    {
        _db = new CatalogDatabase(Path.Combine(_temp.Path, "cinedex.db"));
        _db.Initialize(_temp.Path);
        _titles = new TitleRepository(_db);
        _heat = _titles.Add(new NewTitle(TitleKind.Movie, "Heat", 1995));
        _alien = _titles.Add(new NewTitle(TitleKind.Movie, "Alien, le huitième passager", 1979, "Alien"));
        _ran = _titles.Add(new NewTitle(TitleKind.Movie, "Ran", 1985));
        _titles.Add(new NewTitle(TitleKind.Movie, "Tigre et Dragon", 2000, "Crouching Tiger, Hidden Dragon"));
        _titles.Add(new NewTitle(TitleKind.Movie, "Les Misérables", 2012));
        _titles.Add(new NewTitle(TitleKind.Movie, "Les Misérables", 2012, "Les Miserables"));

        // Ran est déjà noté dans Cinedex : sa note est gardée.
        _titles.Update(_titles.Get(_ran)! with { UserRating = 7 });
    }

    public void Dispose() => _temp.Dispose();

    private string Export(bool withRatings = true)
    {
        var path = Path.Combine(_temp.Path, "letterboxd-export.zip");
        File.Delete(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        Add(zip, "diary.csv", DiaryCsv);
        Add(zip, "watched.csv", WatchedCsv);
        if (withRatings)
        {
            Add(zip, "ratings.csv", RatingsCsv);
        }

        Add(zip, "reviews.csv", "Date,Name,Year,Letterboxd URI,Rating,Rewatch,Review,Tags,Watched Date\n");
        Add(zip, "deleted/diary.csv", "Date,Name,Year,Letterboxd URI,Rating,Rewatch,Tags,Watched Date\n2020-01-01,Ran,1985,x,1,,,2020-01-01\n");
        return path;

        static void Add(ZipArchive zip, string name, string text)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new System.Text.UTF8Encoding(true));
            writer.Write(text.Replace("\r\n", "\n", StringComparison.Ordinal));
        }
    }

    private int Viewings(long id)
    {
        using var connection = _db.Open();
        return connection.ExecuteScalar<int>("SELECT count(*) FROM viewing WHERE title_id = @id;", new { id });
    }

    [Fact]
    public void Csv_fields_keep_their_commas_quotes_and_line_breaks()
    {
        var rows = Csv.Parse("a,b,c\r\n\"x, y\",\"il dit \"\"oui\"\"\",\"deux\nlignes\"\r\n,,\n");
        Assert.Equal(3, rows.Count);
        Assert.Equal(["x, y", "il dit \"oui\"", "deux\nlignes"], rows[1]);
        Assert.Equal(["", "", ""], rows[2]);
    }

    [Fact]
    public void The_export_gives_dated_viewings_undated_ones_and_ratings_out_of_ten()
    {
        var export = LetterboxdExport.Read(Export());

        Assert.Equal(["diary.csv", "ratings.csv", "watched.csv"], export.Files);
        Assert.Empty(export.Rejected);

        // Journal d'abord (6 lignes, datées à midi UTC du jour vu), puis les vus sans date (3).
        Assert.Equal(9, export.Viewings.Count);
        var first = export.Viewings[0];
        Assert.Equal(("Heat", 1995), (first.Name, first.Year));
        Assert.Equal(new DateTimeOffset(2024, 1, 2, 12, 0, 0, TimeSpan.Zero), first.WatchedAt);
        Assert.Equal("Crouching Tiger, Hidden Dragon", export.Viewings[3].Name);
        Assert.All(export.Viewings.Skip(6), v => Assert.Null(v.WatchedAt));

        // ratings.csv (sur 10) ; à défaut, la note la plus récente du journal.
        var ratings = export.Ratings.ToDictionary(r => r.Name, r => r.Rating);
        Assert.Equal(10, ratings["Heat"]);
        Assert.Equal(9, ratings["Ran"]);
        Assert.Equal(8, ratings["Alien"]);
        Assert.Equal(6, ratings["Les Misérables"]);
        Assert.Equal(4, ratings["Film Inconnu"]);
        Assert.False(ratings.ContainsKey("Crouching Tiger, Hidden Dragon"));
    }

    [Fact]
    public async Task Preview_then_import_adds_only_once_keeps_existing_ratings_and_reports_the_rest()
    {
        var vm = new LetterboxdImportViewModel(new ViewingImportRepository(_db));
        await vm.LoadAsync(Export());

        // Aperçu : rien d'écrit.
        Assert.True(vm.HasPreview);
        Assert.Equal(0, Viewings(_heat));
        Assert.Equal(
            ["Heat", "Heat", "Alien, le huitième passager", "Tigre et Dragon", "Ran"],
            vm.ToAdd.Select(m => m.Title));
        Assert.Equal(["Heat", "Alien, le huitième passager"], vm.RatingsToSet.Select(m => m.Title));

        // Ran : « vu » sans date ajouté ; sa note 7 est gardée, la 9 de Letterboxd signalée.
        Assert.Contains(vm.AlreadyPresent, line => line.Contains("Ran", StringComparison.Ordinal) && line.Contains('7'));

        // Non rapprochés : deux « Les Misérables » de 2012 (jamais au hasard), un film absent ; une ligne chacun.
        Assert.Equal(2, vm.Unmatched.Count);
        var report = vm.UnmatchedReport();
        Assert.Contains("Les Misérables (2012)\tPlusieurs films ont ce titre et cette année", report, StringComparison.Ordinal);
        Assert.Contains("Film Inconnu (1999)\tAucun film du catalogue ne correspond", report, StringComparison.Ordinal);

        Assert.True(vm.ApplyCommand.CanExecute(null));
        vm.ApplyCommand.Execute(null);
        Assert.True(vm.Changed);
        Assert.Equal(2, Viewings(_heat));
        Assert.Equal(1, Viewings(_alien));
        Assert.Equal(1, Viewings(_ran));
        Assert.Equal(10, _titles.Get(_heat)!.UserRating);
        Assert.Equal(8, _titles.Get(_alien)!.UserRating);
        Assert.Equal(7, _titles.Get(_ran)!.UserRating);

        // Deuxième import du même fichier : rien à ajouter, rien d'écrit.
        var before = DatabaseDump.Of(_db);
        var again = new LetterboxdImportViewModel(new ViewingImportRepository(_db));
        await again.LoadAsync(Export());
        Assert.Empty(again.ToAdd);
        Assert.Empty(again.RatingsToSet);
        Assert.False(again.ApplyCommand.CanExecute(null));
        DatabaseDump.AssertSame(before, DatabaseDump.Of(_db));
    }

    [Fact]
    public async Task The_import_is_undone_like_the_other_bulk_operations()
    {
        var undo = new UndoJournal(_db);
        var before = DatabaseDump.Of(_db);
        var vm = new LetterboxdImportViewModel(new ViewingImportRepository(_db), undo);
        await vm.LoadAsync(Export());
        vm.ApplyCommand.Execute(null);
        Assert.Equal(2, Viewings(_heat));

        Assert.StartsWith("Import Letterboxd", undo.Latest()!.Label, StringComparison.Ordinal);
        Assert.True(undo.UndoLatest().Done);
        DatabaseDump.AssertSame(before, DatabaseDump.Of(_db));
    }

    [Fact]
    public async Task A_single_csv_is_recognized_by_its_header_and_a_wrong_file_is_refused()
    {
        var diary = Path.Combine(_temp.Path, "mon-journal.csv");
        File.WriteAllText(diary, DiaryCsv);
        var export = LetterboxdExport.Read(diary);
        Assert.Equal(["diary.csv"], export.Files);
        Assert.Equal(6, export.Viewings.Count);

        var empty = Path.Combine(_temp.Path, "autre.zip");
        using (var zip = ZipFile.Open(empty, ZipArchiveMode.Create))
        {
            zip.CreateEntry("profile.csv");
        }

        var vm = new LetterboxdImportViewModel(new ViewingImportRepository(_db));
        await vm.LoadAsync(empty);
        Assert.False(vm.HasPreview);
        Assert.StartsWith("Export illisible", vm.Status, StringComparison.Ordinal);
    }
}
