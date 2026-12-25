using System.Text.RegularExpressions;
using Cinedex.Core.Titles;
using Cinedex.Data;
using Dapper;

namespace Cinedex.Tests;

/// <summary>
/// Plans d'exécution de la liste principale, figés. Les budgets de temps de <see cref="PerformanceTests"/> ne
/// voient qu'un facteur 10, parce que la vitesse d'un poste partagé varie d'un facteur 3. Un plan, lui, ne varie
/// pas : un index perdu ou une sous-requête qui se met à parcourir une table entière se voit ici à coup sûr.
/// </summary>
public sealed partial class QueryPlanTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly CatalogDatabase _db;

    public QueryPlanTests()
    {
        _db = new CatalogDatabase(Path.Combine(_temp.Path, "cinedex.db"));
        _db.Initialize(_temp.Path);
        CatalogSeeder.Seed(_db, 300);
    }

    public void Dispose() => _temp.Dispose();

    public static TheoryData<string, QuickFilter, SortField, string?> Queries()
    {
        var data = new TheoryData<string, QuickFilter, SortField, string?>();
        foreach (var filter in Enum.GetValues<QuickFilter>())
        {
            data.Add($"filtre {filter}", filter, SortField.Title, null);
        }

        foreach (var sort in Enum.GetValues<SortField>().Where(s => s is not SortField.ListOrder and not SortField.Relevance))
        {
            data.Add($"tri {sort}", QuickFilter.All, sort, null);
        }

        data.Add("recherche longue, pertinence", QuickFilter.All, SortField.Relevance, "retour");
        data.Add("recherche courte, pertinence", QuickFilter.All, SortField.Relevance, "re");
        data.Add("recherche longue, titre", QuickFilter.All, SortField.Title, "retour");
        return data;
    }

    /// <summary>
    /// Seul <c>title</c> (alias t) est parcouru en entier, ce qui est attendu pour une liste ; tout le reste passe par
    /// un index du schéma (jamais un index automatique, reconstruit à chaque requête). Exceptions connues : les index plein texte (tables virtuelles), json_each, et, pour une recherche de
    /// moins de 3 caractères, l'index couvrant des noms (trop court pour les trigrammes : LIKE).
    /// Arbres temporaires : au plus deux, le MediaID (group_concat DISTINCT) et le tri.
    /// </summary>
    [Theory]
    [MemberData(nameof(Queries))]
    public void The_main_list_never_scans_a_table_other_than_title(string label, QuickFilter filter, SortField sort, string? text)
    {
        var plan = Plan(new TitleQuery(text, filter, sort));

        // Un index automatique est construit à chaque exécution : c'est le signe d'un index manquant.
        var scans = plan.Where(line => line.StartsWith("SCAN ", StringComparison.Ordinal))
            .Where(line => !AllowedScan().IsMatch(line))
            .Concat(plan.Where(line => line.Contains("AUTOMATIC", StringComparison.Ordinal)))
            .ToList();
        Assert.True(scans.Count == 0, $"{label} : parcours complet inattendu : {string.Join(" | ", scans)}");

        var temporary = plan.Count(line => line.StartsWith("USE TEMP B-TREE", StringComparison.Ordinal));
        Assert.True(temporary <= 2, $"{label} : {temporary} arbres temporaires : {string.Join(" | ", plan.Where(l => l.StartsWith("USE TEMP", StringComparison.Ordinal)))}");
    }

    /// <summary>Tri par titre puis année (migration 0015) : lu dans l'index, sans arbre temporaire pour le tri.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Sorting_by_title_reads_the_title_and_year_index(bool descending)
    {
        var plan = Plan(new TitleQuery(null, QuickFilter.All, SortField.Title, descending));

        Assert.Contains(plan, line => line.StartsWith("SCAN t USING INDEX ix_title_sort_year", StringComparison.Ordinal));
        Assert.DoesNotContain(plan, line => line.Contains("FOR LAST TERM OF ORDER BY", StringComparison.Ordinal) || line == "USE TEMP B-TREE FOR ORDER BY");
    }

    private List<string> Plan(TitleQuery query)
    {
        var (sql, parameters, _) = TitleRepository.Build(query);
        using var connection = _db.Open();
        TitleRepository.RegisterFold(connection);
        return [.. connection.Query<(long Id, long Parent, long NotUsed, string Detail)>("EXPLAIN QUERY PLAN " + sql, parameters).Select(row => row.Detail)];
    }

    [GeneratedRegex(@"^SCAN (t( |$)|\w+ VIRTUAL TABLE|json_each|p USING COVERING INDEX ix_person_name)")]
    private static partial Regex AllowedScan();
}
