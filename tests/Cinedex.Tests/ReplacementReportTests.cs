using System.Text;
using Cinedex.App.ViewModels;
using Cinedex.Core.Titles;
using Cinedex.Data;
using Dapper;

namespace Cinedex.Tests;

/// <summary>
/// Rapport « fichiers à remplacer » : score par titre, raisons, titres sans caractéristiques à part, export
/// CSV. Lecture seule : le rapport ne touche à aucun fichier.
/// </summary>
public sealed class ReplacementReportTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly CatalogDatabase _db;

    public ReplacementReportTests()
    {
        _db = new CatalogDatabase(Path.Combine(_temp.Path, "cinedex.db"));
        _db.Initialize(_temp.Path);
    }

    public void Dispose() => _temp.Dispose();

    private long File(string title, int year, string path, string? codec, int? height, string[] audio, string[] subtitles)
    {
        using var connection = _db.Open();
        var id = connection.ExecuteScalar<long>("INSERT INTO title (kind, title, sort_title, year) VALUES ('movie', @title, upper(@title), @year) RETURNING id;", new { title, year });
        var copy = connection.ExecuteScalar<long>("INSERT INTO copy (title_id) VALUES (@id) RETURNING id;", new { id });
        AddFile(copy, path, codec, height, audio, subtitles);
        return id;
    }

    private void AddFile(long copy, string path, string? codec, int? height, string[] audio, string[] subtitles)
    {
        using var connection = _db.Open();
        var file = connection.ExecuteScalar<long>(
            "INSERT INTO media_file (copy_id, path, video_codec, height) VALUES (@copy, @path, @codec, @height) RETURNING id;",
            new { copy, path, codec, height });
        connection.Execute("INSERT INTO audio_track (media_file_id, language, position) VALUES (@file, @language, 0);", audio.Select(language => new { file, language }));
        connection.Execute("INSERT INTO subtitle_track (media_file_id, language, position) VALUES (@file, @language, 0);", subtitles.Select(language => new { file, language }));
    }

    [Theory]
    [InlineData("fr", "fr", true)]
    [InlineData("fr-FR", "fr", true)]
    [InlineData("fre", "fr", true)]
    [InlineData("fra", "fr", true)]
    [InlineData("French", "fr", true)]
    [InlineData("eng", "fr", false)]
    [InlineData("eng", "en", true)]
    [InlineData(null, "fr", false)]
    public void Track_languages_are_recognised_in_every_form(string? track, string language, bool expected) =>
        Assert.Equal(expected, ReplacementScore.IsLanguage(track, language));

    [Theory]
    [InlineData("MPEG Video", true)]
    [InlineData("mpeg2video", true)]
    [InlineData("MPEG-4 Visual", true)]
    [InlineData("XviD", true)]
    [InlineData("VC-1", true)]
    [InlineData("AVC", false)]
    [InlineData("h264", false)]
    [InlineData("HEVC", false)]
    [InlineData("AV1", false)]
    [InlineData(null, false)]
    public void Old_codecs_are_recognised(string? codec, bool expected) => Assert.Equal(expected, ReplacementScore.IsObsoleteCodec(codec));

    [Fact]
    public void Each_defect_adds_its_weight_and_its_reason()
    {
        var weights = ReplacementWeights.Default;
        var sdOldNoFrench = new FileQuality(1, "Vieux", 1990, "a.avi", "XviD", 480, ["eng"], 0);
        var item = ReplacementScore.Evaluate(sdOldNoFrench, weights);

        Assert.Equal(100, item.Score); // 40 + 25 + 10 + 25, borné à 100
        Assert.Equal(4, item.Reasons.Count);
        Assert.Contains(item.Reasons, r => r.Contains("480", StringComparison.Ordinal));
        Assert.Contains(item.Reasons, r => r.Contains("XviD", StringComparison.Ordinal));

        var good = ReplacementScore.Evaluate(new FileQuality(2, "Bon", 2020, "b.mkv", "HEVC", 2160, ["fre", "eng"], 2), weights);
        Assert.Equal(0, good.Score);
        Assert.Empty(good.Reasons);

        var hd = ReplacementScore.Evaluate(new FileQuality(3, "720", 2010, "c.mkv", "AVC", 720, ["fr"], 1), weights);
        Assert.Equal(weights.Hd720, hd.Score);
    }

    [Fact]
    public void The_report_sorts_by_score_judges_a_title_on_its_best_file_and_lists_unread_titles_apart()
    {
        var old = File("Vieux film", 1990, "Vieux.avi", "XviD", 480, ["eng"], []);
        var hd = File("Film 720", 2010, "720.mkv", "AVC", 720, ["fr"], ["fr"]);
        var good = File("Bon film", 2020, "Bon.mkv", "HEVC", 2160, ["fre"], ["eng"]);
        var unread = File("Pas lu", 2001, "PasLu.mkv", null, null, [], []);

        // Deux fichiers : un mauvais et un bon. Le bon suffit.
        var twice = File("Deux versions", 2005, "Deux-SD.avi", "MPEG-4 Visual", 576, ["eng"], []);
        using (var connection = _db.Open())
        {
            var copy = connection.ExecuteScalar<long>("SELECT id FROM copy WHERE title_id = @twice;", new { twice });
            AddFile(copy, "Deux-HD.mkv", "AVC", 1080, ["fr"], ["fr"]);
        }

        var (scored, without) = ReplacementScore.Report(new ReplacementRepository(_db).Files(), ReplacementWeights.Default);

        Assert.Equal([old, hd, good, twice], scored.Select(i => i.TitleId)); // à score égal (0), ordre du titre
        Assert.Equal(0, scored.Single(i => i.TitleId == twice).Score);
        Assert.Equal("Deux-HD.mkv", scored.Single(i => i.TitleId == twice).File.Path);
        Assert.Equal([unread], without.Select(f => f.TitleId));
    }

    [Fact]
    public void The_window_keeps_its_weights_hides_titles_without_defects_and_exports_a_neutralised_csv()
    {
        File("=HYPERLINK(\"http://x\")", 1990, "x.avi", "XviD", 480, ["eng"], []);
        File("Bon film", 2020, "Bon.mkv", "HEVC", 2160, ["fre"], ["eng"]);
        File("Pas lu", 2001, "PasLu.mkv", null, null, [], []);
        var settings = new SettingsStore(_db);

        var vm = new ReplacementReportViewModel(new ReplacementRepository(_db), settings);
        Assert.Single(vm.Rows);
        Assert.True(vm.HasUnread);
        vm.OnlyWithDefects = false;
        Assert.Equal(2, vm.Rows.Count);

        vm.NoSubtitles = 0;
        vm.AudioLanguage = "en";
        Assert.Equal(40 + 25, vm.Rows[0].Score);

        // Les poids sont gardés dans le catalogue.
        var again = new ReplacementReportViewModel(new ReplacementRepository(_db), settings);
        Assert.Equal(0, again.NoSubtitles);
        Assert.Equal("en", again.AudioLanguage);
        again.ResetWeights();
        Assert.Equal(ReplacementWeights.Default, new ReplacementReportViewModel(new ReplacementRepository(_db), settings).Weights);

        var csv = Path.Combine(_temp.Path, "rapport.csv");
        Assert.Equal(2, again.ExportTo(csv));
        var text = System.IO.File.ReadAllText(csv, Encoding.UTF8);
        Assert.Contains("'=HYPERLINK", text, StringComparison.Ordinal);
        Assert.Contains("Pas lu", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Bon film", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_report_reads_without_writing()
    {
        File("Vieux film", 1990, "Vieux.avi", "XviD", 480, ["eng"], []);
        using var connection = _db.Open();
        var before = connection.ExecuteScalar<long>("PRAGMA data_version;");
        var changes = connection.ExecuteScalar<long>("SELECT total_changes();");

        _ = new ReplacementReportViewModel(new ReplacementRepository(_db), settings: null);

        Assert.Equal(changes, connection.ExecuteScalar<long>("SELECT total_changes();"));
        Assert.Equal(before, connection.ExecuteScalar<long>("PRAGMA data_version;"));
    }
}
