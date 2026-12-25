using System.Globalization;
using Cinedex.Core.Titles;
using Dapper;

namespace Cinedex.Data;

/// <summary>Un fichier à contrôler, avec le résultat du contrôle précédent et l'état du fichier à ce moment-là.</summary>
public sealed record IntegrityTarget(long FileId, long TitleId, string FullPath, IntegrityResult? Last, long? CheckedSize, string? CheckedModified)
{
    /// <summary>
    /// Vrai si le contrôle précédent vaut encore : fichier de même taille et de même date, contrôlé au moins
    /// aussi profondément (un défaut trouvé au contrôle rapide n'a pas besoin du contrôle complet).
    /// </summary>
    public bool IsUpToDate(long size, string modified, IntegrityLevel level) =>
        Last is { } last
        && CheckedSize == size
        && string.Equals(CheckedModified, modified, StringComparison.Ordinal)
        && (level == IntegrityLevel.Quick || last.Level == IntegrityLevel.Full || last.IsDefect);
}

/// <summary>Un fichier signalé par le dernier contrôle.</summary>
public sealed record IntegrityDefect(long FileId, long TitleId, string Title, int? Year, string FullPath, IntegrityResult Result, string CheckedAt);

/// <summary>
/// Résultats du contrôle d'intégrité des vidéos, gardés sur <c>media_file</c> (migration 0017). N'écrit que
/// ces colonnes : le contrôle ne change rien d'autre au catalogue, et rien du tout aux fichiers.
/// </summary>
public sealed class IntegrityRepository(CatalogDatabase database, MediaFileRepository files)
{
    /// <summary>Fichiers à contrôler : tous, ou ceux des titres donnés (fichiers d'épisodes compris).</summary>
    public IReadOnlyList<IntegrityTarget> Targets(IReadOnlyCollection<long>? titleIds = null)
    {
        var all = files.AllFiles();
        var wanted = titleIds is null ? null : titleIds.ToHashSet();
        using var connection = database.Open();
        var stored = connection.Query<(long Id, string? Status, string? Level, string? Detail, long? Size, string? Modified)>(
                "SELECT id, integrity_status, integrity_level, integrity_detail, integrity_size, integrity_mtime FROM media_file WHERE integrity_status IS NOT NULL;")
            .ToDictionary(r => r.Id);
        return all
            .Where(f => wanted is null || wanted.Contains(f.TitleId))
            .Select(f => stored.TryGetValue(f.Id, out var s)
                ? new IntegrityTarget(f.Id, f.TitleId, f.FullPath, new IntegrityResult(IntegrityCodes.Status(s.Status), IntegrityCodes.Level(s.Level), s.Detail), s.Size, s.Modified)
                : new IntegrityTarget(f.Id, f.TitleId, f.FullPath, null, null, null))
            .ToList();
    }

    public void Save(long fileId, IntegrityResult result, long size, string modified)
    {
        ArgumentNullException.ThrowIfNull(result);
        using var connection = database.Open();
        connection.Execute(
            """
            UPDATE media_file SET integrity_status = @status, integrity_level = @level, integrity_detail = @detail,
                integrity_checked_at = strftime('%Y-%m-%dT%H:%M:%fZ', 'now'), integrity_size = @size, integrity_mtime = @modified
            WHERE id = @fileId;
            """,
            new { fileId, status = IntegrityCodes.Of(result.Status), level = IntegrityCodes.Of(result.Level), detail = result.Detail, size, modified });
    }

    /// <summary>Fichiers signalés par leur dernier contrôle, par titre.</summary>
    public IReadOnlyList<IntegrityDefect> Defects()
    {
        var paths = files.AllFiles().ToDictionary(f => f.Id, f => f.FullPath);
        using var connection = database.Open();
        return connection.Query<(long Id, long TitleId, string Title, long? Year, string Status, string? Level, string? Detail, string CheckedAt)>(
                """
                SELECT m.id, t.id, t.title, t.year, m.integrity_status, m.integrity_level, m.integrity_detail, m.integrity_checked_at
                FROM media_file m
                LEFT JOIN copy c ON c.id = m.copy_id
                LEFT JOIN episode e ON e.id = m.episode_id
                LEFT JOIN season s ON s.id = e.season_id
                JOIN title t ON t.id = coalesce(c.title_id, s.title_id)
                WHERE m.integrity_status IS NOT NULL AND m.integrity_status <> 'ok'
                ORDER BY t.sort_title, t.year, m.part_number, m.id;
                """)
            .Select(r => new IntegrityDefect(
                r.Id,
                r.TitleId,
                r.Title,
                r.Year is { } y ? (int)y : null,
                paths.GetValueOrDefault(r.Id, string.Empty),
                new IntegrityResult(IntegrityCodes.Status(r.Status), IntegrityCodes.Level(r.Level), r.Detail),
                r.CheckedAt))
            .ToList();
    }

    /// <summary>Nombre de fichiers déjà contrôlés, et combien sont en défaut.</summary>
    public (int Checked, int Defects) Counts()
    {
        using var connection = database.Open();
        var row = connection.QuerySingle<(long Checked, long Defects)>(
            "SELECT count(integrity_status), coalesce(sum(integrity_status <> 'ok'), 0) FROM media_file;");
        return ((int)row.Checked, (int)row.Defects);
    }

    /// <summary>Date de modification d'un fichier, telle qu'elle est gardée pour la reprise (UTC, à la milliseconde).</summary>
    public static string Stamp(DateTime modifiedUtc) =>
        modifiedUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
}
