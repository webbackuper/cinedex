using System.Diagnostics;
using Cinedex.App.ViewModels;
using Cinedex.Core;
using Cinedex.Core.Titles;
using Cinedex.Data;
using Dapper;

namespace Cinedex.Tests;

/// <summary>
/// La recherche classe par pertinence : titre exact, puis début de titre, puis titres qui contiennent les mots,
/// puis synopsis, puis générique. Sans casse ni accents. La liste passe en « Pertinence » pendant une recherche
/// et retrouve son tri ensuite.
/// </summary>
public sealed class SearchRelevanceTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly CatalogDatabase _db;
    private readonly TitleRepository _titles;

    public SearchRelevanceTests()
    {
        _db = new CatalogDatabase(Path.Combine(_temp.Path, "cinedex.db"));
        _db.Initialize(_temp.Path);
        _titles = new TitleRepository(_db);
    }

    public void Dispose() => _temp.Dispose();

    private long Add(string title, string? overview = null, string? original = null, string? alternative = null)
    {
        var id = _titles.Add(new NewTitle(TitleKind.Movie, title, 2000));
        _titles.Update(_titles.Get(id)! with { Overview = overview, OriginalTitle = original, AlternativeTitle = alternative });
        return id;
    }

    private void Credit(long titleId, string person)
    {
        using var connection = _db.Open();
        var personId = connection.ExecuteScalar<long>("INSERT INTO person (name) VALUES (@person) RETURNING id;", new { person });
        connection.Execute("INSERT INTO credit (title_id, person_id, role) VALUES (@titleId, @personId, 'actor');", new { titleId, personId });
    }

    private List<long> Search(string text, SortField sort = SortField.Relevance) =>
        _titles.Query(new TitleQuery(text, Sort: sort)).Select(t => t.Id).ToList();

    [Fact]
    public void Titles_come_first_then_the_overview_then_the_cast()
    {
        var byCast = Add("Aaa Collateral");
        Credit(byCast, "Heather Graham");
        var byOverview = Add("Abc Ronin", overview: "Un braquage qui tourne mal, dans la chaleur : heat.");
        var inTitle = Add("Ac The Heat");
        var byAlternative = Add("Ad Chaleur", alternative: "Heat wave");
        var prefix = Add("Heat 2");
        var exact = Add("Heat");
        Add("Zodiac", overview: "Rien à voir.");

        Assert.Equal([exact, prefix, byAlternative, inTitle, byOverview, byCast], Search("heat"));

        // Avec un autre tri choisi, les mêmes titres sont trouvés, dans l'ordre de ce tri.
        Assert.Equal([byCast, byOverview, inTitle, byAlternative, exact, prefix], Search("heat", SortField.Title));
    }

    [Fact]
    public void Case_and_accents_do_not_matter_and_every_word_counts()
    {
        var amelie = Add("Le Fabuleux Destin d'Amélie Poulain");
        var original = Add("Les Sept Samouraïs", original: "Shichinin no samurai");
        var other = Add("Amer", overview: "Le fabuleux destin d'un autre.");

        Assert.Equal([amelie, other], Search("FABULEUX destin"));
        Assert.Equal(amelie, Search("le fabuleux destin d amelie poulain")[0]);
        Assert.Equal([original], Search("samourais"));
        Assert.Equal([original], Search("shichinin"));
    }

    [Fact]
    public void The_cast_is_found_without_case_or_accents()
    {
        var volver = Add("Volver");
        Credit(volver, "Penélope Cruz");
        var dancer = Add("Dancer in the Dark");
        Credit(dancer, "Björk");
        var heat = Add("Heat");
        Credit(heat, "Al Pacino");

        Assert.Equal([volver], Search("Penelope"));
        Assert.Equal([volver], Search("penelope cruz"));
        Assert.Equal([volver], Search("PENÉLOPE"));
        Assert.Equal([volver], Search("lope cr"));
        Assert.Equal([dancer], Search("bjork"));
        Assert.Equal([heat], Search("pacino"));

        // Moins de 3 caractères : pas de trigramme, la recherche garde le LIKE (sans casse pour l'ASCII).
        Assert.Contains(heat, Search("Al"));

        // Des guillemets ou des opérateurs dans le texte ne cassent pas la recherche.
        Assert.Empty(Search("\"Cruz"));
        Assert.Empty(Search("cruz OR NOT"));

        // L'index suit les renommages et les suppressions.
        using (var connection = _db.Open())
        {
            connection.Execute("UPDATE person SET name = 'Penélope Cruz Sánchez' WHERE name = 'Penélope Cruz';");
        }

        Assert.Equal([volver], Search("cruz sanchez"));
        using (var connection = _db.Open())
        {
            connection.Execute("DELETE FROM credit WHERE person_id IN (SELECT id FROM person WHERE name = 'Björk'); DELETE FROM person WHERE name = 'Björk';");
        }

        Assert.Empty(Search("bjork"));
    }

    [Fact]
    public void One_letter_searches_the_titles_only_and_a_second_letter_adds_the_cast()
    {
        var heat = Add("Heat");
        Credit(heat, "Robert De Niro");
        var ronin = Add("Ronin");

        // « r » est dans presque tous les noms : une lettre seule ne cherche que les titres (début de mot).
        Assert.Equal([ronin], Search("r"));
        Assert.Equal([ronin, heat], Search("ro"));
    }

    [Fact]
    public void A_cancelled_list_read_stops_with_a_cancellation()
    {
        Add("Heat");
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.Throws<OperationCanceledException>(() => _titles.QueryCancellable(new TitleQuery("heat"), cancel.Token));
        Assert.Single(_titles.QueryCancellable(new TitleQuery("heat"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void The_list_switches_to_relevance_while_searching_and_restores_its_sort()
    {
        Add("Heat 2");
        var exact = Add("Heat");
        var vm = new MainWindowViewModel(_titles, new AppPaths(_temp.Path, isPortable: false), new MainWindowViewModelTests.FakeDialogs());
        vm.Load();
        vm.SelectedSort = vm.Sorts.Single(s => s.Value == SortField.Year);

        vm.SearchText = "heat";
        Assert.Equal(SortField.Relevance, vm.SelectedSort.Value);
        Assert.Equal(exact, vm.Titles[0].Id);

        vm.SearchText = string.Empty;
        Assert.Equal(SortField.Year, vm.SelectedSort.Value);

        // Un tri choisi pendant la recherche reste après elle.
        vm.SearchText = "heat";
        vm.SelectedSort = vm.Sorts.Single(s => s.Value == SortField.Title);
        vm.SearchText = string.Empty;
        Assert.Equal(SortField.Title, vm.SelectedSort.Value);
    }

    [Fact]
    public void Searching_ten_thousand_titles_stays_fast()
    {
        using (var connection = _db.Open())
        using (var transaction = connection.BeginTransaction())
        {
            for (var i = 0; i < 10_000; i++)
            {
                connection.Execute(
                    "INSERT INTO title (kind, title, sort_title, year, overview) VALUES ('movie', @title, @title, 2000, @overview);",
                    new { title = $"Film {i} {(i % 97 == 0 ? "Heat" : "Ronin")}", overview = i % 13 == 0 ? "Une histoire de heat." : "Une histoire." },
                    transaction);
            }

            transaction.Commit();
        }

        Search("heat");
        var watch = Stopwatch.StartNew();
        var found = Search("heat");
        watch.Stop();

        Assert.True(found.Count > 800);
        Assert.True(watch.ElapsedMilliseconds < 1500, $"{watch.ElapsedMilliseconds} ms");
    }
}
