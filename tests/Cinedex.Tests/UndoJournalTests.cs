using Cinedex.Core.Titles;
using Cinedex.Data;
using Dapper;

namespace Cinedex.Tests;

/// <summary>
/// Annulation des opérations en masse : l'état d'avant revient exactement (toute la base comparée, hors
/// tables de l'annulation), et l'annulation est refusée sans rien changer quand les titres ont bougé depuis.
/// </summary>
public sealed class UndoJournalTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly CatalogDatabase _db;
    private readonly TitleRepository _titles;
    private readonly UndoJournal _undo;

    public UndoJournalTests()
    {
        _db = new CatalogDatabase(Path.Combine(_temp.Path, "cinedex.db"));
        _db.Initialize(_temp.Path);
        CatalogSeeder.Seed(_db, 600, people: 400);
        _titles = new TitleRepository(_db);
        _undo = new UndoJournal(_db);
    }

    public void Dispose() => _temp.Dispose();

    private List<long> FirstIds(int count)
    {
        using var connection = _db.Open();
        return connection.Query<long>("SELECT id FROM title ORDER BY id LIMIT @count;", new { count }).ToList();
    }

    private Dictionary<string, List<string>> Dump() => DatabaseDump.Of(_db);

    private static void AssertSame(Dictionary<string, List<string>> expected, Dictionary<string, List<string>> actual) => DatabaseDump.AssertSame(expected, actual);

    private sealed class Steps : IProgress<string>
    {
        public List<string> Seen { get; } = [];

        public void Report(string value) => Seen.Add(value);
    }

    [Fact]
    public void The_copy_the_operation_and_the_undo_announce_their_steps()
    {
        var ids = FirstIds(12);
        var steps = new Steps();
        var during = -1;

        _undo.Run("Favoris", ids, () =>
        {
            during = steps.Seen.Count;
            _titles.ApplyBulk(ids, new BulkEdit { IsFavorite = true });
        }, steps);

        // La copie, puis l'opération, annoncées avant qu'elle commence.
        Assert.Equal(2, during);
        Assert.Equal(["Copie de l'état d'avant de 12 titre(s)…", "Opération en cours…"], steps.Seen);

        steps.Seen.Clear();
        Assert.True(_undo.UndoLatest(steps).Done);
        Assert.Equal(["Remise en l'état d'avant de 12 titre(s)…"], steps.Seen);
    }

    [Fact]
    public async Task An_operation_stopped_halfway_stays_undoable_and_one_that_changed_nothing_leaves_no_entry()
    {
        var ids = FirstIds(10);
        var before = Dump();

        // Interrompue après cinq titres (bouton « Interrompre », quota TMDb) : l'erreur repart, l'annulation reste.
        await Assert.ThrowsAsync<OperationCanceledException>(() => _undo.RunAsync("Mise à jour via TMDb", ids, () =>
        {
            _titles.ApplyBulk(ids.Take(5).ToList(), new BulkEdit { IsFavorite = true });
            throw new OperationCanceledException();
        }));
        Assert.Equal("Mise à jour via TMDb", _undo.Latest()?.Label);
        Assert.True(_undo.UndoLatest().Done);
        AssertSame(before, Dump());

        // Rien de changé avant l'échec : aucune opération à annuler.
        await Assert.ThrowsAsync<HttpRequestException>(() => _undo.RunAsync("Mise à jour via TMDb", ids, () => throw new HttpRequestException("hors ligne")));
        Assert.Null(_undo.Latest());
    }

    [Fact]
    public void Undoing_a_bulk_edit_of_300_titles_gives_back_exactly_the_previous_state()
    {
        var ids = FirstIds(300);
        var before = Dump();

        var entry = _undo.Run("Modification groupée", ids, () => _titles.ApplyBulk(ids, new BulkEdit
        {
            IsFavorite = true,
            IsSeen = true,
            IsOwned = false,
            MediumCode = "bluray",
            Location = "Étagère B",
            AddTags = ["Nouvelle étiquette"],
            AddGroups = ["Nouvelle liste"],
        }));

        Assert.NotNull(entry);
        Assert.Equal(300, entry.TitleCount);
        var changed = Dump();
        Assert.False(before.All(kv => kv.Value.SequenceEqual(changed[kv.Key])), "l'édition devait changer la base");

        var outcome = _undo.UndoLatest();

        Assert.True(outcome.Done, outcome.Message);
        AssertSame(before, Dump()); // y compris l'étiquette et la liste créées par l'opération
        Assert.Null(_undo.Latest());
    }

    [Fact]
    public void Deleted_titles_come_back_with_their_copies_files_viewings_credits_and_search_entries()
    {
        var ids = FirstIds(250);
        var before = Dump();
        _undo.Run("Suppression", ids, () => _titles.Delete(ids));
        Assert.Equal(350, _titles.Count());

        Assert.True(_undo.UndoLatest().Done);

        AssertSame(before, Dump());
        using var connection = _db.Open();
        var name = connection.ExecuteScalar<string>("SELECT title FROM title WHERE id = @id;", new { id = ids[0] })!;
        Assert.Contains(ids[0], connection.Query<long>("SELECT rowid FROM title_fts WHERE title_fts MATCH @q;", new { q = "\"" + name.Split(' ')[0] + "\"" }));
    }

    [Fact]
    public void Two_operations_are_undone_newest_first_back_to_the_start()
    {
        var ids = FirstIds(120);
        var start = Dump();
        _undo.Run("Vu", ids, () => _titles.SetSeen(ids, true, DateTimeOffset.Now));
        var middle = Dump();
        _undo.Run("Favoris", ids, () => _titles.SetFavorite(ids, true));

        Assert.Equal("Favoris", _undo.Latest()!.Label);
        Assert.True(_undo.UndoLatest().Done);
        AssertSame(middle, Dump());
        Assert.True(_undo.UndoLatest().Done);
        AssertSame(start, Dump());
        Assert.False(_undo.UndoLatest().Done);
    }

    [Fact]
    public void A_later_change_to_the_same_titles_refuses_the_undo_and_changes_nothing()
    {
        var ids = FirstIds(50);
        _undo.Run("Favoris", ids, () => _titles.SetFavorite(ids, true));
        _titles.SetShortlisted([ids[7]], true); // modification plus récente, hors annulation
        var now = Dump();

        var outcome = _undo.UndoLatest();

        Assert.False(outcome.Done);
        Assert.Contains("1 titre", outcome.Message, StringComparison.Ordinal);
        AssertSame(now, Dump());
        Assert.NotNull(_undo.Latest()); // toujours là : rien n'a été consommé
    }

    [Fact]
    public void A_person_removed_since_makes_the_undo_refuse_cleanly()
    {
        var ids = FirstIds(10);
        long person;
        using (var connection = _db.Open())
        {
            person = connection.ExecuteScalar<long>("SELECT person_id FROM credit WHERE title_id = @id LIMIT 1;", new { id = ids[0] });
        }

        _undo.Run("Suppression", ids, () => _titles.Delete(ids));
        using (var connection = _db.Open())
        {
            // Une personne du générique supprimée après coup : le générique d'avant ne peut plus revenir.
            connection.Execute("DELETE FROM person WHERE id = @person;", new { person });
        }

        var now = Dump();
        var outcome = _undo.UndoLatest();

        Assert.False(outcome.Done);
        AssertSame(now, Dump());
    }

    [Fact]
    public void Only_the_last_ten_operations_are_kept_and_large_ones_are_done_without_undo()
    {
        var ids = FirstIds(3);
        for (var i = 0; i < 12; i++)
        {
            var favorite = i % 2 == 0;
            _undo.Run($"Opération {i}", ids, () => _titles.SetFavorite(ids, favorite));
        }

        using (var connection = _db.Open())
        {
            Assert.Equal(UndoJournal.Kept, connection.ExecuteScalar<int>("SELECT count(*) FROM undo_batch;"));
            Assert.Equal(UndoJournal.Kept * 3, connection.ExecuteScalar<int>("SELECT count(*) FROM undo_title;"));
        }

        // Budget de poids : une copie qui dépasserait le budget avec les précédentes les fait partir, pas elle-même.
        using (var connection = _db.Open())
        {
            // La plus ancienne part déjà par le nombre (10) ; c'est la suivante qu'on alourdit.
            connection.Execute("UPDATE undo_title SET before = @big WHERE batch_id = (SELECT min(id) + 1 FROM undo_batch) AND title_id = @id;", new { big = new string('x', (int)(UndoJournal.KeptBytes / 2)), id = ids[0] });
            connection.Execute("UPDATE undo_title SET before = @big WHERE batch_id = (SELECT max(id) FROM undo_batch) AND title_id = @id;", new { big = new string('y', (int)(UndoJournal.KeptBytes / 2)), id = ids[0] });
        }

        _undo.Run("Après le budget", ids, () => _titles.SetFavorite(ids, true));
        using (var connection = _db.Open())
        {
            // L'ancienne (lourde) et l'avant-dernière (lourde) dépassent ensemble le budget : l'ancienne part.
            Assert.Equal(UndoJournal.Kept - 1, connection.ExecuteScalar<int>("SELECT count(*) FROM undo_batch;"));
        }

        var ran = false;
        Assert.Null(_undo.Run("Énorme", Enumerable.Range(1, UndoJournal.MaxTitles + 1).Select(i => (long)i).ToList(), () => ran = true));
        Assert.True(ran);
        Assert.Equal("Après le budget", _undo.Latest()!.Label);
    }
}
