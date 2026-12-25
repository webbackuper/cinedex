using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Cinedex.Core.Titles;

namespace Cinedex.Media;

/// <summary>Sortie d'un outil lancé pour un contrôle : code de retour, sortie standard, premières lignes d'erreur.</summary>
public sealed record ToolRun(int ExitCode, string Output, IReadOnlyList<string> Errors, int ErrorCount = -1)
{
    /// <summary>Nombre total de lignes d'erreur, y compris celles qui n'ont pas été gardées.</summary>
    public int TotalErrors => ErrorCount < 0 ? Errors.Count : ErrorCount;
}

/// <summary>
/// Contrôle d'intégrité des fichiers vidéo, en lecture seule : aucun fichier n'est modifié, déplacé ni réparé.
/// <list type="bullet">
/// <item>Rapide : MediaInfo (fourni) lit les en-têtes et la structure et repère un fichier tronqué (plus court
/// que ce qu'annonce son en-tête), vide ou méconnaissable. Il ne voit pas une image abîmée au milieu du film.</item>
/// <item>Complet : décode tout le fichier avec ffmpeg, ou à défaut ffprobe, s'ils sont installés sur le poste
/// (Cinedex ne les fournit pas). Long : de l'ordre de la durée du film divisée par la vitesse du poste.</item>
/// </list>
/// Les outils sont lancés sans shell, en priorité basse (processeur et disque sous Windows), un fichier à la fois.
/// </summary>
public sealed class IntegrityChecker
{
    private const int MaxOutputChars = 4 * 1024 * 1024;
    private const int MaxErrorLines = 200;

    public IntegrityChecker(MediaProbe probe, string? ffmpegPath = null)
    {
        ArgumentNullException.ThrowIfNull(probe);
        MediaInfoPath = probe.MediaInfoPath;
        FfprobePath = probe.FfprobePath;
        var executable = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
        FfmpegPath = MediaProbe.Resolve(ffmpegPath, executable, Path.Combine("tools", "ffmpeg"))
            ?? (FfprobePath is { } ffprobe && Path.GetDirectoryName(ffprobe) is { } folder && File.Exists(Path.Combine(folder, executable))
                ? Path.Combine(folder, executable)
                : null);
    }

    public string? MediaInfoPath { get; }

    public string? FfprobePath { get; }

    public string? FfmpegPath { get; }

    /// <summary>Remplace le lancement des outils (tests).</summary>
    internal Func<string, IReadOnlyList<string>, bool, CancellationToken, Task<ToolRun>>? Runner { get; init; }

    public bool CanCheckQuick => MediaInfoPath is not null || FfprobePath is not null;

    public bool CanCheckFull => FfmpegPath is not null || FfprobePath is not null;

    public string? QuickTool => MediaInfoPath is not null ? "MediaInfo" : FfprobePath is not null ? "ffprobe" : null;

    public string? FullTool => FfmpegPath is not null ? "ffmpeg" : FfprobePath is not null ? "ffprobe" : null;

    /// <summary>
    /// Contrôle un fichier. Le contrôle complet commence par le rapide : un fichier tronqué ou méconnaissable
    /// n'est pas décodé pour rien. Lève <see cref="FileNotFoundException"/> si le fichier n'est pas là.
    /// </summary>
    public async Task<IntegrityResult> CheckAsync(string file, IntegrityLevel level, CancellationToken cancellationToken = default)
    {
        var full = Path.GetFullPath(file);
        var info = new FileInfo(full);
        if (!info.Exists)
        {
            throw new FileNotFoundException(null, full);
        }

        if (info.Length == 0)
        {
            return new IntegrityResult(IntegrityStatus.Empty, IntegrityLevel.Quick);
        }

        var quick = MediaInfoPath is { } mediaInfo
            ? ParseMediaInfo(await RunAsync(mediaInfo, ["--Output=JSON", full], false, cancellationToken).ConfigureAwait(false))
            : FfprobePath is { } ffprobe
                ? ParseFfprobeQuick(await RunAsync(ffprobe, ["-v", "error", "-show_entries", "stream=codec_type", "-of", "json", "--", full], false, cancellationToken).ConfigureAwait(false))
                : throw new InvalidOperationException("Ni MediaInfo ni ffprobe.");
        if (quick.IsDefect || level == IntegrityLevel.Quick || !CanCheckFull)
        {
            return quick;
        }

        var run = FfmpegPath is { } ffmpeg
            ? await RunAsync(ffmpeg, ["-nostdin", "-hide_banner", "-v", "error", "-i", full, "-f", "null", "-"], true, cancellationToken).ConfigureAwait(false)
            : await RunAsync(FfprobePath!, ["-v", "error", "-count_frames", "-show_entries", "stream=nb_read_frames", "-of", "json", "--", full], true, cancellationToken).ConfigureAwait(false);
        return ParseFull(run);
    }

    /// <summary>Lecture de la sortie JSON de MediaInfo : <c>IsTruncated</c>, format et pistes reconnus.</summary>
    internal static IntegrityResult ParseMediaInfo(ToolRun run)
    {
        if (run.ExitCode != 0)
        {
            return new IntegrityResult(IntegrityStatus.Unreadable, IntegrityLevel.Quick, Summary(run));
        }

        try
        {
            using var doc = JsonDocument.Parse(run.Output);
            if (!doc.RootElement.TryGetProperty("media", out var media) || media.ValueKind != JsonValueKind.Object
                || !media.TryGetProperty("track", out var tracks) || tracks.ValueKind != JsonValueKind.Array)
            {
                return new IntegrityResult(IntegrityStatus.Unreadable, IntegrityLevel.Quick);
            }

            var list = tracks.EnumerateArray().ToList();
            var general = list.FirstOrDefault(t => Type(t) == "General");
            if (general.ValueKind == JsonValueKind.Object && general.TryGetProperty("extra", out var extra) && extra.ValueKind == JsonValueKind.Object)
            {
                if (extra.TryGetProperty("IsTruncated", out var truncated) && truncated.ValueKind == JsonValueKind.String
                    && string.Equals(truncated.GetString(), "Yes", StringComparison.OrdinalIgnoreCase))
                {
                    var detail = extra.TryGetProperty("ConformanceErrors", out var errors) ? FirstText(errors) : null;
                    return new IntegrityResult(IntegrityStatus.Truncated, IntegrityLevel.Quick, detail);
                }
            }

            var playable = list.Any(t => Type(t) is "Video" or "Audio");
            var recognized = general.ValueKind == JsonValueKind.Object && general.TryGetProperty("Format", out _);
            return playable && recognized
                ? new IntegrityResult(IntegrityStatus.Ok, IntegrityLevel.Quick)
                : new IntegrityResult(IntegrityStatus.Unreadable, IntegrityLevel.Quick);
        }
        catch (JsonException)
        {
            return new IntegrityResult(IntegrityStatus.Unreadable, IntegrityLevel.Quick);
        }
    }

    /// <summary>Contrôle rapide par ffprobe (sans MediaInfo) : pistes lues, et messages d'erreur à la lecture des en-têtes.</summary>
    internal static IntegrityResult ParseFfprobeQuick(ToolRun run)
    {
        var detail = Summary(run);
        if (run.ExitCode != 0)
        {
            return new IntegrityResult(IntegrityStatus.Unreadable, IntegrityLevel.Quick, detail);
        }

        if (run.Errors.Any(e => e.Contains("partial file", StringComparison.OrdinalIgnoreCase)
            || e.Contains("truncat", StringComparison.OrdinalIgnoreCase)
            || e.Contains("end of file", StringComparison.OrdinalIgnoreCase)))
        {
            return new IntegrityResult(IntegrityStatus.Truncated, IntegrityLevel.Quick, detail);
        }

        try
        {
            using var doc = JsonDocument.Parse(run.Output);
            var playable = doc.RootElement.TryGetProperty("streams", out var streams) && streams.ValueKind == JsonValueKind.Array
                && streams.EnumerateArray().Any(s => s.TryGetProperty("codec_type", out var t) && t.GetString() is "video" or "audio");
            return !playable
                ? new IntegrityResult(IntegrityStatus.Unreadable, IntegrityLevel.Quick, detail)
                : run.Errors.Count > 0
                    ? new IntegrityResult(IntegrityStatus.Errors, IntegrityLevel.Quick, detail)
                    : new IntegrityResult(IntegrityStatus.Ok, IntegrityLevel.Quick);
        }
        catch (JsonException)
        {
            return new IntegrityResult(IntegrityStatus.Unreadable, IntegrityLevel.Quick, detail);
        }
    }

    /// <summary>Décodage complet : chaque message d'erreur de l'outil est une image ou un paquet illisible.</summary>
    internal static IntegrityResult ParseFull(ToolRun run) =>
        run.TotalErrors > 0
            ? new IntegrityResult(IntegrityStatus.Errors, IntegrityLevel.Full, Summary(run))
            : run.ExitCode != 0
                ? new IntegrityResult(IntegrityStatus.Unreadable, IntegrityLevel.Full)
                : new IntegrityResult(IntegrityStatus.Ok, IntegrityLevel.Full);

    /// <summary>Les trois premiers messages distincts, et combien il y en a en tout.</summary>
    private static string? Summary(ToolRun run)
    {
        if (run.TotalErrors == 0)
        {
            return null;
        }

        var first = string.Join(" | ", run.Errors.Distinct(StringComparer.Ordinal).Take(3));
        var text = run.TotalErrors > 3 ? $"{first} (+{run.TotalErrors - 3})" : first;
        return text.Length > 500 ? text[..500] : text;
    }

    private static string? Type(JsonElement track) =>
        track.ValueKind == JsonValueKind.Object && track.TryGetProperty("@type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;

    private static string? FirstText(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Array => element.EnumerateArray().Select(FirstText).FirstOrDefault(t => t is not null),
        JsonValueKind.Object => element.EnumerateObject().Select(p => FirstText(p.Value)).FirstOrDefault(t => t is not null),
        _ => null,
    };

    private Task<ToolRun> RunAsync(string executable, IReadOnlyList<string> args, bool longRun, CancellationToken cancellationToken) =>
        Runner is { } runner ? runner(executable, args, longRun, cancellationToken) : RunProcessAsync(executable, args, longRun, cancellationToken);

    private static async Task<ToolRun> RunProcessAsync(string executable, IReadOnlyList<string> args, bool longRun, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo(executable)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        using var process = Process.Start(info) ?? throw new InvalidOperationException(executable);
        try
        {
            // Priorité « inactive » : sous Windows, elle abaisse aussi la priorité des lectures sur le disque.
            process.PriorityClass = ProcessPriorityClass.Idle;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or PlatformNotSupportedException)
        {
            // Processus déjà fini, ou système qui refuse : le contrôle se fait quand même.
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (!longRun)
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
        }

        try
        {
            var output = ReadBoundedAsync(process.StandardOutput, timeout.Token);
            var errors = ReadLinesAsync(process.StandardError, timeout.Token);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            var (lines, count) = await errors.ConfigureAwait(false);
            return new ToolRun(process.ExitCode, await output.ConfigureAwait(false), lines, count);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Déjà fini.
            }

            if (!cancellationToken.IsCancellationRequested)
            {
                return new ToolRun(-1, string.Empty, ["timeout"]);
            }

            throw;
        }
    }

    private static async Task<string> ReadBoundedAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();
        var buffer = new char[8192];
        int read;
        while ((read = await reader.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (builder.Length < MaxOutputChars)
            {
                builder.Append(buffer, 0, Math.Min(read, MaxOutputChars - builder.Length));
            }
        }

        return builder.ToString();
    }

    /// <summary>Toutes les lignes d'erreur sont lues (l'outil ne doit pas se bloquer), seules les premières sont gardées.</summary>
    private static async Task<(IReadOnlyList<string> Lines, int Count)> ReadLinesAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        var lines = new List<string>();
        var count = 0;
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            if (line.Trim() is not { Length: > 0 } text)
            {
                continue;
            }

            count++;
            if (lines.Count < MaxErrorLines)
            {
                lines.Add(text.Length > 300 ? text[..300] : text);
            }
        }

        return (lines, count);
    }
}
