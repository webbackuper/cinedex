using System.IO.Compression;
using Cinedex.Core.Titles;
using Cinedex.Data;
using Dapper;

namespace Cinedex.Tests;

/// <summary>
/// Les champs de fiche ajoutés à l'export : le pays (et les langues parlées) s'exportent en noms, pas en
/// codes ; les notes TMDb, Metacritic et Rotten Tomatoes, le studio et la certification sont proposés aussi.
/// </summary>
public sealed class ExportCountryTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly CatalogDatabase _db;
    private readonly TitleRepository _titles;

    public ExportCountryTests()
    {
        _db = new CatalogDatabase(Path.Combine(_temp.Path, "cinedex.db"));
        _db.Initialize(_temp.Path);
        _titles = new TitleRepository(_db);
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Country_codes_become_names_and_unknown_codes_stay_as_they_are()
    {
        Assert.Null(ExportRepository.CountryNames(null));
        Assert.Null(ExportRepository.CountryNames("  "));
        Assert.Equal(TitleText.CountryName("FR"), ExportRepository.CountryNames("FR"));
        Assert.NotEqual("FR", ExportRepository.CountryNames("FR"));
        Assert.Equal($"{TitleText.CountryName("FR")}, {TitleText.CountryName("US")}", ExportRepository.CountryNames("FR, US"));
        Assert.Equal("XX", ExportRepository.CountryNames("XX"));
        Assert.Equal($"{TitleText.LanguageName("fr")}, {TitleText.LanguageName("en")}", ExportRepository.LanguageNames("fr, en"));
    }

    [Fact]
    public void The_new_record_fields_are_offered_but_not_checked_by_default()
    {
        foreach (var key in new[] { "countries", "spoken_languages", "studio", "certification", "tmdb_rating", "metascore", "tomatometer" })
        {
            var column = Assert.Single(ExportRepository.Columns, c => c.Key == key);
            Assert.False(column.IsDefault);
        }

        Assert.Equal(ExportRepository.Columns.Count, ExportRepository.Columns.Select(c => c.Key).Distinct().Count());
    }

    [Fact]
    public void Countries_and_ratings_reach_csv_tsv_and_xlsx()
    {
        var heat = _titles.Add(new NewTitle(TitleKind.Movie, "Heat", 1995));
        var ran = _titles.Add(new NewTitle(TitleKind.Movie, "Ran", 1985));
        using (var connection = _db.Open())
        {
            connection.Execute(
                "UPDATE title SET countries = 'FR, JP', tmdb_rating = 7.9, metascore = 96, tomatometer = 100, studio = 'Herald Ace', certification = 'Tous publics' WHERE id = @ran;",
                new { ran });
        }

        var export = new ExportRepository(_db);
        var columns = ExportRepository.Columns.Where(c => c.Key is "title" or "countries" or "tmdb_rating" or "metascore" or "tomatometer" or "studio" or "certification").ToList();
        var names = $"{TitleText.CountryName("FR")}, {TitleText.CountryName("JP")}";

        var rows = export.Rows(columns, [ran, heat]);
        Assert.Equal(names, rows[0][1]);
        Assert.Null(rows[1][1]);

        var csv = Path.Combine(_temp.Path, "films.csv");
        export.Export(csv, ExportFormat.Csv, columns, [ran, heat]);
        Assert.Contains(names, File.ReadAllText(csv), StringComparison.Ordinal);
        Assert.DoesNotContain("FR, JP", File.ReadAllText(csv), StringComparison.Ordinal);

        var tsv = Path.Combine(_temp.Path, "films.tsv");
        export.Export(tsv, ExportFormat.Tsv, columns, [ran]);
        var line = File.ReadAllLines(tsv)[1].Split('\t');
        Assert.Equal(7, line.Length);
        Assert.Equal(names, line[1].Trim('"'));
        Assert.Contains("Herald Ace", line);

        var xlsx = Path.Combine(_temp.Path, "films.xlsx");
        export.Export(xlsx, ExportFormat.Xlsx, columns, [ran, heat]);
        using var zip = ZipFile.OpenRead(xlsx);
        using var reader = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        var sheet = reader.ReadToEnd();
        Assert.Contains("<v>96</v>", sheet, StringComparison.Ordinal);
        Assert.Contains("<v>7.9</v>", sheet, StringComparison.Ordinal);
        Assert.Contains(System.Security.SecurityElement.Escape(names), sheet, StringComparison.Ordinal);
    }
}
