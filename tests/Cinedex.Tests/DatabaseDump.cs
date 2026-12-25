using System.Globalization;
using Cinedex.Data;
using Dapper;

namespace Cinedex.Tests;

/// <summary>Toute la base, table par table, lignes triées (sans les tables de l'annulation) : pour comparer deux états.</summary>
internal static class DatabaseDump
{
    public static Dictionary<string, List<string>> Of(CatalogDatabase database)
    {
        using var connection = database.Open();
        var tables = connection.Query<string>(
            "SELECT name FROM sqlite_schema WHERE type = 'table' AND name NOT LIKE 'sqlite\\_%' ESCAPE '\\' AND name NOT LIKE 'undo\\_%' ESCAPE '\\' AND name NOT LIKE '%\\_fts\\_%' ESCAPE '\\' ORDER BY name;")
            .ToList();
        var dump = new Dictionary<string, List<string>>();
        foreach (var table in tables)
        {
            var virtualTable = connection.ExecuteScalar<string>("SELECT sql FROM sqlite_schema WHERE name = @table;", new { table })!.StartsWith("CREATE VIRTUAL", StringComparison.Ordinal);
            dump[table] = connection.Query($"SELECT {(virtualTable ? "rowid AS r, " : string.Empty)}* FROM \"{table}\";")
                .Select(r => string.Join("|", ((IDictionary<string, object?>)r).Select(kv => kv.Key + "=" + Convert.ToString(kv.Value, CultureInfo.InvariantCulture))))
                .Order(StringComparer.Ordinal)
                .ToList();
        }

        return dump;
    }

    public static void AssertSame(Dictionary<string, List<string>> expected, Dictionary<string, List<string>> actual)
    {
        Assert.Equal(expected.Keys, actual.Keys);
        foreach (var (table, rows) in expected)
        {
            var extra = actual[table].Except(rows).Take(2);
            var missing = rows.Except(actual[table]).Take(2);
            Assert.True(rows.SequenceEqual(actual[table]), $"Table {table} : {rows.Count} ligne(s) avant, {actual[table].Count} après. En trop : {string.Join(" ; ", extra)}. Manquantes : {string.Join(" ; ", missing)}.");
        }
    }
}
