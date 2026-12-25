using System.Globalization;
using System.IO.Compression;
using System.Text;
using Cinedex.Core.Localization;

namespace Cinedex.Core.Titles;

/// <summary>Une note venue d'ailleurs, sur 10 comme dans Cinedex.</summary>
public sealed record ExternalRating(string SourceId, string Name, int? Year, double Rating);

/// <summary>
/// Contenu utile d'un export Letterboxd (Réglages > Import et export > Exporter vos données) : le journal
/// (<c>diary.csv</c>, un visionnage daté par ligne), les films vus sans date (<c>watched.csv</c>) et les notes
/// (<c>ratings.csv</c>, de 0,5 à 5 étoiles, ramenées sur 10).
/// </summary>
/// <param name="Viewings">Visionnages : ceux du journal (datés), puis les films vus sans date.</param>
/// <param name="Ratings">Une note par film : celle de <c>ratings.csv</c>, sinon la plus récente du journal.</param>
/// <param name="Files">Fichiers lus, pour le dire à l'utilisateur.</param>
/// <param name="Rejected">Lignes illisibles (fichier et numéro de ligne).</param>
public sealed record LetterboxdExport(
    IReadOnlyList<ExternalViewing> Viewings,
    IReadOnlyList<ExternalRating> Ratings,
    IReadOnlyList<string> Files,
    IReadOnlyList<string> Rejected)
{
    private const string Diary = "diary.csv";
    private const string Watched = "watched.csv";
    private const string RatingsFile = "ratings.csv";

    // Colonnes des fichiers de Letterboxd (en anglais, quelle que soit la langue du compte).
    private const string DateColumn = """Date""";
    private const string WatchedDate = """Watched Date""";
    private const string NameColumn = """Name""";
    private const string YearColumn = """Year""";
    private const string UriColumn = """Letterboxd URI""";
    private const string RatingColumn = """Rating""";

    /// <summary>
    /// Lit l'archive .zip de l'export, ou l'un de ses fichiers CSV. Les autres fichiers de l'archive (listes, critiques,
    /// envies) sont ignorés. Lève <see cref="InvalidDataException"/> si rien d'utilisable n'est trouvé.
    /// </summary>
    public static LetterboxdExport Read(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var tables = new Dictionary<string, List<Dictionary<string, string>>>(StringComparer.OrdinalIgnoreCase);
        var rejected = new List<string>();
        if (string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var zip = ZipFile.OpenRead(path);

            // Les fichiers utiles sont à la racine ; deleted/ et orphaned/ gardent ce que l'on a retiré du compte.
            foreach (var entry in zip.Entries.Where(e => !e.FullName.Contains('/', StringComparison.Ordinal) && !e.FullName.Contains('\\', StringComparison.Ordinal)))
            {
                if (entry.Name.ToLowerInvariant() is Diary or Watched or RatingsFile)
                {
                    using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
                    tables[entry.Name.ToLowerInvariant()] = Table(reader.ReadToEnd(), entry.Name, rejected);
                }
            }
        }
        else
        {
            var rows = Table(File.ReadAllText(path, Encoding.UTF8), Path.GetFileName(path), rejected);
            tables[Kind(path, rows)] = rows;
        }

        if (tables.Count == 0)
        {
            throw new InvalidDataException(Tr.T("Ni diary.csv, ni watched.csv, ni ratings.csv : ce n'est pas un export Letterboxd."));
        }

        return From(tables, rejected);
    }

    private static string Kind(string path, List<Dictionary<string, string>> rows)
    {
        var name = Path.GetFileName(path).ToLowerInvariant();
        if (name is Diary or Watched or RatingsFile)
        {
            return name;
        }

        // Fichier renommé : son en-tête dit ce qu'il est.
        var first = rows.FirstOrDefault();
        return first is null || first.ContainsKey(WatchedDate) ? Diary : first.ContainsKey(RatingColumn) ? RatingsFile : Watched;
    }

    private static LetterboxdExport From(Dictionary<string, List<Dictionary<string, string>>> tables, List<string> rejected)
    {
        var viewings = new List<ExternalViewing>();
        var diaryRatings = new Dictionary<string, (DateOnly Day, ExternalRating Rating)>(StringComparer.Ordinal);
        if (tables.TryGetValue(Diary, out var diary))
        {
            foreach (var row in diary)
            {
                if (Film(row) is not { } film)
                {
                    rejected.Add(row["#"]);
                    continue;
                }

                var day = Day(row, WatchedDate) ?? Day(row, DateColumn);
                viewings.Add(new ExternalViewing(film.Id, film.Name, film.Year, null, null, null,
                    day is { } d ? new DateTimeOffset(d.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero) : null));
                if (Stars(row) is { } stars)
                {
                    var key = film.Name + "|" + film.Year;
                    var when = day ?? DateOnly.MinValue;
                    if (!diaryRatings.TryGetValue(key, out var known) || when >= known.Day)
                    {
                        diaryRatings[key] = (when, new ExternalRating(film.Id, film.Name, film.Year, stars));
                    }
                }
            }
        }

        if (tables.TryGetValue(Watched, out var watched))
        {
            // La date de watched.csv est celle de l'ajout au compte, pas du visionnage : « vu », sans date.
            foreach (var row in watched)
            {
                if (Film(row) is { } film)
                {
                    viewings.Add(new ExternalViewing(film.Id, film.Name, film.Year, null, null, null, null));
                }
                else
                {
                    rejected.Add(row["#"]);
                }
            }
        }

        var ratings = new List<ExternalRating>();
        var rated = new HashSet<string>(StringComparer.Ordinal);
        if (tables.TryGetValue(RatingsFile, out var table))
        {
            foreach (var row in table)
            {
                if (Film(row) is { } film && Stars(row) is { } stars)
                {
                    ratings.Add(new ExternalRating(film.Id, film.Name, film.Year, stars));
                    rated.Add(film.Name + "|" + film.Year);
                }
                else
                {
                    rejected.Add(row["#"]);
                }
            }
        }

        ratings.AddRange(diaryRatings.Where(r => !rated.Contains(r.Key)).Select(r => r.Value.Rating));
        return new LetterboxdExport(viewings, ratings, [.. tables.Keys.Order(StringComparer.Ordinal)], rejected);
    }

    private static (string Id, string Name, int? Year)? Film(Dictionary<string, string> row)
    {
        var name = row.GetValueOrDefault(NameColumn)?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        int? year = int.TryParse(row.GetValueOrDefault(YearColumn), NumberStyles.Integer, CultureInfo.InvariantCulture, out var y) && y is > 1800 and < 2200 ? y : null;
        var id = row.GetValueOrDefault(UriColumn) is { Length: > 0 } uri ? uri : row["#"];
        return (id, name, year);
    }

    private static DateOnly? Day(Dictionary<string, string> row, string column) =>
        DateOnly.TryParseExact(row.GetValueOrDefault(column)?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    /// <summary>0,5 à 5 étoiles, ramenées sur 10 ; null si la ligne n'a pas de note.</summary>
    private static double? Stars(Dictionary<string, string> row) =>
        double.TryParse(row.GetValueOrDefault(RatingColumn), NumberStyles.Float, CultureInfo.InvariantCulture, out var stars) && stars is > 0 and <= 5
            ? Math.Round(stars * 2, 1)
            : null;

    /// <summary>Lignes du CSV, par nom de colonne ; la clé « # » donne « fichier:ligne » pour le rapport.</summary>
    private static List<Dictionary<string, string>> Table(string text, string fileName, List<string> rejected)
    {
        var records = Csv.Parse(text);
        if (records.Count == 0)
        {
            return [];
        }

        var header = records[0].Select(h => h.Trim().TrimStart('\uFEFF')).ToList();
        var rows = new List<Dictionary<string, string>>();
        for (var i = 1; i < records.Count; i++)
        {
            var record = records[i];
            if (record.Count == 1 && string.IsNullOrWhiteSpace(record[0]))
            {
                continue;
            }

            var where = fileName + ":" + (i + 1).ToString(CultureInfo.InvariantCulture);
            if (record.Count != header.Count)
            {
                rejected.Add(where);
                continue;
            }

            var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["#"] = where };
            for (var c = 0; c < header.Count; c++)
            {
                row[header[c]] = record[c];
            }

            rows.Add(row);
        }

        return rows;
    }
}

/// <summary>Lecture CSV (RFC 4180) : virgules, guillemets doublés, retours à la ligne dans un champ entre guillemets.</summary>
public static class Csv
{
    private const char Quote = (char)34;

    public static List<List<string>> Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var records = new List<List<string>>();
        var record = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == Quote && i + 1 < text.Length && text[i + 1] == Quote)
                {
                    field.Append(Quote);
                    i++;
                }
                else if (c == Quote)
                {
                    quoted = false;
                }
                else
                {
                    field.Append(c);
                }

                continue;
            }

            switch (c)
            {
                case Quote when field.Length == 0:
                    quoted = true;
                    break;
                case ',':
                    record.Add(field.ToString());
                    field.Clear();
                    break;
                case '\r':
                    break;
                case '\n':
                    record.Add(field.ToString());
                    field.Clear();
                    records.Add(record);
                    record = [];
                    break;
                default:
                    field.Append(c);
                    break;
            }
        }

        if (field.Length > 0 || record.Count > 0)
        {
            record.Add(field.ToString());
            records.Add(record);
        }

        return records;
    }
}
