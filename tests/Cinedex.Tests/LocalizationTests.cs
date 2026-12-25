using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Cinedex.App.Services;
using Cinedex.Core.Localization;

namespace Cinedex.Tests;

[CollectionDefinition(nameof(LocalizationTests), DisableParallelization = true)]
public sealed class LocalizationSerialGroup;

/// <summary>
/// Les 10 langues : dictionnaires cohérents avec le catalogue des textes, paramètres identiques, interface traduite.
/// Hors parallélisme : la langue choisie est globale et changerait les messages attendus par les autres tests.
/// </summary>
[Collection(nameof(LocalizationTests))]
public sealed partial class LocalizationTests
{
    private static readonly string Root = FindRoot();

    private static readonly List<string> Catalog =
        JsonSerializer.Deserialize<List<string>>(File.ReadAllText(Path.Combine(Root, "src", "Cinedex.Core", "Localization", "Lang", "catalog.json")))!;

    /// <summary>Textes identiques dans toutes les langues (nom de l'application, formats techniques).</summary>
    private static readonly HashSet<string> Untranslatable = ["Cinedex", "3D", "https://", "tt1234567"];

    public static TheoryData<string> Languages => [.. Tr.Languages.Select(l => l.Code).Where(c => c != Tr.SourceLanguage)];

    /// <summary>
    /// Textes que pas une langue ne traduit, à dessein : noms propres et marques, formats techniques, unités
    /// internationales, et quelques textes français écrits hors traduction (journal, nom par défaut). La liste est
    /// figée : un texte nouveau laissé sans aucune traduction fait échouer le test, au lieu de se perdre sous le seuil
    /// global de 85 % (une fonctionnalité entière, le disque cadeau, n'était pas traduite).
    /// </summary>
    private static readonly HashSet<string> LeftUntranslated =
    [
        "--fullscreen --play-and-exit %FILEPATH%",
        "AAC 2.0",
        "AAC 5.1",
        "Apple TV+",
        "Blu-ray",
        "Blu-ray 3D",
        "Blu-ray 4K Ultra HD",
        "Canal+",
        "Coffret",
        "Coffret Cinedex : aucun accès au réseau.",
        "Digipak",
        "Disney+",
        "Dolby Atmos",
        "Dolby Digital 2.0",
        "Dolby Digital 5.1",
        "Dolby Digital Plus 5.1",
        "Dolby Digital Plus 7.1",
        "Dolby TrueHD",
        "DTS 5.1",
        "DTS-HD Master Audio",
        "DTS:X",
        "DVD",
        "EAN / UPC",
        "FLAC",
        "FR",
        "fr, en",
        "FR, US",
        "fr-FR",
        "HD DVD",
        "Heat (1995), tt0113277, movie/949...",
        "IMAX",
        "IMDb",
        "LaserDisc",
        "Max",
        "MC",
        "Mediabook",
        "MediaID",
        "Metacritic",
        "Metascore",
        "Metascore (Metacritic)",
        "MP3",
        "Netflix",
        "NTSC",
        "Opus",
        "PAL",
        "Paramount+",
        "PCM",
        "Prime Video",
        "Rotten Tomatoes",
        "Rotten Tomatoes (%)",
        "RT",
        "SECAM",
        "Steelbook",
        "This product uses the TMDB API but is not endorsed or certified by TMDB.",
        "TMDb",
        "TMDb : ",
        "TMDb {0}",
        "TMDb ↗",
        "Tomatometer",
        "Tomatometer (Rotten Tomatoes)",
        "Top 250 IMDb (estimé)",
        "tous les groupes de doublons",
        "un groupe de doublons",
        "VCD / SVCD",
        "VHS",
        "Vorbis",
        "{0} bits",
        "{0} h {1:00} min {2:00} s",
        "{0} min",
        "{0} min {1:00} s",
    ];

    [Fact]
    public void No_new_text_is_left_without_any_translation()
    {
        var dictionaries = Languages.Select(row => Tr.Load((string)row.Data)).ToList();
        var forgotten = Catalog
            .Where(text => !LeftUntranslated.Contains(text) && !Untranslatable.Contains(text))
            .Where(text => dictionaries.TrueForAll(d => !d.ContainsKey(text)))
            .ToList();

        Assert.True(forgotten.Count == 0, "Sans traduction dans aucune langue : " + string.Join(" | ", forgotten));
    }

    [Fact]
    public void Ten_languages_are_offered()
    {
        Assert.Equal(10, Tr.Languages.Count);
        Assert.Equal(10, Tr.Languages.Select(l => l.Code).Distinct().Count());
        Assert.Equal(["ar"], Tr.Languages.Where(l => l.RightToLeft).Select(l => l.Code));
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void Each_dictionary_matches_the_catalog_and_keeps_the_parameters(string code)
    {
        var strings = Tr.Load(code);
        Assert.NotEmpty(strings);
        foreach (var (french, translated) in strings)
        {
            Assert.Contains(french, Catalog);
            Assert.Equal(Holes(french), Holes(translated));
        }

        // Les textes non traduits sont des noms propres ou techniques (DVD, Dolby, Netflix…) : 85 % au moins le sont.
        Assert.True(strings.Count >= Catalog.Count * 0.85, $"{code} : {strings.Count}/{Catalog.Count}");
    }

    /// <summary>
    /// Le catalogue ne propose aux traducteurs que du texte affiché. Un fragment de SQL qui s'y glisse est
    /// un piège : traduit par mégarde, il casserait la requête pour cette seule langue, sans autre signal.
    /// </summary>
    [Fact]
    public void No_sql_is_offered_for_translation()
    {
        Assert.DoesNotContain(Catalog, text =>
            text.Contains("t.sort_title", StringComparison.Ordinal) ||
            text.Contains("IS NULL", StringComparison.Ordinal) ||
            text.Contains("ORDER BY", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_text_written_in_the_windows_is_in_the_catalog()
    {
        var missing = Directory.EnumerateFiles(Path.Combine(Root, "src", "Cinedex.App", "Views"), "*.axaml")
            .SelectMany(f => XamlText().Matches(Regex.Replace(File.ReadAllText(f), "<!--.*?-->", string.Empty, RegexOptions.Singleline)))
            .Select(m => System.Net.WebUtility.HtmlDecode(m.Groups[2].Value))
            .Where(t => t.Any(char.IsLetter) && !Untranslatable.Contains(t) && !Catalog.Contains(t))
            .Distinct()
            .ToList();

        Assert.Empty(missing);
    }

    [Fact]
    public void Interface_texts_are_translated_when_set()
    {
        try
        {
            Tr.Use("en");
            UiTranslator.Install(null);
            Assert.Equal("Cancel", new TextBlock { Text = "Annuler" }.Text);
            Assert.Equal("Cancel", new Button { Content = "Annuler" }.Content);
            Assert.Equal("Search… (Ctrl+F)", new TextBox { PlaceholderText = "Rechercher… (Ctrl+F)" }.PlaceholderText);
            Assert.Equal("3 title(s) in the catalog", Tr.F("{0} titre(s) dans le catalogue", 3));
            Assert.Equal("Texte sans traduction", Tr.T("Texte sans traduction"));

            Tr.Use("ar");
            Assert.True(Tr.IsRightToLeft);
        }
        finally
        {
            Tr.Use(Tr.SourceLanguage);
        }
    }

    private static List<string> Holes(string text) => [.. HoleRegex().Matches(text).Select(m => m.Value).Order(StringComparer.Ordinal)];

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Cinedex.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }

    [GeneratedRegex(@"\{\d+(?::[^}]*)?\}")]
    private static partial Regex HoleRegex();

    [GeneratedRegex("""\b(Text|Content|Header|Title|PlaceholderText|Watermark|ToolTip\.Tip)="([^"{][^"]*)" """, RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex XamlText();
}
