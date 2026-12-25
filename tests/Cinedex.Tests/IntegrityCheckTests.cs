using System.Text;
using Cinedex.App.ViewModels;
using Cinedex.Core.Titles;
using Cinedex.Data;
using Cinedex.Media;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cinedex.Tests;

/// <summary>
/// Contrôle d'intégrité des vidéos : lecture de MediaInfo (sorties réelles de MediaInfo 26.10), contrôle en
/// lecture seule, reprise sans recontrôler les fichiers inchangés, arrêt, fichiers absents, vue « Fichiers en défaut ».
/// </summary>
public sealed class IntegrityCheckTests : IDisposable
{
    // Sorties réelles de MediaInfo 26.10 (abrégées) sur un MKV complet et le même coupé à 60 %.
    internal const string MediaInfoComplete = """
        {"creatingLibrary":{"name":"MediaInfoLib","version":"26.10"},
         "media":{"@ref":"ok.mkv","track":[{"@type":"General","VideoCount":"1","Format":"Matroska","FileSize":"6011288","Duration":"60.000"},
                                            {"@type":"Video","Format":"AVC","Width":"1920","Height":"1080"}]}}
        """;

    internal const string MediaInfoTruncated = """
        {"creatingLibrary":{"name":"MediaInfoLib","version":"26.10"},
         "media":{"@ref":"cut.mkv","track":[{"@type":"General","VideoCount":"1","Format":"Matroska","FileSize":"3606772","Duration":"60.000",
           "extra":{"IsTruncated":"Yes","ConformanceErrors":[{"Matroska":[{"GeneralCompliance":"File size is less than expected size (actual 3606772, expected >=6011288, offset 0x30)"}]}]}},
           {"@type":"Video","Format":"AVC","Width":"1920","Height":"1080"}]}}
        """;

    // Fichier de 200 000 octets aléatoires nommé .mkv : MediaInfo ne reconnaît aucun format.
    internal const string MediaInfoUnknown = """
        {"creatingLibrary":{"name":"MediaInfoLib","version":"26.10"},
         "media":{"@ref":"junk.mkv","track":[{"@type":"General","FileExtension":"mkv","FileSize":"200000","StreamSize":"200000"}]}}
        """;

    private readonly TempDirectory _temp = new();
    private readonly CatalogDatabase _db;
    private readonly TitleRepository _titles;
    private readonly MediaFileRepository _files;
    private readonly IntegrityRepository _integrity;
    private readonly string _tools;
    private readonly List<string> _runs = [];

    public IntegrityCheckTests()
    {
        _db = new CatalogDatabase(Path.Combine(_temp.Path, "cinedex.db"));
        _db.Initialize(_temp.Path);
        _titles = new TitleRepository(_db);
        _files = new MediaFileRepository(_db);
        _integrity = new IntegrityRepository(_db, _files);
        _tools = Directory.CreateDirectory(Path.Combine(_temp.Path, "tools")).FullName;
        File.WriteAllText(Path.Combine(_tools, "MediaInfo.exe"), string.Empty);
        File.WriteAllText(Path.Combine(_tools, "ffmpeg.exe"), string.Empty);
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Mediainfo_output_says_truncated_unknown_or_sound()
    {
        Assert.Equal(IntegrityStatus.Ok, IntegrityChecker.ParseMediaInfo(new ToolRun(0, MediaInfoComplete, [])).Status);

        var truncated = IntegrityChecker.ParseMediaInfo(new ToolRun(0, MediaInfoTruncated, []));
        Assert.Equal(IntegrityStatus.Truncated, truncated.Status);
        Assert.Contains("less than expected size", truncated.Detail, StringComparison.Ordinal);

        Assert.Equal(IntegrityStatus.Unreadable, IntegrityChecker.ParseMediaInfo(new ToolRun(0, MediaInfoUnknown, [])).Status);
        Assert.Equal(IntegrityStatus.Unreadable, IntegrityChecker.ParseMediaInfo(new ToolRun(0, "pas du json", [])).Status);
        Assert.Equal(IntegrityStatus.Unreadable, IntegrityChecker.ParseMediaInfo(new ToolRun(1, string.Empty, ["Erreur"])).Status);
    }

    [Fact]
    public void A_full_decode_with_error_messages_reports_them_with_their_count()
    {
        var errors = Enumerable.Range(0, 3).Select(_ => "[h264 @ 0x1] error while decoding MB 12 34").Append("[h264 @ 0x1] concealing 120 DC errors").ToList();
        var result = IntegrityChecker.ParseFull(new ToolRun(0, string.Empty, errors, ErrorCount: 57));

        Assert.Equal(IntegrityStatus.Errors, result.Status);
        Assert.Equal(IntegrityLevel.Full, result.Level);
        Assert.Contains("(+54)", result.Detail, StringComparison.Ordinal);
        Assert.Equal(IntegrityStatus.Ok, IntegrityChecker.ParseFull(new ToolRun(0, string.Empty, [])).Status);
    }

    [Fact]
    public void Ffprobe_alone_still_sees_a_partial_file()
    {
        var streams = """{"streams":[{"codec_type":"video"}]}""";
        Assert.Equal(IntegrityStatus.Ok, IntegrityChecker.ParseFfprobeQuick(new ToolRun(0, streams, [])).Status);
        Assert.Equal(IntegrityStatus.Truncated, IntegrityChecker.ParseFfprobeQuick(new ToolRun(0, streams, ["[mov,mp4 @ 0x1] stream 0, offset 0x30: partial file"])).Status);
        Assert.Equal(IntegrityStatus.Unreadable, IntegrityChecker.ParseFfprobeQuick(new ToolRun(0, """{"streams":[]}""", [])).Status);
    }

    [Fact]
    public async Task A_truncated_and_an_empty_file_are_reported_files_are_untouched_and_the_view_lists_them()
    {
        var good = Film("Heat", "heat.mkv", 4000);
        var cut = Film("Alien", "cut.mkv", 3000);
        var empty = Film("Brazil", "empty.mkv", 0);
        var before = Fingerprints();
        var vm = new IntegrityCheckViewModel(_integrity, Checker());

        await vm.StartCommand.ExecuteAsync(null);

        Assert.Equal(3, vm.CheckedCount);
        Assert.Equal(2, vm.FoundCount);
        Assert.Equal(["Alien (2000)", "Brazil (2000)"], vm.Defects.Select(d => d.Title).Order());
        Assert.Contains(vm.Defects, d => d.Defect.Result.Status == IntegrityStatus.Truncated && d.Detail!.Contains("expected", StringComparison.Ordinal));
        Assert.Contains(vm.Defects, d => d.Defect.Result.Status == IntegrityStatus.Empty);
        Assert.Equal(before, Fingerprints()); // lecture seule
        Assert.Equal([cut, empty], _titles.Query(new TitleQuery(Filter: QuickFilter.DamagedFiles)).Select(t => t.Id).Order());
        Assert.DoesNotContain(good, _titles.Query(new TitleQuery(Filter: QuickFilter.DamagedFiles)).Select(t => t.Id));
        Assert.Equal((3, 2), _integrity.Counts());
    }

    [Fact]
    public async Task A_second_run_skips_unchanged_files_and_rechecks_a_changed_one()
    {
        Film("Heat", "heat.mkv", 4000);
        Film("Alien", "alien.mkv", 4000);
        var vm = new IntegrityCheckViewModel(_integrity, Checker());
        await vm.StartCommand.ExecuteAsync(null);
        Assert.Equal(2, _runs.Count);

        _runs.Clear();
        await vm.StartCommand.ExecuteAsync(null);
        Assert.Empty(_runs);
        Assert.Equal(2, vm.SkippedCount);

        // Le fichier remplacé (autre taille) est recontrôlé, et lui seul.
        File.AppendAllText(Path.Combine(_temp.Path, "films", "alien.mkv"), "suite");
        await vm.StartCommand.ExecuteAsync(null);
        Assert.Single(_runs);
        Assert.Equal((1, 1), (vm.CheckedCount, vm.SkippedCount));
    }

    [Fact]
    public async Task A_full_check_decodes_files_already_sound_at_the_quick_level_but_not_defective_ones()
    {
        Film("Heat", "heat.mkv", 4000);
        Film("Alien", "cut.mkv", 4000);
        var vm = new IntegrityCheckViewModel(_integrity, Checker(decodeErrors: ["[h264 @ 0x1] error while decoding MB 12 34"]));
        await vm.StartCommand.ExecuteAsync(null);
        _runs.Clear();

        vm.FullCheck = true;
        await vm.StartCommand.ExecuteAsync(null);

        // Heat repasse (rapide, puis décodage) ; Alien, déjà tronqué, n'est pas décodé pour rien.
        Assert.Equal(["MediaInfo heat.mkv", "ffmpeg heat.mkv"], _runs);
        var heat = Assert.Single(vm.Defects, d => d.Title.StartsWith("Heat", StringComparison.Ordinal));
        Assert.Equal(IntegrityStatus.Errors, heat.Defect.Result.Status);
        Assert.Equal(IntegrityLevel.Full, heat.Defect.Result.Level);
    }

    [Fact]
    public async Task Stopping_keeps_what_was_checked_and_the_next_run_resumes()
    {
        for (var i = 0; i < 5; i++)
        {
            Film($"Film {i}", $"f{i}.mkv", 1000);
        }

        IntegrityCheckViewModel vm = null!;
        vm = new IntegrityCheckViewModel(_integrity, Checker(afterRun: () =>
        {
            if (_runs.Count == 2)
            {
                vm.CancelCommand.Execute(null);
            }
        }));

        await vm.StartCommand.ExecuteAsync(null);
        Assert.Contains("Relancer", vm.Message, StringComparison.Ordinal);
        Assert.Equal(2, vm.CheckedCount);
        Assert.False(vm.IsRunning);

        _runs.Clear();
        var resumed = new IntegrityCheckViewModel(_integrity, Checker());
        await resumed.StartCommand.ExecuteAsync(null);
        Assert.Equal((3, 2), (resumed.CheckedCount, resumed.SkippedCount));
    }

    [Fact]
    public async Task Absent_files_are_counted_not_recorded_and_the_selection_limits_the_check()
    {
        var heat = Film("Heat", "heat.mkv", 1000);
        Film("Alien", "alien.mkv", 1000);
        File.Delete(Path.Combine(_temp.Path, "films", "alien.mkv"));
        var vm = new IntegrityCheckViewModel(_integrity, Checker());
        await vm.StartCommand.ExecuteAsync(null);
        Assert.Equal((1, 1), (vm.CheckedCount, vm.AbsentCount));
        Assert.Contains("débranché", vm.Message, StringComparison.Ordinal);
        Assert.Equal((1, 0), _integrity.Counts());

        var other = Film("Brazil", "brazil.mkv", 1000);
        _runs.Clear();
        var selection = new IntegrityCheckViewModel(_integrity, Checker(), [heat, other]);
        Assert.True(selection.SelectionOnly);
        await selection.StartCommand.ExecuteAsync(null);
        Assert.Equal(["MediaInfo brazil.mkv"], _runs);
    }

    [Fact]
    public async Task Real_mediainfo_flags_a_truncated_matroska_file()
    {
        var mediaInfo = BundledMediaInfo();
        Assert.SkipUnless(mediaInfo is not null, "MediaInfo absent de publish\\win-x64\\tools sur ce poste.");
        var complete = Path.Combine(_temp.Path, "complet.mkv");
        var cut = Path.Combine(_temp.Path, "coupé.mkv");
        var bytes = Matroska(frames: 1500, frameBytes: 4000);
        File.WriteAllBytes(complete, bytes);
        File.WriteAllBytes(cut, bytes[..(bytes.Length * 6 / 10)]);
        var checker = new IntegrityChecker(new MediaProbe(mediaInfoPath: mediaInfo));

        Assert.Equal(IntegrityStatus.Ok, (await checker.CheckAsync(complete, IntegrityLevel.Quick, TestContext.Current.CancellationToken)).Status);
        var result = await checker.CheckAsync(cut, IntegrityLevel.Quick, TestContext.Current.CancellationToken);
        Assert.Equal(IntegrityStatus.Truncated, result.Status);
    }

    [Theory]
    [InlineData(13)]
    [InlineData(15)]
    public void Upgrading_to_schema_17_adds_the_integrity_columns(int from)
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "cinedex.db");
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true, Pooling = false }.ToString()))
        {
            connection.Open();
            new Migrator(NullLogger<CatalogDatabase>.Instance).Apply(connection, [.. Migrator.All.Where(m => m.Version <= from)]);
            connection.Execute(
                """
                INSERT INTO title (id, kind, title, sort_title, year) VALUES (1, 'movie', 'Heat', 'HEAT', 1995);
                INSERT INTO copy (id, title_id) VALUES (1, 1);
                INSERT INTO media_file (id, copy_id, path, size_bytes) VALUES (1, 1, 'C:\\films\\heat.mkv', 10);
                """);
        }

        var db = new CatalogDatabase(path);
        Assert.Contains(17, db.Initialize(temp.Path).AppliedVersions);

        var integrity = new IntegrityRepository(db, new MediaFileRepository(db));
        Assert.Equal((0, 0), integrity.Counts());
        integrity.Save(1, new IntegrityResult(IntegrityStatus.Truncated, IntegrityLevel.Quick, "court"), 10, IntegrityRepository.Stamp(DateTime.UtcNow));
        Assert.Equal((1, 1), integrity.Counts());
        Assert.Single(new TitleRepository(db).Query(new TitleQuery(Filter: QuickFilter.DamagedFiles)));
    }

    private long Film(string title, string file, int bytes)
    {
        var id = _titles.Add(new NewTitle(TitleKind.Movie, title, 2000));
        var folder = Directory.CreateDirectory(Path.Combine(_temp.Path, "films")).FullName;
        var path = Path.Combine(folder, file);
        File.WriteAllBytes(path, new byte[bytes]);
        _files.Attach(id, path, bytes);
        return id;
    }

    /// <summary>
    /// Contrôleur dont les outils sont simulés : MediaInfo répond « tronqué » pour un fichier dont le nom commence
    /// par « cut », « complet » sinon ; ffmpeg renvoie les erreurs de décodage données.
    /// </summary>
    private IntegrityChecker Checker(IReadOnlyList<string>? decodeErrors = null, Action? afterRun = null) =>
        new(new MediaProbe(mediaInfoPath: Path.Combine(_tools, "MediaInfo.exe")), Path.Combine(_tools, "ffmpeg.exe"))
        {
            Runner = (exe, args, _, _) =>
            {
                var file = Path.GetFileName(args.First(a => Path.IsPathRooted(a) && File.Exists(a)));
                var tool = Path.GetFileNameWithoutExtension(exe);
                lock (_runs)
                {
                    _runs.Add($"{tool} {file}");
                }

                var run = tool == "ffmpeg"
                    ? new ToolRun(0, string.Empty, decodeErrors ?? [])
                    : new ToolRun(0, file.StartsWith("cut", StringComparison.Ordinal) ? MediaInfoTruncated : MediaInfoComplete, []);
                afterRun?.Invoke();
                return Task.FromResult(run);
            },
        };

    private Dictionary<string, (long, DateTime)> Fingerprints() =>
        Directory.GetFiles(Path.Combine(_temp.Path, "films")).ToDictionary(f => f, f => (new FileInfo(f).Length, File.GetLastWriteTimeUtc(f)));

    private static string? BundledMediaInfo()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "publish", "win-x64", "tools", "MediaInfo", "MediaInfo.exe");
            if (OperatingSystem.IsWindows() && File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>Un petit Matroska valide : en-tête EBML, segment, infos, une piste vidéo AVC et des grappes d'images.</summary>
    internal static byte[] Matroska(int frames, int frameBytes)
    {
        static byte[] Size(long n)
        {
            for (var length = 1; length <= 8; length++)
            {
                if (n < (1L << (7 * length)) - 1)
                {
                    var bytes = new byte[length];
                    for (var i = 0; i < length; i++)
                    {
                        bytes[length - 1 - i] = (byte)(n >> (8 * i));
                    }

                    bytes[0] |= (byte)(1 << (8 - length));
                    return bytes;
                }
            }

            throw new ArgumentOutOfRangeException(nameof(n));
        }

        static byte[] El(byte[] id, byte[] payload) => [.. id, .. Size(payload.Length), .. payload];
        static byte[] UInt(byte[] id, long value, int length)
        {
            var bytes = new byte[length];
            for (var i = 0; i < length; i++)
            {
                bytes[length - 1 - i] = (byte)(value >> (8 * i));
            }

            return El(id, bytes);
        }

        static byte[] Text(byte[] id, string value) => El(id, Encoding.ASCII.GetBytes(value));

        var header = El([0x1A, 0x45, 0xDF, 0xA3], [.. UInt([0x42, 0x86], 1, 1), .. UInt([0x42, 0xF7], 1, 1), .. UInt([0x42, 0xF2], 4, 1), .. UInt([0x42, 0xF3], 8, 1), .. Text([0x42, 0x82], "matroska"), .. UInt([0x42, 0x87], 4, 1), .. UInt([0x42, 0x85], 2, 1)]);
        var duration = BitConverter.GetBytes((double)frames * 40);
        if (BitConverter.IsLittleEndian)
        {
            Array.Reverse(duration);
        }

        var info = El([0x15, 0x49, 0xA9, 0x66], [.. UInt([0x2A, 0xD7, 0xB1], 1_000_000, 3), .. El([0x44, 0x89], duration), .. Text([0x4D, 0x80], "test"), .. Text([0x57, 0x41], "test")]);
        var video = El([0xE0], [.. UInt([0xB0], 1920, 2), .. UInt([0xBA], 1080, 2)]);
        var track = El([0xAE], [.. UInt([0xD7], 1, 1), .. UInt([0x73, 0xC5], 1, 1), .. UInt([0x83], 1, 1), .. Text([0x86], "V_MPEG4/ISO/AVC"), .. video]);
        var tracks = El([0x16, 0x54, 0xAE, 0x6B], track);
        var random = new Random(7);
        var clusters = new List<byte>();
        for (var c = 0; c < frames / 25; c++)
        {
            var blocks = new List<byte>();
            for (var f = 0; f < 25; f++)
            {
                var data = new byte[frameBytes];
                random.NextBytes(data);
                blocks.AddRange(El([0xA3], [0x81, (byte)(f * 40 >> 8), (byte)(f * 40), f == 0 ? (byte)0x80 : (byte)0x00, .. data]));
            }

            clusters.AddRange(El([0x1F, 0x43, 0xB6, 0x75], [.. UInt([0xE7], c * 1000, 4), .. blocks]));
        }

        return [.. header, .. El([0x18, 0x53, 0x80, 0x67], [.. info, .. tracks, .. clusters])];
    }
}
