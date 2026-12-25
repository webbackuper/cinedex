using System.Diagnostics;
using Cinedex.Core.Titles;
using Cinedex.Data;

namespace Cinedex.Tests;

/// <summary>
/// Catalogue de 12 000 films : les requêtes de la liste principale doivent rester rapides. Les temps mesurés
/// sont écrits dans la sortie du test ; ce sont eux qui renseignent. Les budgets, eux, sont volontairement
/// très larges : une machine d'intégration continue partagée s'arrête parfois une seconde ou deux, et faire
/// échouer la construction là-dessus ne dit rien. Ils ne sont là que pour attraper une régression d'un ordre
/// de grandeur, pas pour mesurer.
/// </summary>
public sealed class PerformanceTests : IClassFixture<PerformanceTests.BigCatalog>
{
    public const int Titles = 12_000;

    private readonly BigCatalog _catalog;

    public PerformanceTests(BigCatalog catalog) => _catalog = catalog;

    public sealed class BigCatalog : IDisposable
    {
        private readonly TempDirectory _temp = new();

        public BigCatalog()
        {
            Database = new CatalogDatabase(Path.Combine(_temp.Path, "cinedex.db"));
            Database.Initialize(_temp.Path);
            CatalogSeeder.Seed(Database, Titles);
            // CINEDEX_PERF_DB=<dossier> : garde une copie du catalogue généré (analyse des requêtes, captures).
            if (Environment.GetEnvironmentVariable("CINEDEX_PERF_DB") is { Length: > 0 } copy)
            {
                using var connection = Database.Open();
                Database.BackupTo(connection, copy, "perf");
            }
        }

        public CatalogDatabase Database { get; }

        public void Dispose() => _temp.Dispose();
    }

    /// <summary>Temps mesurés : sortie du test, et fichier désigné par CINEDEX_PERF_LOG s'il est défini.</summary>
    private static void Report(string line)
    {
        TestContext.Current.SendDiagnosticMessage(line);
        if (Environment.GetEnvironmentVariable("CINEDEX_PERF_LOG") is { Length: > 0 } log)
        {
            File.AppendAllText(log, line + Environment.NewLine);
        }
    }

    private static long Time(Action action)
    {
        action(); // Premier passage : caches de SQLite et de .NET.
        var watch = Stopwatch.StartNew();
        action();
        return watch.ElapsedMilliseconds;
    }

    [Theory]
    [InlineData(QuickFilter.All, SortField.Title, null, 5000)]
    [InlineData(QuickFilter.All, SortField.Year, null, 5000)]
    [InlineData(QuickFilter.All, SortField.Number, null, 5000)]
    [InlineData(QuickFilter.Seen, SortField.Title, null, 5000)]
    [InlineData(QuickFilter.HighDefinition, SortField.Title, null, 5000)]
    [InlineData(QuickFilter.UltraHighDefinition, SortField.Title, null, 5000)]
    [InlineData(QuickFilter.Loaned, SortField.Title, null, 3000)]
    [InlineData(QuickFilter.All, SortField.Title, "retour", 3000)]
    public void Main_list_queries_stay_fast(QuickFilter filter, SortField sort, string? text, int budgetMs)
    {
        var titles = new TitleRepository(_catalog.Database);
        IReadOnlyList<TitleSummary> result = [];
        var elapsed = Time(() => result = titles.Query(new TitleQuery(text, filter, sort)));

        Report($"{filter} / {sort} / {text ?? "-"} : {result.Count} titres en {elapsed} ms");
        Assert.NotEmpty(result);
        Assert.True(elapsed < budgetMs, $"{elapsed} ms (budget {budgetMs} ms)");
    }

    /// <summary>
    /// Mémoire allouée par ligne de la liste : bien plus stable que le temps d'un poste à l'autre (le même code a
    /// varié d'un facteur 3 en durée), elle trahit une régression d'un facteur 2 qu'un budget de temps laisse passer.
    /// Mesuré à la mise en place : 1 171 octets par ligne pour la liste (fiche, affiche, MediaID, genres), 2 755 pour
    /// une recherche courte triée par pertinence (textes repliés pour les paliers). Budgets : un peu moins du double.
    /// </summary>
    [Theory]
    [InlineData(QuickFilter.All, SortField.Title, null, 2048)]
    [InlineData(QuickFilter.All, SortField.Year, null, 2048)]
    [InlineData(QuickFilter.All, SortField.Relevance, "re", 5120)]
    public void Main_list_allocations_per_row_stay_bounded(QuickFilter filter, SortField sort, string? text, long budgetPerRow)
    {
        var titles = new TitleRepository(_catalog.Database);
        var query = new TitleQuery(text, filter, sort);
        titles.Query(query); // Premier passage : caches.
        var before = GC.GetAllocatedBytesForCurrentThread();
        var rows = titles.Query(query);
        var perRow = (GC.GetAllocatedBytesForCurrentThread() - before) / Math.Max(1, rows.Count);

        Report($"Allocations {filter} / {sort} / {text ?? "-"} : {perRow} octets par ligne ({rows.Count} lignes)");
        Assert.NotEmpty(rows);
        Assert.True(perRow < budgetPerRow, $"{perRow} octets par ligne (budget {budgetPerRow})");
    }

    /// <summary>
    /// « Vous aimerez aussi » se calcule à chaque ouverture de fiche, donc sur le chemin du clic : il doit
    /// rester imperceptible. C'est la mesure qui décide s'il faut un jour une table de similarité calculée
    /// à l'avance ; tant qu'elle passe largement, la requête directe suffit.
    /// </summary>
    [Fact]
    public void Recommendations_stay_fast_enough_to_run_on_every_card()
    {
        var recommendations = new RecommendationRepository(_catalog.Database);
        IReadOnlyList<Recommendation> found = [];
        var elapsed = Time(() => found = recommendations.For(Titles / 2));

        Report($"Vous aimerez aussi : {found.Count} suggestion(s) en {elapsed} ms");
        Assert.True(elapsed < 2000, $"recommandations {elapsed} ms");
    }

    [Fact]
    public void Statistics_and_duplicates_stay_fast()
    {
        var statistics = Time(() => new StatisticsRepository(_catalog.Database).Compute());
        var duplicates = Time(() => new MaintenanceRepository(_catalog.Database).FindDuplicateTitles());
        Report($"Statistiques {statistics} ms, doublons {duplicates} ms");
        Assert.True(statistics < 8000, $"statistiques {statistics} ms");
        Assert.True(duplicates < 8000, $"doublons {duplicates} ms");
    }

    /// <summary>
    /// Recherche à la frappe : la liste est reconstruite à chaque pause de saisie. Le coût mesuré ici est celui
    /// du chemin complet (requête puis préparation des lignes), celui que subit l'interface.
    /// </summary>
    [Theory]
    [InlineData("r")]
    [InlineData("re")]
    [InlineData("ret")]
    [InlineData("retour")]
    public void Typing_a_search_stays_responsive(string text)
    {
        var titles = new TitleRepository(_catalog.Database);
        var images = new ImageStore(_catalog.Database, Path.Combine(Path.GetTempPath(), "cinedex-bench-images"));
        IReadOnlyList<TitleSummary> rows = [];

        var elapsed = Time(() => rows =
        [
            .. titles.Query(new TitleQuery(text, QuickFilter.All, SortField.Title))
                .Select(t => t with { PosterPath = t.PosterRelativePath is { } p ? images.PathInside(p) : null }),
        ]);

        Report($"Frappe « {text} » : {rows.Count} titres préparés en {elapsed} ms");
        Assert.True(elapsed < 2000, $"{elapsed} ms pour « {text} » ({rows.Count} titres)");
    }

}
