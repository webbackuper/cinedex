using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cinedex.Core.Localization;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Cinedex.Data;

/// <summary>Une opération qu'on peut encore annuler.</summary>
public sealed record UndoEntry(long Id, string Label, int TitleCount, DateTimeOffset At);

/// <summary>Issue d'une annulation : faite, ou refusée avec la raison.</summary>
public sealed record UndoOutcome(bool Done, string Message, IReadOnlyList<long> TitleIds);

/// <summary>
/// Annulation des opérations en masse, base seulement.
/// <para>
/// Avant l'opération, toutes les lignes qui dépendent de chaque titre touché sont copiées : la fiche, puis, en
/// suivant les clés étrangères vers le bas (genres, listes, exemplaires, fichiers, pistes, visionnages, prêts,
/// génériques, images liées, saisons, épisodes…). Le graphe est lu dans le schéma : une table ajoutée plus tard
/// est couverte sans rien changer ici. Après l'opération, seule l'empreinte de l'état obtenu est gardée.
/// </para>
/// <para>
/// Annuler, c'est remettre ces lignes, en une transaction, si chaque titre a encore l'empreinte laissée par
/// l'opération : une modification plus récente des mêmes titres (une autre opération, une fiche éditée) fait
/// refuser l'annulation, avec la liste des titres en cause. Une contrainte qui ne tient plus (une personne ou
/// une image supprimée depuis, un identifiant repris) la fait refuser aussi, sans rien changer.
/// </para>
/// <para>
/// Hors périmètre, et dit à l'écran : fichiers déplacés ou renommés, fichiers NFO écrits, images téléchargées,
/// listes ou collections créées par l'opération (elles restent, vides).
/// </para>
/// </summary>
public sealed class UndoJournal(CatalogDatabase database)
{
    /// <summary>Nombre d'opérations gardées.</summary>
    public const int Kept = 10;

    /// <summary>
    /// Au-delà, l'opération n'est pas enregistrée : la copie pèserait trop lourd dans la base. Mesuré : 300 titres
    /// coûtent 0,7 Mo et 0,1 à 0,3 s ; 5 000 titres, 12 Mo et 2 s environ, à 12 000 comme à 50 000 titres.
    /// </summary>
    public const int MaxTitles = 5000;

    /// <summary>Poids total des copies gardées : les plus anciennes partent d'abord ; la dernière reste toujours.</summary>
    public const long KeptBytes = 64L * 1024 * 1024;

    private const int Chunk = 500;

    private Graph? _graph;

    /// <summary>La dernière opération annulable, ou null.</summary>
    public UndoEntry? Latest()
    {
        using var connection = database.Open();
        return connection.Query<(long Id, string Label, int Count, string At)>(
                "SELECT id, label, title_count, created_at FROM undo_batch ORDER BY id DESC LIMIT 1;")
            .Select(r => new UndoEntry(r.Id, r.Label, r.Count, DateTimeOffset.Parse(r.At, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal)))
            .FirstOrDefault();
    }

    /// <summary>
    /// Exécute l'opération en gardant de quoi l'annuler. Renvoie l'opération enregistrée, ou null si elle touche
    /// plus de <see cref="MaxTitles"/> titres (elle est faite quand même, sans annulation possible).
    /// </summary>
    /// <param name="progress">Étapes annoncées : la copie de l'état d'avant, puis l'opération.</param>
    public UndoEntry? Run(string label, IReadOnlyCollection<long> titleIds, Action work, IProgress<string>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(work);
        return RunAsync(
            label,
            titleIds,
            () =>
            {
                work();
                return Task.CompletedTask;
            },
            progress).GetAwaiter().GetResult();
    }

    /// <inheritdoc cref="Run"/>
    public async Task<UndoEntry?> RunAsync(string label, IReadOnlyCollection<long> titleIds, Func<Task> work, IProgress<string>? progress = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentNullException.ThrowIfNull(titleIds);
        ArgumentNullException.ThrowIfNull(work);
        var ids = titleIds.Distinct().ToList();
        if (ids.Count == 0 || ids.Count > MaxTitles)
        {
            await work().ConfigureAwait(false);
            return null;
        }

        Dictionary<long, List<Row>> before;
        Dictionary<string, long> parents;
        progress?.Report(Tr.F("Copie de l'état d'avant de {0} titre(s)…", ids.Count));
        using (var connection = database.Open())
        {
            before = Snapshot(connection, ids);
            parents = GraphOf(connection).Parents.ToDictionary(
                p => p,
                p => connection.ExecuteScalar<long?>($"SELECT max(rowid) FROM {Quote(p)};") ?? 0,
                StringComparer.Ordinal);
        }

        progress?.Report(Tr.T("Opération en cours…"));

        // Une opération interrompue ou en échec à mi-course (quota TMDb, bouton « Interrompre ») a pu changer une
        // partie des titres : elle reste annulable, puis son erreur repart. Si elle n'a rien changé, rien n'est gardé.
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure = null;
        try
        {
            await work().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex);
        }

        using (var connection = database.Open())
        {
            var after = Snapshot(connection, ids);
            if (failure is not null && Unchanged(before, after))
            {
                failure.Throw();
            }

            var window = parents.ToDictionary(
                p => p.Key,
                p => new[] { p.Value, connection.ExecuteScalar<long?>($"SELECT max(rowid) FROM {Quote(p.Key)};") ?? 0 },
                StringComparer.Ordinal);
            using var transaction = connection.BeginTransaction();
            var now = DateTimeOffset.UtcNow;
            var batch = connection.ExecuteScalar<long>(
                "INSERT INTO undo_batch (created_at, label, title_count, parents) VALUES (@At, @label, @Count, @Parents) RETURNING id;",
                new { At = now.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture), label, ids.Count, Parents = JsonSerializer.Serialize(window) },
                transaction);
            connection.Execute(
                "INSERT INTO undo_title (batch_id, title_id, before, after_hash) VALUES (@batch, @Id, @Before, @After);",
                ids.Select(id => new
                {
                    batch,
                    Id = id,
                    Before = before.TryGetValue(id, out var rows) ? Serialize(rows) : null,
                    After = after.TryGetValue(id, out var now2) ? Hash(now2) : null,
                }),
                transaction);
            connection.Execute(
                "DELETE FROM undo_batch WHERE id NOT IN (SELECT id FROM undo_batch ORDER BY id DESC LIMIT @Kept);",
                new { Kept },
                transaction);
            connection.Execute(
                """
                DELETE FROM undo_batch WHERE id < @batch AND id <= (
                    SELECT max(id) FROM (
                        SELECT b.id, sum(sum(coalesce(length(u.before), 0))) OVER (ORDER BY b.id DESC) AS total
                        FROM undo_batch b LEFT JOIN undo_title u ON u.batch_id = b.id
                        GROUP BY b.id)
                    WHERE total > @KeptBytes);
                """,
                new { batch, KeptBytes },
                transaction);
            transaction.Commit();
            failure?.Throw();
            return new UndoEntry(batch, label, ids.Count, now);
        }
    }

    /// <summary>Annule la dernière opération, si rien de plus récent n'a touché ses titres.</summary>
    /// <param name="progress">Annonce la remise en l'état, une fois l'opération à annuler trouvée.</param>
    public UndoOutcome UndoLatest(IProgress<string>? progress = null)
    {
        using var connection = database.Open();
        var batch = connection.Query<(long Id, string Label, string Parents, int Count)>("SELECT id, label, parents, title_count FROM undo_batch ORDER BY id DESC LIMIT 1;").FirstOrDefault();
        if (batch.Id == 0)
        {
            return new UndoOutcome(false, Tr.T("Rien à annuler."), []);
        }

        progress?.Report(Tr.F("Remise en l'état d'avant de {0} titre(s)…", batch.Count));
        var entries = connection.Query<(long TitleId, string? Before, string? AfterHash)>(
            "SELECT title_id, before, after_hash FROM undo_title WHERE batch_id = @Id ORDER BY title_id;", new { batch.Id })
            .ToList();
        var ids = entries.Select(e => e.TitleId).ToList();
        var current = Snapshot(connection, ids);
        var changed = entries.Where(e => (current.TryGetValue(e.TitleId, out var rows) ? Hash(rows) : null) != e.AfterHash).ToList();
        if (changed.Count > 0)
        {
            var names = changed.Take(5).Select(e => NameOf(e.Before, current.GetValueOrDefault(e.TitleId)) ?? $"#{e.TitleId}").ToList();
            var list = string.Join(", ", names) + (changed.Count > names.Count ? "…" : string.Empty);
            return new UndoOutcome(
                false,
                Tr.F("Annulation impossible : {0} titre(s) ont été modifiés depuis « {1} » ({2}). Rien n'a été changé.", changed.Count, batch.Label, list),
                []);
        }

        var graph = GraphOf(connection);
        using var transaction = connection.BeginTransaction();
        try
        {
            foreach (var part in ids.Chunk(Chunk))
            {
                connection.Execute("DELETE FROM title WHERE id IN @part;", new { part }, transaction);
            }

            var restored = entries
                .Where(e => e.Before is not null)
                .SelectMany(e => Deserialize(e.Before!))
                .OrderBy(r => graph.Order[r.Table])
                .ToList();
            foreach (var group in restored.GroupBy(r => (r.Table, Columns: string.Join(',', r.Values.Select(v => v.Key)))))
            {
                var columns = group.First().Values.Select(v => v.Key).ToList();
                using var insert = connection.CreateCommand();
                insert.Transaction = transaction;
                var list = string.Join(Comma, columns.Select(Quote));
                var values = string.Join(Comma, columns.Select((_, i) => Parameter(i)));
                insert.CommandText = $"""INSERT INTO {Quote(group.Key.Table)} ({list}) VALUES ({values});""";
                var parameters = columns.Select((_, i) => insert.Parameters.Add(Parameter(i), SqliteType.Text)).ToList();
                foreach (var row in group)
                {
                    for (var i = 0; i < columns.Count; i++)
                    {
                        var value = row.Values[i].Value;
                        parameters[i].SqliteType = value switch
                        {
                            long => SqliteType.Integer,
                            double => SqliteType.Real,
                            byte[] => SqliteType.Blob,
                            _ => SqliteType.Text,
                        };
                        parameters[i].Value = value ?? DBNull.Value;
                    }

                    insert.ExecuteNonQuery();
                }
            }

            // Lignes créées pendant l'opération hors des titres (étiquette, liste, personne, image…) et que plus rien
            // n'utilise : retirées. Une ligne encore utilisée, ou créée après l'opération, reste.
            var windows = JsonSerializer.Deserialize<Dictionary<string, long[]>>(batch.Parents) ?? [];
            foreach (var (table, range) in windows)
            {
                if (range is not [var first, var last] || last <= first)
                {
                    continue;
                }

                if (!graph.References.TryGetValue(table, out var references))
                {
                    continue;
                }

                var unused = string.Join(" AND ", references.Select(r => $"NOT EXISTS (SELECT 1 FROM {Quote(r.Child)} x WHERE x.{Quote(r.FromColumn)} = {Quote(table)}.{Quote(r.ToColumn)})"));
                connection.Execute($"DELETE FROM {Quote(table)} WHERE rowid > @first AND rowid <= @last{(unused.Length > 0 ? " AND " + unused : string.Empty)};", new { first, last }, transaction);
            }

            connection.Execute("DELETE FROM undo_batch WHERE id = @Id;", new { batch.Id }, transaction);
            transaction.Commit();
        }
        catch (SqliteException)
        {
            transaction.Rollback();
            return new UndoOutcome(
                false,
                Tr.F("Annulation impossible : un élément lié a changé depuis « {0} » (une personne, une image ou un identifiant). Rien n'a été changé.", batch.Label),
                []);
        }

        return new UndoOutcome(true, Tr.F("Annulé : {0} ({1} titre(s) remis comme avant)", batch.Label, ids.Count), ids);
    }

    private static bool Unchanged(Dictionary<long, List<Row>> before, Dictionary<long, List<Row>> after) =>
        before.Count == after.Count && before.All(b => after.TryGetValue(b.Key, out var rows) && Hash(rows) == Hash(b.Value));

    /// <summary>Oublie toutes les opérations (coffret, catalogue purgé).</summary>
    public void Clear()
    {
        using var connection = database.Open();
        connection.Execute("DELETE FROM undo_batch;");
    }

    /// <summary>Taille totale des copies gardées, en octets (pour les mesures et la maintenance).</summary>
    public long StoredBytes()
    {
        using var connection = database.Open();
        return connection.ExecuteScalar<long?>("SELECT sum(length(before)) FROM undo_title;") ?? 0;
    }

    private static string? NameOf(string? before, List<Row>? current)
    {
        var rows = current ?? (before is null ? null : Deserialize(before));
        return rows?.FirstOrDefault(r => r.Table == "title")?.Values.FirstOrDefault(v => v.Key == "title").Value as string;
    }

    // ---- Lignes d'un titre -------------------------------------------------------------------------------------

    private sealed record Row(string Table, long RowId, long Root, List<KeyValuePair<string, object?>> Values);

    private sealed record Edge(string Child, string FromColumn, string ToColumn);

    /// <param name="Parents">Tables hors du graphe auxquelles il renvoie (étiquettes, listes, personnes, images…).</param>
    /// <param name="References">Pour chacune, toutes les clés étrangères du schéma qui la désignent.</param>
    private sealed record Graph(
        IReadOnlyDictionary<string, List<Edge>> Children,
        IReadOnlyDictionary<string, int> Order,
        IReadOnlyList<string> Parents,
        IReadOnlyDictionary<string, List<Edge>> References);

    /// <summary>
    /// Les tables qui dépendent de title, en suivant les clés étrangères vers le bas, et leur ordre d'insertion
    /// (parents d'abord). Les tables internes (FTS, sqlite_*) et celles de l'annulation sont exclues.
    /// </summary>
    private Graph GraphOf(SqliteConnection connection)
    {
        if (_graph is { } known)
        {
            return known;
        }

        var tables = connection.Query<string>(
            "SELECT name FROM sqlite_schema WHERE type = 'table' AND name NOT LIKE 'sqlite\\_%' ESCAPE '\\' AND name NOT LIKE 'undo\\_%' ESCAPE '\\' AND sql NOT LIKE 'CREATE VIRTUAL%';")
            .ToList();
        var edges = new List<(string Parent, Edge Edge)>();
        foreach (var table in tables)
        {
            foreach (var fk in connection.Query<(long Id, long Seq, string Table, string From, string? To)>(
                $"""SELECT id, seq, "table", "from", "to" FROM pragma_foreign_key_list({SqlString(table)});"""))
            {
                edges.Add((fk.Table, new Edge(table, fk.From, fk.To ?? "id")));
            }
        }

        var children = edges
            .Where(e => e.Parent != e.Edge.Child)
            .GroupBy(e => e.Parent, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(e => e.Edge).ToList(), StringComparer.Ordinal);

        // Profondeur = plus long chemin depuis title : une table est insérée après toutes celles dont elle dépend.
        var order = new Dictionary<string, int>(StringComparer.Ordinal) { ["title"] = 0 };
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var (parent, list) in children)
            {
                if (!order.TryGetValue(parent, out var depth))
                {
                    continue;
                }

                foreach (var edge in list)
                {
                    if ((!order.TryGetValue(edge.Child, out var current) || current < depth + 1) && depth + 1 <= tables.Count)
                    {
                        order[edge.Child] = depth + 1;
                        changed = true;
                    }
                }
            }
        }

        children = children.Where(c => order.ContainsKey(c.Key)).ToDictionary(c => c.Key, c => c.Value, StringComparer.Ordinal);
        var parents = edges
            .Where(e => order.ContainsKey(e.Edge.Child) && !order.ContainsKey(e.Parent))
            .Select(e => e.Parent)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
        var references = parents.ToDictionary(p => p, p => edges.Where(e => e.Parent == p).Select(e => e.Edge).ToList(), StringComparer.Ordinal);
        return _graph = new Graph(children, order, parents, references);
    }

    /// <summary>Les lignes de chaque titre (titres absents : pas d'entrée).</summary>
    private Dictionary<long, List<Row>> Snapshot(SqliteConnection connection, IReadOnlyList<long> ids)
    {
        var graph = GraphOf(connection);
        var seen = new Dictionary<string, Dictionary<long, Row>>(StringComparer.Ordinal);
        var frontier = new Queue<(string Table, List<Row> Rows)>();
        var titles = Read(connection, "title", "id", ids.Select(id => (object)id).ToList(), _ => null);
        Remember("title", titles);
        frontier.Enqueue(("title", titles));
        while (frontier.Count > 0)
        {
            var (table, rows) = frontier.Dequeue();
            if (rows.Count == 0 || !graph.Children.TryGetValue(table, out var edges))
            {
                continue;
            }

            foreach (var edge in edges)
            {
                var roots = new Dictionary<object, long>();
                foreach (var row in rows)
                {
                    if (row.Values.FirstOrDefault(v => v.Key == edge.ToColumn).Value is { } key)
                    {
                        roots.TryAdd(key, row.Root);
                    }
                }

                var found = Read(connection, edge.Child, edge.FromColumn, roots.Keys.ToList(), value => value is not null && roots.TryGetValue(value, out var root) ? root : null);
                var fresh = Remember(edge.Child, found);
                if (fresh.Count > 0)
                {
                    frontier.Enqueue((edge.Child, fresh));
                }
            }
        }

        return seen.Values.SelectMany(t => t.Values).GroupBy(r => r.Root).ToDictionary(g => g.Key, g => g.ToList());

        List<Row> Remember(string table, List<Row> rows)
        {
            if (!seen.TryGetValue(table, out var byRowId))
            {
                seen[table] = byRowId = [];
            }

            return rows.Where(r => byRowId.TryAdd(r.RowId, r)).ToList();
        }
    }

    private static List<Row> Read(SqliteConnection connection, string table, string column, List<object> keys, Func<object?, long?> rootOf)
    {
        var result = new List<Row>();
        foreach (var part in keys.Chunk(Chunk))
        {
            using var command = connection.CreateCommand();
            var names = part.Select((_, i) => "$k" + i.ToString(CultureInfo.InvariantCulture)).ToList();
            var keys2 = string.Join(Comma, names);
            command.CommandText = $"""SELECT rowid AS "__rowid", * FROM {Quote(table)} WHERE {Quote(column)} IN ({keys2});""";
            for (var i = 0; i < part.Length; i++)
            {
                command.Parameters.AddWithValue(names[i], part[i]);
            }

            using var reader = command.ExecuteReader();
            var fromColumn = -1;
            while (reader.Read())
            {
                var values = new List<KeyValuePair<string, object?>>(reader.FieldCount - 1);
                for (var i = 1; i < reader.FieldCount; i++)
                {
                    var name = reader.GetName(i);
                    if (name == column)
                    {
                        fromColumn = i;
                    }

                    values.Add(new(name, reader.IsDBNull(i) ? null : reader.GetValue(i)));
                }

                var rowId = reader.GetInt64(0);
                long root = table == "title"
                    ? Convert.ToInt64(values.First(v => v.Key == "id").Value, CultureInfo.InvariantCulture)
                    : rootOf(fromColumn >= 0 && !reader.IsDBNull(fromColumn) ? reader.GetValue(fromColumn) : null) ?? 0;
                result.Add(new Row(table, rowId, root, values));
            }
        }

        return result;
    }

    // ---- Sérialisation et empreinte ---------------------------------------------------------------------------

    private static string Serialize(List<Row> rows)
    {
        var array = new JsonArray();
        foreach (var row in rows.OrderBy(r => r.Table, StringComparer.Ordinal).ThenBy(r => r.RowId))
        {
            var values = new JsonObject();
            foreach (var (name, value) in row.Values)
            {
                values[name] = value switch
                {
                    null => null,
                    long l => JsonValue.Create(l),
                    double d => JsonValue.Create(d),
                    byte[] b => new JsonObject { ["$blob"] = Convert.ToBase64String(b) },
                    _ => JsonValue.Create(Convert.ToString(value, CultureInfo.InvariantCulture)),
                };
            }

            array.Add(new JsonObject { ["t"] = row.Table, ["r"] = values });
        }

        return array.ToJsonString();
    }

    private static List<Row> Deserialize(string json)
    {
        var rows = new List<Row>();
        foreach (var item in JsonNode.Parse(json)!.AsArray())
        {
            var table = item!["t"]!.GetValue<string>();
            var values = new List<KeyValuePair<string, object?>>();
            foreach (var (name, node) in item["r"]!.AsObject())
            {
                object? value = node switch
                {
                    null => null,
                    JsonObject o when o["$blob"] is { } blob => Convert.FromBase64String(blob.GetValue<string>()),
                    JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
                    JsonValue v when v.TryGetValue<long>(out var l) => l,
                    JsonValue v => v.GetValue<double>(),
                    _ => node.ToJsonString(),
                };
                values.Add(new(name, value));
            }

            rows.Add(new Row(table, 0, 0, values));
        }

        return rows;
    }

    /// <summary>
    /// Empreinte de l'état d'un titre : ses lignes, sans les numéros de ligne internes, dans un ordre canonique.
    /// Une ligne remise par une annulation a la même empreinte qu'avant, même si SQLite lui donne un autre rowid.
    /// </summary>
    private static string Hash(List<Row> rows)
    {
        var lines = rows
            .Select(r => r.Table + "\u001f" + string.Join("\u001e", r.Values.Select(v => v.Key + "=" + Canonical(v.Value))))
            .Order(StringComparer.Ordinal);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", lines))));
    }

    private static string Canonical(object? value) => value switch
    {
        null => "∅",
        long l => "i" + l.ToString(CultureInfo.InvariantCulture),
        double d => "r" + d.ToString("R", CultureInfo.InvariantCulture),
        byte[] b => "b" + Convert.ToBase64String(b),
        _ => "s" + Convert.ToString(value, CultureInfo.InvariantCulture),
    };

    private const string Comma = ", ";

    private static string Parameter(int index) => "$p" + index.ToString(CultureInfo.InvariantCulture);

    private static string Quote(string name) => "\"" + name.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static string SqlString(string text) => "'" + text.Replace("'", "''", StringComparison.Ordinal) + "'";
}
