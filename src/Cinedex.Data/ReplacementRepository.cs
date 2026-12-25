using System.Globalization;
using Cinedex.Core.Localization;
using Cinedex.Core.Titles;
using Dapper;

namespace Cinedex.Data;

/// <summary>
/// Données du rapport « fichiers à remplacer » : chaque fichier vidéo rattaché à un exemplaire, avec son codec,
/// sa hauteur, les langues de ses pistes audio et son nombre de sous-titres. Lecture seule.
/// </summary>
public sealed class ReplacementRepository(CatalogDatabase database)
{
    public const string WeightsSetting = "replacement.weights";

    public IReadOnlyList<FileQuality> Files()
    {
        using var connection = database.Open();
        return connection.Query<Row>(
            """
            SELECT t.id AS TitleId, t.title AS Title, t.year AS Year,
                   coalesce(sr.path || '/', '') || mf.path AS Path,
                   mf.video_codec AS VideoCodec, mf.height AS Height,
                   (SELECT group_concat(coalesce(a.language, ''), '|') FROM audio_track a WHERE a.media_file_id = mf.id) AS Audio,
                   (SELECT count(*) FROM subtitle_track s WHERE s.media_file_id = mf.id) AS Subtitles
            FROM media_file mf
            JOIN copy c ON c.id = mf.copy_id
            JOIN title t ON t.id = c.title_id
            LEFT JOIN scan_root sr ON sr.id = mf.scan_root_id
            ORDER BY t.id, mf.part_number, mf.id;
            """)
            .Select(r => new FileQuality(
                r.TitleId,
                r.Title,
                r.Year,
                r.Path,
                r.VideoCodec,
                r.Height,
                (r.Audio ?? string.Empty).Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                r.Subtitles))
            .ToList();
    }

    /// <summary>Le rapport en CSV (séparateur de la langue du système, UTF-8 avec BOM), textes neutralisés contre les formules.</summary>
    public static void ExportCsv(string path, IEnumerable<ReplacementItem> items, IEnumerable<FileQuality> withoutCharacteristics)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(withoutCharacteristics);
        var headers = new[]
        {
            Tr.T("Titre"), Tr.T("Année"), Tr.T("Score"), Tr.T("Raisons"), Tr.T("Codec vidéo"), Tr.T("Hauteur"),
            Tr.T("Pistes audio"), Tr.T("Sous-titres"), Tr.T("Fichier"),
        };
        var rows = items
            .Select(i => new object?[]
            {
                i.File.Title, i.File.Year, i.Score, string.Join(", ", i.Reasons), i.File.VideoCodec, i.File.Height,
                string.Join(", ", i.File.AudioLanguages), i.File.SubtitleCount, i.File.Path,
            })
            .Concat(withoutCharacteristics.Select(f => new object?[]
            {
                f.Title, f.Year, null, Tr.T("Caractéristiques techniques non lues"), null, null, null, null, f.Path,
            }))
            .ToList();
        ExportRepository.WriteDelimited(path, CultureInfo.CurrentCulture.TextInfo.ListSeparator, headers, rows);
    }

    private sealed class Row
    {
        public long TitleId { get; set; }

        public string Title { get; set; } = string.Empty;

        public int? Year { get; set; }

        public string? Path { get; set; }

        public string? VideoCodec { get; set; }

        public int? Height { get; set; }

        public string? Audio { get; set; }

        public int Subtitles { get; set; }
    }
}
