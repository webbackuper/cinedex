using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using Cinedex.Core.Localization;
using Cinedex.Core.Titles;
using Cinedex.Data;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cinedex.App.ViewModels;

/// <summary>Une ligne du rapport : un titre, le score de son meilleur fichier et les raisons.</summary>
public sealed class ReplacementRow(ReplacementItem item)
{
    public ReplacementItem Item { get; } = item;

    public long TitleId => Item.TitleId;

    public string Title => Item.File.Year is { } year ? $"{Item.File.Title} ({year})" : Item.File.Title;

    public int Score => Item.Score;

    public string Reasons => Item.Reasons.Count == 0 ? Tr.T("Rien à signaler") : string.Join(" · ", Item.Reasons);

    public string Details => string.Join(
        " · ",
        new[]
        {
            Item.File.VideoCodec,
            Item.File.Height is { } h ? $"{h}p" : null,
            Item.File.AudioLanguages.Count > 0 ? Tr.F("audio : {0}", string.Join(", ", Item.File.AudioLanguages)) : null,
            Tr.F("{0} sous-titre(s)", Item.File.SubtitleCount),
        }.Where(s => !string.IsNullOrWhiteSpace(s)));

    public string? Path => Item.File.Path;
}

/// <summary>Un titre dont aucun fichier n'a encore de caractéristiques techniques (MediaInfo pas encore passé).</summary>
public sealed class UnreadFileRow(FileQuality file)
{
    public FileQuality File { get; } = file;

    public long TitleId => File.TitleId;

    public string Title => File.Year is { } year ? $"{File.Title} ({year})" : File.Title;

    public string? Path => File.Path;
}

/// <summary>
/// Rapport « fichiers à remplacer » : un score réglable par titre (définition, langue audio, sous-titres,
/// codec), trié du plus urgent au moins urgent, exportable en CSV. Un rapport seulement : aucun fichier n'est
/// supprimé, déplacé ni remplacé. Les poids sont gardés dans les réglages du catalogue.
/// </summary>
public sealed partial class ReplacementReportViewModel : ObservableObject
{
    private readonly SettingsStore? _settings;
    private readonly IReadOnlyList<FileQuality> _files;
    private bool _loading;

    public ReplacementReportViewModel(ReplacementRepository repository, SettingsStore? settings)
    {
        ArgumentNullException.ThrowIfNull(repository);
        _settings = settings;
        _files = repository.Files();
        var weights = LoadWeights(settings);
        _loading = true;
        StandardDefinition = weights.StandardDefinition;
        Hd720 = weights.Hd720;
        MissingAudioLanguage = weights.MissingAudioLanguage;
        NoSubtitles = weights.NoSubtitles;
        ObsoleteCodec = weights.ObsoleteCodec;
        AudioLanguage = weights.AudioLanguage;
        _loading = false;
        Recompute();
    }

    public ObservableCollection<ReplacementRow> Rows { get; } = [];

    public ObservableCollection<UnreadFileRow> Unread { get; } = [];

    [ObservableProperty]
    private ReplacementRow? _selected;

    [ObservableProperty]
    private UnreadFileRow? _selectedUnread;

    [ObservableProperty]
    private decimal? _standardDefinition;

    [ObservableProperty]
    private decimal? _hd720;

    [ObservableProperty]
    private decimal? _missingAudioLanguage;

    [ObservableProperty]
    private decimal? _noSubtitles;

    [ObservableProperty]
    private decimal? _obsoleteCodec;

    [ObservableProperty]
    private string _audioLanguage = "fr";

    /// <summary>N'afficher que les titres qui ont au moins un défaut (score supérieur à 0).</summary>
    [ObservableProperty]
    private bool _onlyWithDefects = true;

    [ObservableProperty]
    private string _summary = string.Empty;

    [ObservableProperty]
    private string? _message;

    /// <summary>Titre choisi par double-clic : la fenêtre se ferme et il s'affiche dans le catalogue.</summary>
    public long? ChosenTitleId { get; private set; }

    public bool HasUnread => Unread.Count > 0;

    public string UnreadHeader => Tr.F("Caractéristiques techniques non lues ({0})", Unread.Count);

    public static string ExportFileName => Tr.F("Cinedex - fichiers à remplacer {0}", DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) + ".csv";

    public ReplacementWeights Weights => new(
        Weight(StandardDefinition),
        Weight(Hd720),
        Weight(MissingAudioLanguage),
        Weight(NoSubtitles),
        Weight(ObsoleteCodec),
        string.IsNullOrWhiteSpace(AudioLanguage) ? ReplacementWeights.Default.AudioLanguage : AudioLanguage.Trim().ToLowerInvariant());

    public void Choose(long titleId) => ChosenTitleId = titleId;

    /// <summary>Remet les poids d'origine.</summary>
    public void ResetWeights()
    {
        var d = ReplacementWeights.Default;
        _loading = true;
        StandardDefinition = d.StandardDefinition;
        Hd720 = d.Hd720;
        MissingAudioLanguage = d.MissingAudioLanguage;
        NoSubtitles = d.NoSubtitles;
        ObsoleteCodec = d.ObsoleteCodec;
        AudioLanguage = d.AudioLanguage;
        _loading = false;
        WeightsChanged();
    }

    /// <summary>Écrit le rapport tel qu'affiché (titres à défaut, puis titres non lus) ; renvoie le nombre de lignes.</summary>
    public int ExportTo(string path)
    {
        var items = Rows.Select(r => r.Item).ToList();
        var unread = Unread.Select(u => u.File).ToList();
        ReplacementRepository.ExportCsv(path, items, unread);
        Message = Tr.F("{0} titre(s) exporté(s) vers {1}", items.Count + unread.Count, System.IO.Path.GetFileName(path));
        return items.Count + unread.Count;
    }

    partial void OnStandardDefinitionChanged(decimal? value) => WeightsChanged();

    partial void OnHd720Changed(decimal? value) => WeightsChanged();

    partial void OnMissingAudioLanguageChanged(decimal? value) => WeightsChanged();

    partial void OnNoSubtitlesChanged(decimal? value) => WeightsChanged();

    partial void OnObsoleteCodecChanged(decimal? value) => WeightsChanged();

    partial void OnAudioLanguageChanged(string value) => WeightsChanged();

    partial void OnOnlyWithDefectsChanged(bool value) => Recompute();

    private static int Weight(decimal? value) => (int)Math.Clamp(value ?? 0, 0, 100);

    private static ReplacementWeights LoadWeights(SettingsStore? settings)
    {
        if (settings?.Get(ReplacementRepository.WeightsSetting) is not { Length: > 0 } json)
        {
            return ReplacementWeights.Default;
        }

        try
        {
            return JsonSerializer.Deserialize<ReplacementWeights>(json) ?? ReplacementWeights.Default;
        }
        catch (JsonException)
        {
            return ReplacementWeights.Default;
        }
    }

    private void WeightsChanged()
    {
        if (_loading)
        {
            return;
        }

        _settings?.Set(ReplacementRepository.WeightsSetting, JsonSerializer.Serialize(Weights));
        Recompute();
    }

    private void Recompute()
    {
        var (scored, unread) = ReplacementScore.Report(_files, Weights);
        Rows.Clear();
        foreach (var item in scored.Where(i => !OnlyWithDefects || i.Score > 0))
        {
            Rows.Add(new ReplacementRow(item));
        }

        Unread.Clear();
        foreach (var file in unread)
        {
            Unread.Add(new UnreadFileRow(file));
        }

        var defects = scored.Count(i => i.Score > 0);
        Summary = Tr.F("{0} titre(s) avec au moins un défaut, sur {1} titre(s) dont les fichiers ont été lus", defects, scored.Count);
        OnPropertyChanged(nameof(HasUnread));
        OnPropertyChanged(nameof(UnreadHeader));
    }
}
