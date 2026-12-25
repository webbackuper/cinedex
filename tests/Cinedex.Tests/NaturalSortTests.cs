using Cinedex.Core.Titles;
using Cinedex.Data;
using Dapper;

namespace Cinedex.Tests;

/// <summary>Tri naturel (FON-07) : « Rocky 2 » avant « Rocky 10 », sur la clé de tri et dans les catalogues existants.</summary>
public sealed class NaturalSortTests
{
    [Theory]
    [InlineData("Rocky 2", "ROCKY 000002")]
    [InlineData("Rocky 10", "ROCKY 000010")]
    [InlineData("2001 : l'odyssée de l'espace", "002001 : L'ODYSSEE DE L'ESPACE")]
    [InlineData("007 Spectre", "000007 SPECTRE")]
    [InlineData("Ocean's 0", "OCEAN'S 000000")]
    [InlineData("Le Cinquième Élément", "CINQUIEME ELEMENT")]
    [InlineData("Apollo 13", "APOLLO 000013")]
    public void Numbers_are_padded_in_the_key(string title, string expected)
    {
        Assert.Equal(expected, SortTitle.Compute(title));
    }

    [Fact]
    public void Titles_sort_by_the_value_of_their_numbers()
    {
        string[] titles = ["Saw 10", "Rocky 10", "Saw 2", "Rocky", "Rocky 2", "Rocky II", "Amour Amour 10364", "Amour Amour 1032", "Amour Amour 1064", "2046", "300", "9"];
        var sorted = titles.OrderBy(t => SortTitle.Compute(t), StringComparer.Ordinal).ToList();
        Assert.Equal(
            ["9", "300", "2046", "Amour Amour 1032", "Amour Amour 1064", "Amour Amour 10364", "Rocky", "Rocky 2", "Rocky 10", "Rocky II", "Saw 2", "Saw 10"],
            sorted);
    }

    [Fact]
    public void An_existing_catalog_gets_its_keys_recomputed_on_upgrade()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "cinedex.db");
        var db = new CatalogDatabase(path);
        db.Initialize(temp.Path);
        var titles = new TitleRepository(db);
        foreach (var t in new[] { "Rocky 10", "Rocky 2", "Heat" })
        {
            titles.Add(new NewTitle(TitleKind.Movie, t, 1990));
        }

        using (var connection = db.Open())
        {
            // État d'un catalogue en schéma 18 : clés à l'ancienne (sans zéros).
            connection.Execute("UPDATE title SET sort_title = upper(title);");
            connection.Execute("INSERT INTO collection (name, sort_key) VALUES ('Rocky 2 Collection', 'ROCKY 2 COLLECTION');");
            connection.Execute("PRAGMA user_version = 18;");
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var upgraded = new CatalogDatabase(path);
        upgraded.Initialize(temp.Path);

        using var check = upgraded.Open();
        Assert.Equal(CatalogDatabase.LatestSchemaVersion, check.ExecuteScalar<int>("PRAGMA user_version;"));
        Assert.Equal(["Heat", "Rocky 2", "Rocky 10"], check.Query<string>("SELECT title FROM title ORDER BY sort_title, year;"));
        Assert.Equal("ROCKY 000002 COLLECTION", check.ExecuteScalar<string>("SELECT sort_key FROM collection;"));
        Assert.Equal("ok", check.ExecuteScalar<string>("PRAGMA integrity_check;"));

        // La fonction ne sert qu'aux migrations : rien dans le schéma ne l'appelle.
        Assert.Equal(0, check.ExecuteScalar<long>("SELECT count(*) FROM sqlite_master WHERE sql LIKE '%cinedex_sort_key%';"));
    }
}
