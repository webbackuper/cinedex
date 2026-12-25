using System.Globalization;
using Cinedex.Core.Localization;

namespace Cinedex.Core.Titles;

/// <summary>
/// Poids du score « à remplacer », réglables dans le rapport. Chaque défaut ajoute son poids ; le score est
/// borné à 100. <see cref="AudioLanguage"/> est un code de langue (ISO 639-1, « fr »).
/// </summary>
public sealed record ReplacementWeights(
    int StandardDefinition = 40,
    int Hd720 = 15,
    int MissingAudioLanguage = 25,
    int NoSubtitles = 10,
    int ObsoleteCodec = 25,
    string AudioLanguage = "fr")
{
    public static ReplacementWeights Default { get; } = new();
}

/// <summary>Un fichier vidéo d'un titre, avec ce que la lecture des caractéristiques techniques en a retenu.</summary>
public sealed record FileQuality(
    long TitleId,
    string Title,
    int? Year,
    string? Path,
    string? VideoCodec,
    int? Height,
    IReadOnlyList<string> AudioLanguages,
    int SubtitleCount)
{
    /// <summary>Ni codec ni hauteur connus : MediaInfo n'a pas encore été passé sur ce fichier.</summary>
    public bool HasCharacteristics => !string.IsNullOrWhiteSpace(VideoCodec) || Height is > 0;
}

/// <summary>Un titre du rapport : son meilleur fichier, le score de celui-ci et les raisons du score.</summary>
public sealed record ReplacementItem(FileQuality File, int Score, IReadOnlyList<string> Reasons)
{
    public long TitleId => File.TitleId;
}

/// <summary>
/// Score « à remplacer » d'un fichier vidéo : définition, langue des pistes audio, sous-titres, codec. Un
/// rapport seulement : rien n'est supprimé ni remplacé. Un titre qui a plusieurs fichiers est jugé sur le
/// meilleur (celui de plus petit score) : un bon fichier suffit à ne pas avoir à le remplacer.
/// </summary>
public static class ReplacementScore
{
    /// <summary>
    /// Codecs d'avant H.264, sous les noms que donnent MediaInfo (« Format ») et ffprobe (« codec_name »). Données,
    /// pas des textes à traduire : en chaîne brute, que l'extraction des textes ignore.
    /// </summary>
    private static readonly HashSet<string> Obsolete = new(
        """
        MPEG Video|MPEG-1 Video|MPEG-2 Video|mpeg1video|mpeg2video|MPEG-4 Visual|mpeg4|DivX|XviD|msmpeg4|msmpeg4v2|msmpeg4v3
        VC-1|vc1|WMV1|WMV2|WMV3|wmv1|wmv2|wmv3|H.263|h263|RealVideo|rv10|rv20|rv30|rv40|Sorenson Spark|flv1|svq1|svq3|cinepak|Theora
        """.Split(['|', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Codes ISO 639-1, puis leurs formes ISO 639-2 et leurs noms usuels (MediaInfo écrit « fr », ffprobe « fre » ou
    /// « fra »). Une ligne par langue, en chaîne brute comme ci-dessus.
    /// </summary>
    private static readonly Dictionary<string, string[]> Aliases =
        """
        fr|fre|fra|french|français|francais
        en|eng|english|anglais
        de|ger|deu|german|deutsch|allemand
        es|spa|spanish|español|espagnol
        it|ita|italian|italiano|italien
        pt|por|portuguese|português|portugais
        ja|jpn|japanese|japonais
        zh|chi|zho|chinese|chinois
        ru|rus|russian|russe
        ar|ara|arabic|arabe
        hi|hin|hindi
        nl|dut|nld|dutch|néerlandais
        """.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(line => line.Split('|'))
        .ToDictionary(parts => parts[0], parts => parts[1..], StringComparer.OrdinalIgnoreCase);

    public static bool IsObsoleteCodec(string? codec) =>
        !string.IsNullOrWhiteSpace(codec) && (Obsolete.Contains(codec.Trim()) || codec.Contains("DivX", StringComparison.OrdinalIgnoreCase) || codec.Contains("XviD", StringComparison.OrdinalIgnoreCase));

    /// <summary>« fr », « fr-FR », « fre », « fra » et « French » désignent tous le français.</summary>
    public static bool IsLanguage(string? trackLanguage, string language)
    {
        if (string.IsNullOrWhiteSpace(trackLanguage) || string.IsNullOrWhiteSpace(language))
        {
            return false;
        }

        var track = trackLanguage.Trim();
        var dash = track.IndexOfAny(['-', '_']);
        if (dash > 0)
        {
            track = track[..dash];
        }

        var code = language.Trim();
        return string.Equals(track, code, StringComparison.OrdinalIgnoreCase) ||
               (Aliases.TryGetValue(code, out var names) && names.Contains(track, StringComparer.OrdinalIgnoreCase));
    }

    public static ReplacementItem Evaluate(FileQuality file, ReplacementWeights weights)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(weights);
        var score = 0;
        var reasons = new List<string>();
        if (file.Height is > 0 and < 700)
        {
            score += weights.StandardDefinition;
            reasons.Add(Tr.F("Définition standard ({0}p)", file.Height.Value));
        }
        else if (file.Height is >= 700 and < 1000)
        {
            score += weights.Hd720;
            reasons.Add(Tr.T("720p seulement"));
        }

        if (!file.AudioLanguages.Any(l => IsLanguage(l, weights.AudioLanguage)))
        {
            score += weights.MissingAudioLanguage;
            reasons.Add(file.AudioLanguages.Count == 0
                ? Tr.T("Langue des pistes audio inconnue")
                : Tr.F("Pas de piste audio en {0}", LanguageName(weights.AudioLanguage)));
        }

        if (file.SubtitleCount == 0)
        {
            score += weights.NoSubtitles;
            reasons.Add(Tr.T("Aucun sous-titre"));
        }

        if (IsObsoleteCodec(file.VideoCodec))
        {
            score += weights.ObsoleteCodec;
            reasons.Add(Tr.F("Codec ancien ({0})", file.VideoCodec!));
        }

        return new ReplacementItem(file, Math.Clamp(score, 0, 100), reasons);
    }

    /// <summary>
    /// Le rapport : un élément par titre (son meilleur fichier), score décroissant puis titre ; les titres dont
    /// aucun fichier n'a de caractéristiques techniques sont rendus à part, sans score.
    /// </summary>
    public static (IReadOnlyList<ReplacementItem> Scored, IReadOnlyList<FileQuality> WithoutCharacteristics) Report(
        IEnumerable<FileQuality> files, ReplacementWeights weights)
    {
        ArgumentNullException.ThrowIfNull(files);
        var scored = new List<ReplacementItem>();
        var unknown = new List<FileQuality>();
        foreach (var title in files.GroupBy(f => f.TitleId))
        {
            var known = title.Where(f => f.HasCharacteristics).ToList();
            if (known.Count == 0)
            {
                unknown.Add(title.First());
                continue;
            }

            scored.Add(known.Select(f => Evaluate(f, weights)).MinBy(i => i.Score)!);
        }

        var order = StringComparer.Create(CultureInfo.CurrentCulture, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);
        return (
            scored.OrderByDescending(i => i.Score).ThenBy(i => i.File.Title, order).ThenBy(i => i.File.Year).ToList(),
            unknown.OrderBy(f => f.Title, order).ThenBy(f => f.Year).ToList());
    }

    private static string LanguageName(string code)
    {
        try
        {
            return CultureInfo.GetCultureInfo(code).DisplayName;
        }
        catch (CultureNotFoundException)
        {
            return code;
        }
    }
}
