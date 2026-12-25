using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Cinedex.App.Services;
using Cinedex.Core.Metadata;
using Cinedex.Core.People;
using Cinedex.Core.Titles;
using Cinedex.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cinedex.Core.Localization;

namespace Cinedex.App.ViewModels;

public sealed partial class GenreChoice(Genre genre, bool isSelected) : ObservableObject
{
    public Genre Genre { get; } = genre;

    [ObservableProperty]
    public partial bool IsSelected { get; set; } = isSelected;
}

/// <summary>
/// Ce que le panneau de droite affiche en plus des champs de la fiche : affiche, distribution, équipe et fichiers.
/// <paramref name="RefreshMedia"/> relit les fichiers avec MediaInfo et renvoie le nouveau texte ;
/// <paramref name="AddFile"/> rattache un fichier de plus (CD2, part2...) et renvoie le nouveau texte, ou lève une erreur lisible.
/// </summary>
public sealed record TitleEditorExtras(
    string? PosterPath = null,
    IReadOnlyList<CastMember>? Cast = null,
    string? CrewText = null,
    IReadOnlyList<CastMember>? Directors = null,
    string? MediaText = null,
    Func<Task<string?>>? RefreshMedia = null,
    Func<string, Task<string?>>? AddFile = null,
    PeopleService? People = null,
    LoanEditorViewModel? Loans = null,
    MediaFileRepository? Files = null,
    Func<string, Task<string?>>? SetPoster = null,
    Func<Task>? RemovePoster = null,
    Func<TmdbReference, Task<TitleDetail?>>? UpdateFromTmdb = null,
    ViewingsViewModel? Viewings = null,
    Func<TitleEditorView>? Reload = null,
    IReadOnlyList<CollectionSibling>? CollectionFilms = null,
    string? CollectionTitle = null,
    IReadOnlyList<SimilarTitle>? Similar = null,
    IReadOnlyList<TmdbSuggestion>? Suggestions = null,
    Func<Task<IReadOnlyList<TmdbSuggestion>>>? FetchSuggestions = null,
    Func<TmdbSuggestion, Task>? AddSuggestion = null,
    TitleNavigation? Navigation = null,
    Func<Task>? Play = null,
    Func<long, bool>? TitleExists = null,
    Func<long, TitleNavigation, bool, TitleEditorViewModel?>? MoveTo = null,
    Action<LockedFields, bool>? SetFieldLock = null);

/// <summary>
/// Un film de la même collection, dans l'onglet Collection de la fiche. Un film manquant au catalogue n'a
/// pas d'identifiant : il est montré quand même, puisque c'est en voyant le trou qu'on sait quoi chercher.
/// </summary>
public sealed record CollectionSibling(long? TitleId, string Title, int? Year, string? PosterPath, bool IsCurrent)
{
    public bool IsOwned => TitleId is not null;

    public bool CanOpen => TitleId is not null && !IsCurrent;

    public string Subtitle => string.Join(" · ", new[]
    {
        Year?.ToString(System.Globalization.CultureInfo.CurrentCulture),
        IsCurrent ? Tr.T("Cette fiche") : IsOwned ? Tr.T("Dans le catalogue") : Tr.T("Manquant"),
    }.Where(p => p is not null));
}

/// <summary>Un fichier du titre dans l'onglet Fichier : chemin complet et MediaID (nom du disque) modifiable.</summary>
public sealed partial class FileVolumeRow(MediaFileEntry file) : ObservableObject
{
    public MediaFileEntry File { get; } = file;

    /// <summary>
    /// « Fichier 2 : chemin » pour les fichiers suivants. Volontairement « fichier » et non « partie » : le
    /// même numéro sert aux parties d'un film découpé (CD1, CD2) et aux versions réunies par une fusion de
    /// doublons, et « partie » serait faux dans le second cas, qui est le plus courant.
    /// </summary>
    public string Header => (File.Part > 1 ? Tr.F("Fichier {0} : ", File.Part) : string.Empty) + File.FullPath;

    [ObservableProperty]
    public partial string MediaId { get; set; } = file.VolumeLabel ?? string.Empty;

    public bool IsChanged => !string.Equals(MediaId.Trim(), File.VolumeLabel ?? string.Empty, StringComparison.Ordinal);
}

/// <summary>
/// Ce que la fiche affiche autour de ses champs : distribution, réalisateurs, équipe, affiche et liste des
/// collections. Une mise à jour depuis TMDb change tout cela aussi, et la fiche doit se relire entière.
/// </summary>
public sealed record TitleEditorView(
    IReadOnlyList<CastMember> Cast,
    IReadOnlyList<CastMember> Directors,
    string CrewText,
    string? PosterPath,
    IReadOnlyList<CollectionInfo> Collections);

/// <summary>
/// Copie éditable d'une fiche. Les nombres sont saisis en texte et validés à l'enregistrement,
/// pour pouvoir signaler une saisie invalide sans perdre le reste du formulaire.
/// </summary>
public sealed partial class TitleEditorViewModel : ObservableObject
{
    private TitleDetail _original;

    public TitleEditorViewModel(
        TitleDetail original,
        IReadOnlyList<Genre> genres,
        IReadOnlyList<RefItem> media,
        IReadOnlyList<RefItem> cases,
        IReadOnlyList<RefItem> versions,
        IReadOnlyList<CollectionInfo>? collections = null,
        TitleEditorExtras? extras = null)
    {
        ArgumentNullException.ThrowIfNull(original);
        _original = original;
        extras ??= new TitleEditorExtras();
        _refreshMedia = extras.RefreshMedia;
        _updateFromTmdb = extras.UpdateFromTmdb;
        _reload = extras.Reload;
        _addFile = extras.AddFile;
        _people = extras.People;
        Loans = extras.Loans;
        Viewings = extras.Viewings;
        _files = extras.Files;
        _play = extras.Play;
        var files = _files;
        Presence = new FilePresenceViewModel(files is null ? null : checkedFiles => files.RecordPresence(checkedFiles));
        ReloadFiles();
        PosterPath = extras.PosterPath;
        _setPoster = extras.SetPoster;
        _removePoster = extras.RemovePoster;
        _setFieldLock = extras.SetFieldLock;
        Navigation = extras.Navigation;
        _titleExists = extras.TitleExists;
        _moveTo = extras.MoveTo;
        CollectionFilms = extras.CollectionFilms ?? [];
        CollectionTitle = extras.CollectionTitle;
        Similar = extras.Similar ?? [];
        Suggestions = extras.Suggestions ?? [];
        _fetchSuggestions = extras.FetchSuggestions;
        _addSuggestion = extras.AddSuggestion;
        Cast = extras.Cast ?? [];
        Directors = extras.Directors ?? [];
        CrewText = extras.CrewText ?? string.Empty;
        MediaText = extras.MediaText ?? "Aucun fichier vidéo rattaché à ce titre.";
        Collections = [new(null, "(aucune)"), .. (collections ?? []).Select(c => new Choice<long?>(c.Id, c.Name))];
        Kinds = [new(TitleKind.Movie, "Film"), new(TitleKind.Series, "Série")];
        Media = WithNone(media);
        Cases = WithNone(cases);
        Versions = WithNone(versions);
        Genres = new ObservableCollection<GenreChoice>(genres.Select(g => new GenreChoice(g, false)));
        foreach (var genre in Genres)
        {
            genre.PropertyChanged += (_, _) => Touched(LockedFields.Genres);
        }

        LoadFields(original);
        _baseline = Snapshot();
    }

    /// <summary>
    /// Relit ce que la fiche montre autour de ses champs. Sans cela, après une mise à jour depuis TMDb, la
    /// distribution, l'affiche et la liste des collections restaient celles d'avant jusqu'à la réouverture.
    /// </summary>
    private void ReloadView()
    {
        if (_reload is not { } reload)
        {
            return;
        }

        var view = reload();
        Cast = view.Cast;
        Directors = view.Directors;
        CrewText = view.CrewText;
        PosterPath = view.PosterPath;
        Collections = [new(null, "(aucune)"), .. view.Collections.Select(c => new Choice<long?>(c.Id, c.Name))];
    }

    /// <summary>Remplit les champs depuis une fiche : à l'ouverture, puis après une mise à jour depuis TMDb.</summary>
    private void LoadFields(TitleDetail original)
    {
        _loading = true;
        try
        {
            LoadFieldsCore(original);
        }
        finally
        {
            _loading = false;
        }
    }

    private void LoadFieldsCore(TitleDetail original)
    {
        SelectedCollection = Collections.FirstOrDefault(c => c.Value == original.CollectionId) ?? Collections[0];
        TagsText = string.Join(", ", original.Tags);
        GroupsText = string.Join(", ", original.Groups);
        foreach (var genre in Genres)
        {
            genre.IsSelected = original.GenreCodes.Contains(genre.Genre.Code);
        }

        SelectedKind = Kinds.First(k => k.Value == original.Kind);
        Title = original.Title;
        OriginalTitle = original.OriginalTitle ?? string.Empty;
        AlternativeTitle = original.AlternativeTitle ?? string.Empty;
        Year = Format(original.Year);
        Runtime = Format(original.RuntimeMinutes);
        Tagline = original.Tagline ?? string.Empty;
        Overview = original.Overview ?? string.Empty;
        Certification = original.Certification ?? string.Empty;
        Countries = original.Countries ?? string.Empty;
        Studio = original.Studio ?? string.Empty;
        ImdbId = original.ImdbId ?? string.Empty;
        TmdbId = original.Tmdb?.TextFor(original.Kind) ?? string.Empty;
        WebLink = original.WebLink ?? string.Empty;
        UserRating = original.UserRating?.ToString("0.#", CultureInfo.CurrentCulture) ?? string.Empty;
        TmdbRating = original.TmdbRating?.ToString("0.0", CultureInfo.CurrentCulture) ?? string.Empty;
        ImdbRating = original.ImdbRating?.ToString("0.0", CultureInfo.CurrentCulture) ?? string.Empty;
        ImdbVotes = Format(original.ImdbVotes);
        Tomatometer = Format(original.Tomatometer);
        Metascore = Format(original.Metascore);
        SpokenLanguages = original.SpokenLanguages ?? string.Empty;
        TrailerUrl = original.TrailerUrl ?? string.Empty;
        IsSeen = original.IsSeen;
        Comments = original.Comments ?? string.Empty;
        IsOwned = original.IsOwned;
        IsFavorite = original.IsFavorite;
        IsShortlisted = original.IsShortlisted;
        IsLocked = original.IsLocked;
        IsAdult = original.IsAdult;
        LockTitle = original.LockedFields.HasFlag(LockedFields.Title);
        LockOverview = original.LockedFields.HasFlag(LockedFields.Overview);
        LockPoster = original.LockedFields.HasFlag(LockedFields.Poster);
        LockGenres = original.LockedFields.HasFlag(LockedFields.Genres);

        var copy = original.Copy;
        Number = Format(copy?.Number);
        CustomNumber = copy?.CustomNumber ?? string.Empty;
        SelectedMedium = Media.First(m => m.Value == copy?.MediumCode);
        SelectedCase = Cases.First(m => m.Value == copy?.CaseCode);
        SelectedVersion = Versions.First(m => m.Value == copy?.VersionCode);
        Location = copy?.Location ?? string.Empty;
        DiscCount = Format(copy?.DiscCount);
        Ean = copy?.Ean ?? string.Empty;
        Price = copy?.Price?.ToString("0.00", CultureInfo.CurrentCulture) ?? string.Empty;
        Is3D = copy?.Is3D ?? false;
    }

    private readonly Func<TmdbReference, Task<TitleDetail?>>? _updateFromTmdb;

    private readonly Func<TitleEditorView>? _reload;

    private readonly Func<Task<string?>>? _refreshMedia;

    private readonly Func<string, Task<string?>>? _setPoster;

    private readonly Func<Task>? _removePoster;

    private readonly Action<LockedFields, bool>? _setFieldLock;

    /// <summary>Remplissage des champs en cours : ce n'est pas l'utilisateur qui les modifie.</summary>
    private bool _loading;

    private readonly Func<string, Task<string?>>? _addFile;

    private readonly PeopleService? _people;

    private readonly MediaFileRepository? _files;

    /// <summary>Fichiers du titre, avec leur MediaID modifiable (enregistré avec la fiche).</summary>
    public ObservableCollection<FileVolumeRow> Files { get; } = [];

    public bool HasFiles => Files.Count > 0;

    /// <summary>Enregistre les MediaID modifiés ; appelé après un enregistrement réussi de la fiche.</summary>
    public void ApplyFileChanges()
    {
        foreach (var row in Files.Where(r => r.IsChanged))
        {
            _files?.SetVolumeLabel(row.File.Id, row.MediaId);
        }
    }

    private void ReloadFiles()
    {
        // Les MediaID déjà saisis sont conservés quand la liste est relue (partie ajoutée, MediaInfo relu).
        var typed = Files.ToDictionary(r => r.File.Id, r => r.MediaId);
        Files.Clear();
        foreach (var file in _files?.FilesOf(_original.Id) ?? [])
        {
            var row = new FileVolumeRow(file);
            if (typed.TryGetValue(file.Id, out var mediaId))
            {
                row.MediaId = mediaId;
            }

            Files.Add(row);
        }

        OnPropertyChanged(nameof(HasFiles));
        PlayCommand.NotifyCanExecuteChanged();
        _ = CheckPresenceAsync();
    }

    private readonly Func<Task>? _play;

    /// <summary>Pastille « Présent / Absent » à côté du bouton Lire, vérifiée sur le disque à l'ouverture et après chaque lecture.</summary>
    public FilePresenceViewModel Presence { get; }

    /// <summary>Qui demande de brancher le disque d'un fichier absent : la fenêtre de la fiche, pour que la question s'ouvre devant elle.</summary>
    public Services.MediaLocator.Ask? Ask { get; set; }

    /// <summary>Le bouton Lire n'apparaît que si l'on sait lire (catalogue avec fichiers) ; il reste actif même quand la pastille dit « Absent » : lire demande alors de brancher le disque.</summary>
    public bool CanPlay => _play is not null && Files.Count > 0;

    /// <summary>Revérifie la présence des fichiers de la fiche.</summary>
    public Task CheckPresenceAsync() => Presence.CheckAsync(_original.Id, Files.Select(f => f.File).ToList());

    /// <summary>Lit le titre par le même chemin que le bandeau droit (Ctrl+P), puis revérifie la pastille.</summary>
    [RelayCommand(CanExecute = nameof(CanPlay))]
    private async Task PlayAsync()
    {
        if (_play is null)
        {
            return;
        }

        try
        {
            await _play();
        }
        finally
        {
            Viewings?.Reload();
            await CheckPresenceAsync();
        }
    }

    /// <summary>Le titre que cette fiche édite.</summary>
    public long TitleId => _original.Id;

    private readonly Func<long, bool>? _titleExists;

    private readonly Func<long, TitleNavigation, bool, TitleEditorViewModel?>? _moveTo;

    /// <summary>La vue d'où vient la fiche, figée à l'ouverture : c'est elle que parcourent Précédent et Suivant.</summary>
    public TitleNavigation? Navigation { get; }

    /// <summary>« 3 / 12 · Accueil › Derniers ajouts » ; nul sans vue d'origine.</summary>
    public string? NavigationText => Navigation?.CounterText;

    public bool HasNavigation => Navigation is not null;

    /// <summary>Titres voisins dans la vue d'origine (ceux supprimés depuis sont sautés) ; nuls au bout.</summary>
    public long? PreviousTitleId => Navigation?.Step(-1, _titleExists)?.Current;

    public long? NextTitleId => Navigation?.Step(1, _titleExists)?.Current;

    public bool HasPrevious => _moveTo is not null && PreviousTitleId is not null;

    public bool HasNext => _moveTo is not null && NextTitleId is not null;

    /// <summary>
    /// La fiche qui a pris la place de celle-ci dans la fenêtre (Précédent, Suivant, ou un film choisi depuis
    /// la fiche). La fenêtre principale suit la chaîne pour savoir quelle fiche était ouverte à la fermeture.
    /// </summary>
    public TitleEditorViewModel? Successor { get; private set; }

    /// <summary>
    /// Passe au titre voisin de la vue d'origine, dans la même fenêtre. Une fiche modifiée est enregistrée
    /// d'abord ; une saisie invalide retient ici, l'erreur s'affiche en bas et rien n'est perdu. Renvoie la
    /// fiche suivante, ou nul si l'on reste.
    /// </summary>
    public TitleEditorViewModel? Step(int direction)
    {
        if (Navigation?.Step(direction, _titleExists) is not { } target)
        {
            return null;
        }

        var save = HasUnsavedChanges;
        if (save && !TryBuild(out _))
        {
            return null;
        }

        return MoveTo(target, save);
    }

    /// <summary>
    /// Ouvre un autre titre dans la même fenêtre, avec sa propre vue d'origine (un film de la collection, de
    /// la filmographie d'un acteur, des recommandations…). <paramref name="save"/> : enregistrer cette fiche
    /// avant ; l'appelant a déjà demandé et vérifié la saisie.
    /// </summary>
    public TitleEditorViewModel? MoveTo(TitleNavigation navigation, bool save)
    {
        ArgumentNullException.ThrowIfNull(navigation);
        if (_moveTo is null || (save && !TryBuild(out _)))
        {
            return null;
        }

        var next = _moveTo(navigation.Current, navigation, save);
        if (next is not null)
        {
            Successor = next;
        }

        return next;
    }

    /// <summary>La séquence d'une liste vue depuis la fiche (collection, recommandations…), placée sur ce titre.</summary>
    public static TitleNavigation ContextOf(string label, IEnumerable<long> ids, long titleId) => TitleNavigation.For(label, ids, titleId);

    /// <summary>Films de la collection présents au catalogue, dans l'ordre de l'onglet.</summary>
    public TitleNavigation CollectionContext(long titleId) =>
        ContextOf(Tr.T("Collection") + TitleNavigation.Separator + (CollectionTitle ?? string.Empty),
            CollectionFilms.Where(f => f.TitleId is not null).Select(f => f.TitleId!.Value), titleId);

    public TitleNavigation SimilarContext(long titleId) =>
        ContextOf(Tr.T("Vous aimerez aussi"), Similar.Select(s => s.Title.Id), titleId);

    public TitleNavigation SuggestionsContext(long titleId) =>
        ContextOf(Tr.T("Suggestions TMDb"), Suggestions.Where(s => s.OwnedTitleId is not null).Select(s => s.OwnedTitleId!.Value), titleId);

    private string? _baseline;

    /// <summary>
    /// La saisie telle qu'elle serait enregistrée, sous une forme comparable. Nul si elle est invalide.
    /// Le message d'erreur affiché n'est pas touché : regarder si la fiche a changé ne doit rien signaler.
    /// </summary>
    private string? Snapshot()
    {
        var shown = LastError;
        var valid = TryBuild(out var built);
        LastError = shown;
        // L'affiche et son verrou s'enregistrent tout de suite : ils ne rendent pas la fiche « modifiée ».
        return valid ? System.Text.Json.JsonSerializer.Serialize(built! with { LockedFields = built.LockedFields & ~LockedFields.Poster }) + "|" + IsSeen : null;
    }

    /// <summary>
    /// La fiche a-t-elle des modifications non enregistrées ? Une saisie invalide en est une : elle ne
    /// ressemble plus à ce qui a été chargé. Sert à ne pas perdre un travail en rebondissant vers un autre film.
    /// </summary>
    public bool HasUnsavedChanges => Snapshot() is not { } now || now != _baseline || Files.Any(f => f.IsChanged);

    /// <summary>
    /// Les films de la collection du titre, onglet Collection. Vus depuis la fiche, ils disent d'un coup
    /// d'œil ce que la saga contient et ce qui manque, sans passer par la fenêtre des collections.
    /// </summary>
    public IReadOnlyList<CollectionSibling> CollectionFilms { get; private set; } = [];

    public bool HasCollectionFilms => CollectionFilms.Count > 0;

    /// <summary>Nom de la collection, pour en-tête de l'onglet.</summary>
    public string? CollectionTitle { get; private set; }

    /// <summary>« Vous aimerez aussi » : titres proches du catalogue, avec la raison du rapprochement.</summary>
    public IReadOnlyList<SimilarTitle> Similar { get; private set; } = [];

    public bool HasSimilar => Similar.Count > 0;

    /// <summary>Suggestions de TMDb, surtout des films absents du catalogue.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSuggestions))]
    [NotifyCanExecuteChangedFor(nameof(FetchSuggestionsCommand))]
    public partial IReadOnlyList<TmdbSuggestion> Suggestions { get; private set; } = [];

    public bool HasSuggestions => Suggestions.Count > 0;

    /// <summary>Un onglet vide ne sert à rien : il n'apparaît que s'il y a de quoi le remplir.</summary>
    public bool HasRecommendations => HasSimilar || HasSuggestions || _fetchSuggestions is not null;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FetchSuggestionsCommand))]
    public partial bool IsFetchingSuggestions { get; private set; }

    private Func<Task<IReadOnlyList<TmdbSuggestion>>>? _fetchSuggestions;

    private Func<TmdbSuggestion, Task>? _addSuggestion;

    private bool CanFetchSuggestions() => _fetchSuggestions is not null && !IsFetchingSuggestions && Suggestions.Count == 0;

    /// <summary>
    /// Demande à TMDb ce que les spectateurs de ce film ont aussi aimé. Un seul appel par titre : le
    /// résultat est gardé en base, et ouvrir la fiche ne coûte jamais de réseau.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanFetchSuggestions))]
    private async Task FetchSuggestionsAsync()
    {
        if (_fetchSuggestions is not { } fetch)
        {
            return;
        }

        IsFetchingSuggestions = true;
        try
        {
            Suggestions = await fetch();
        }
        finally
        {
            IsFetchingSuggestions = false;
        }
    }

    /// <summary>
    /// Un film suggéré que l'on n'a pas : il part dans la liste de souhaits, ce qui demande sa fiche à TMDb.
    /// La fenêtre principale s'en charge, puisque c'est elle qui tient le service et la question posée.
    /// </summary>
    public Task AddSuggestionAsync(TmdbSuggestion suggestion) =>
        _addSuggestion is { } add ? add(suggestion) : Task.CompletedTask;

    public bool CanOpenPerson => _people is not null;

    /// <summary>Fiche d'un acteur de la distribution (null si les acteurs ne sont pas gérés).</summary>
    public PersonViewModel? PersonPage(CastMember member) =>
        _people is null || member is null ? null : new PersonViewModel(_people, member.PersonId, member.Role == "director" ? "director" : null);

    public bool CanAddFile => _addFile is not null;

    /// <summary>Rattache une partie supplémentaire (CD2, part2...) au titre ; le texte de l'onglet est mis à jour.</summary>
    public async Task AddFileAsync(string path)
    {
        if (_addFile is null || string.IsNullOrWhiteSpace(path) || IsRefreshingMedia)
        {
            return;
        }

        IsRefreshingMedia = true;
        try
        {
            MediaText = await _addFile(path) ?? MediaText;
            ReloadFiles();
            LastError = null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            LastError = ex.Message;
        }
        finally
        {
            IsRefreshingMedia = false;
        }
    }

    public string WindowTitle => Tr.F("Modifier : {0}", _original.Title);

    /// <summary>Affiche du titre : remplaçable par une image du disque, ou retirable, depuis l'éditeur.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPoster))]
    [NotifyCanExecuteChangedFor(nameof(RemovePosterCommand))]
    public partial string? PosterPath { get; private set; }

    public bool HasPoster => PosterPath is not null;

    public bool CanChoosePoster => _setPoster is not null;

    private bool CanRemovePoster() => _removePoster is not null && HasPoster;

    /// <summary>Prend l'image choisie sur le disque comme affiche ; l'ancienne est remplacée.</summary>
    public async Task SetPosterAsync(string path)
    {
        if (_setPoster is null)
        {
            return;
        }

        try
        {
            PosterPath = await _setPoster(path);
            LockPoster = true;
            LastError = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            LastError = ex.Message;
        }
    }

    /// <summary>Retire l'affiche : la fiche reprend l'image par défaut.</summary>
    [RelayCommand(CanExecute = nameof(CanRemovePoster))]
    private async Task RemovePosterAsync()
    {
        if (_removePoster is null)
        {
            return;
        }

        await _removePoster();
        PosterPath = null;
        LockPoster = true;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCast))]
    public partial IReadOnlyList<CastMember> Cast { get; private set; }

    public bool HasCast => Cast.Count > 0;

    /// <summary>Réalisateurs du titre (onglet Distribution), cliquables comme les acteurs.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDirectors))]
    public partial IReadOnlyList<CastMember> Directors { get; private set; }

    public bool HasDirectors => Directors.Count > 0;

    [ObservableProperty]
    public partial string CrewText { get; private set; }

    /// <summary>Emplacement complet et propriétés techniques de chaque fichier (lecture seule : relu par MediaInfo).</summary>
    [ObservableProperty] public partial string MediaText { get; set; }

    public bool CanRefreshMedia => _refreshMedia is not null;

    /// <summary>Identifiants en lecture seule : TMDb (rempli par la mise à jour) et date d'ajout.</summary>
    public string SourceText => string.Join(" · ", new[]
    {
        _original.Tmdb is { } tmdb ? Tr.F("TMDb {0}", tmdb.TextFor(_original.Kind)) : "Pas lié à TMDb",
        Tr.F("ajouté le {0:d}", _original.AddedAt.ToLocalTime()),
    });

    public string SeenText => _original.ViewCount == 0
        ? "Jamais vu"
        : Tr.F("Vu {0} fois", _original.ViewCount) + (_original.LastSeenAt is { } last ? Tr.F(", dernière fois le {0:d}", last.ToLocalTime()) : string.Empty);

    /// <summary>Gestion du prêt dans l'onglet Exemplaire (absente si la fiche est ouverte sans catalogue).</summary>
    public LoanEditorViewModel? Loans { get; }

    public bool HasLoans => Loans is not null;

    /// <summary>Historique de visionnage dans l'onglet Statut (absent si la fiche est ouverte sans catalogue).</summary>
    public ViewingsViewModel? Viewings { get; }

    public bool HasViewings => Viewings is not null;

    /// <summary>Durée saisie en minutes, affichée aussi en heures : « 112 » donne « soit 1 h 52 ».</summary>
    public string RuntimeText =>
        int.TryParse(Runtime?.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var minutes) && minutes > 0
            ? Tr.F("soit {0}", TitleText.FormatRuntime(minutes))
            : string.Empty;

    partial void OnRuntimeChanged(string value) => OnPropertyChanged(nameof(RuntimeText));

    [ObservableProperty] public partial bool IsRefreshingMedia { get; set; }

    /// <summary>Compte rendu de la dernière mise à jour depuis TMDb, affiché près du numéro.</summary>
    [ObservableProperty] public partial string? TmdbMessage { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UpdateFromTmdbCommand))]
    public partial bool IsUpdatingFromTmdb { get; set; }

    /// <summary>
    /// La mise à jour suit la référence TMDb affichée : la changer puis l'appliquer rattache la fiche.
    /// « tv/322888 » va chercher dans la section télévision, où TMDb range les téléfilms, sans pour autant
    /// faire du titre une série.
    /// </summary>
    private bool CanUpdateFromTmdb() =>
        _updateFromTmdb is not null && !IsUpdatingFromTmdb && TmdbReference.TryParse(TmdbId, _original.Kind, out _);

    partial void OnTmdbIdChanged(string value) => UpdateFromTmdbCommand.NotifyCanExecuteChanged();

    /// <summary>
    /// Rapatrie la fiche TMDb du numéro affiché et relit le formulaire : le descriptif, les genres, la
    /// distribution et l'affiche reviennent de TMDb. Les saisies non enregistrées sont remplacées.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanUpdateFromTmdb))]
    private async Task UpdateFromTmdbAsync()
    {
        if (_updateFromTmdb is null || !TmdbReference.TryParse(TmdbId, _original.Kind, out var reference))
        {
            return;
        }

        IsUpdatingFromTmdb = true;
        TmdbMessage = Tr.T("Mise à jour depuis TMDb…");
        try
        {
            // Les cases de protection telles qu'elles sont affichées valent pour cette mise à jour.
            if (_setFieldLock is { } setLock)
            {
                setLock(LockedFields.Title, LockTitle);
                setLock(LockedFields.Overview, LockOverview);
                setLock(LockedFields.Genres, LockGenres);
            }

            if (await _updateFromTmdb(reference) is { } refreshed)
            {
                _original = refreshed;
                // Les collections d'abord : une saga créée par l'import doit exister dans la liste avant que
                // LoadFields n'y cherche celle du titre, sinon la sélection retomberait sur « (aucune) ».
                ReloadView();
                LoadFields(refreshed);

                // La mise à jour depuis TMDb est déjà enregistrée : c'est le nouveau point de départ.
                _baseline = Snapshot();
                OnPropertyChanged(nameof(SourceText));
                OnPropertyChanged(nameof(SeenText));
                TmdbMessage = Tr.T("Fiche mise à jour depuis TMDb.");
            }
            else
            {
                TmdbMessage = Tr.T("Titre verrouillé : la fiche n'a pas été modifiée.");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or KeyNotFoundException or InvalidOperationException)
        {
            TmdbMessage = ex.Message;
        }
        finally
        {
            IsUpdatingFromTmdb = false;
        }
    }

    [RelayCommand]
    private async Task RefreshMediaAsync()
    {
        if (_refreshMedia is null || IsRefreshingMedia)
        {
            return;
        }

        IsRefreshingMedia = true;
        try
        {
            MediaText = await _refreshMedia() ?? MediaText;
            ReloadFiles();
        }
        finally
        {
            IsRefreshingMedia = false;
        }
    }

    public IReadOnlyList<Choice<TitleKind>> Kinds { get; }

    public IReadOnlyList<Choice<string?>> Media { get; }

    public IReadOnlyList<Choice<string?>> Cases { get; }

    public IReadOnlyList<Choice<string?>> Versions { get; }

    public ObservableCollection<GenreChoice> Genres { get; }

    [ObservableProperty]
    public partial IReadOnlyList<Choice<long?>> Collections { get; private set; }

    [ObservableProperty] public partial Choice<long?> SelectedCollection { get; set; }

    [ObservableProperty] public partial string TagsText { get; set; }

    [ObservableProperty] public partial string GroupsText { get; set; }

    [ObservableProperty] public partial Choice<TitleKind> SelectedKind { get; set; }

    [ObservableProperty] public partial string Title { get; set; }

    [ObservableProperty] public partial string OriginalTitle { get; set; }

    [ObservableProperty] public partial string AlternativeTitle { get; set; }

    [ObservableProperty] public partial string Year { get; set; }

    [ObservableProperty] public partial string Runtime { get; set; }

    [ObservableProperty] public partial string Tagline { get; set; }

    [ObservableProperty] public partial string Overview { get; set; }

    [ObservableProperty] public partial string Certification { get; set; }

    [ObservableProperty] public partial string Countries { get; set; }

    [ObservableProperty] public partial string Studio { get; set; }

    [ObservableProperty] public partial string ImdbId { get; set; }

    /// <summary>Numéro TMDb du titre : vidé, la fiche n'est plus liée ; changé, elle suit une autre fiche TMDb.</summary>
    [ObservableProperty] public partial string TmdbId { get; set; }

    [ObservableProperty] public partial string WebLink { get; set; }

    [ObservableProperty] public partial string UserRating { get; set; }

    [ObservableProperty] public partial string TmdbRating { get; set; }

    [ObservableProperty] public partial string ImdbRating { get; set; }

    [ObservableProperty] public partial string ImdbVotes { get; set; }

    [ObservableProperty] public partial string Tomatometer { get; set; }

    [ObservableProperty] public partial string Metascore { get; set; }

    [ObservableProperty] public partial string SpokenLanguages { get; set; }

    [ObservableProperty] public partial string TrailerUrl { get; set; }

    /// <summary>Vu / pas vu ; enregistré à part (historique de visionnage).</summary>
    [ObservableProperty] public partial bool IsSeen { get; set; }

    public bool SeenChanged => IsSeen != _original.IsSeen;

    [ObservableProperty] public partial string Comments { get; set; }

    [ObservableProperty] public partial bool IsOwned { get; set; }

    [ObservableProperty] public partial bool IsFavorite { get; set; }

    [ObservableProperty] public partial bool IsShortlisted { get; set; }

    [ObservableProperty] public partial bool IsLocked { get; set; }

    /// <summary>Titre protégé des mises à jour : coché d'office quand on modifie le titre ou le titre original.</summary>
    [ObservableProperty] public partial bool LockTitle { get; set; }

    /// <summary>Synopsis et accroche protégés : cochés d'office quand on les modifie.</summary>
    [ObservableProperty] public partial bool LockOverview { get; set; }

    /// <summary>Affiche protégée : cochée d'office quand on la change ou la retire ; enregistrée tout de suite.</summary>
    [ObservableProperty] public partial bool LockPoster { get; set; }

    /// <summary>Genres protégés : cochés d'office quand on coche ou décoche un genre.</summary>
    [ObservableProperty] public partial bool LockGenres { get; set; }

    private LockedFields CurrentLocks =>
        (LockTitle ? LockedFields.Title : 0) | (LockOverview ? LockedFields.Overview : 0)
        | (LockPoster ? LockedFields.Poster : 0) | (LockGenres ? LockedFields.Genres : 0);

    partial void OnTitleChanged(string value) => Touched(LockedFields.Title);

    partial void OnOriginalTitleChanged(string value) => Touched(LockedFields.Title);

    partial void OnOverviewChanged(string value) => Touched(LockedFields.Overview);

    partial void OnTaglineChanged(string value) => Touched(LockedFields.Overview);

    partial void OnLockPosterChanged(bool value)
    {
        if (!_loading)
        {
            _setFieldLock?.Invoke(LockedFields.Poster, value);
        }
    }

    /// <summary>
    /// L'utilisateur a modifié un champ : il est protégé des mises à jour tant qu'il diffère de ce qui a été
    /// chargé (revenir à la valeur d'origine retire la protection posée d'office). La case reste décochable.
    /// </summary>
    private void Touched(LockedFields field)
    {
        if (_loading)
        {
            return;
        }

        var was = _original.LockedFields.HasFlag(field);
        switch (field)
        {
            case LockedFields.Title:
                LockTitle = was || !Same(Title.Trim(), _original.Title) || !Same(OriginalTitle, _original.OriginalTitle);
                break;
            case LockedFields.Overview:
                LockOverview = was || !Same(Overview, _original.Overview) || !Same(Tagline, _original.Tagline);
                break;
            case LockedFields.Genres:
                LockGenres = was || !Genres.Where(g => g.IsSelected).Select(g => g.Genre.Code).ToHashSet(StringComparer.Ordinal).SetEquals(_original.GenreCodes);
                break;
        }
    }

    private static bool Same(string? edited, string? loaded) =>
        string.Equals(string.IsNullOrWhiteSpace(edited) ? null : edited, string.IsNullOrWhiteSpace(loaded) ? null : loaded, StringComparison.Ordinal);

    [ObservableProperty] public partial bool IsAdult { get; set; }

    [ObservableProperty] public partial string Number { get; set; }

    [ObservableProperty] public partial string CustomNumber { get; set; }

    [ObservableProperty] public partial Choice<string?> SelectedMedium { get; set; }

    [ObservableProperty] public partial Choice<string?> SelectedCase { get; set; }

    [ObservableProperty] public partial Choice<string?> SelectedVersion { get; set; }

    [ObservableProperty] public partial string Location { get; set; }

    [ObservableProperty] public partial string DiscCount { get; set; }

    [ObservableProperty] public partial string Ean { get; set; }

    [ObservableProperty] public partial string Price { get; set; }

    [ObservableProperty] public partial bool Is3D { get; set; }

    [ObservableProperty] public partial string? LastError { get; set; }

    /// <summary>Valide la saisie et produit la fiche à enregistrer ; sinon renseigne <see cref="LastError"/>.</summary>
    public bool TryBuild([NotNullWhen(true)] out TitleDetail? result)
    {
        result = null;
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Title))
        {
            errors.Add(Tr.T("Le titre est obligatoire."));
        }

        var year = ParseInt(Year, "Année", 1870, 2100, errors);
        var runtime = ParseInt(Runtime, "Durée", 1, 10_000, errors);
        var number = ParseInt(Number, "Numéro", 1, int.MaxValue, errors);
        var discs = ParseInt(DiscCount, "Nombre de disques", 1, 500, errors);
        var rating = ParseDecimal(UserRating, "Note personnelle", 0, 10, errors);
        var price = ParseDecimal(Price, "Prix", 0, 1_000_000, errors);
        var tmdbRating = ParseDecimal(TmdbRating, "Note TMDb", 0, 10, errors);
        var imdbRating = ParseDecimal(ImdbRating, "Note IMDb", 0, 10, errors);
        var imdbVotes = ParseInt(ImdbVotes, "Votes IMDb", 0, int.MaxValue, errors);
        var tomatometer = ParseInt(Tomatometer, "Tomatometer", 0, 100, errors);
        var metascore = ParseInt(Metascore, "Metascore", 0, 100, errors);
        var imdb = ImdbId.Trim();
        if (imdb.Length > 0 && !IsImdbId(imdb))
        {
            errors.Add(Tr.T("L'identifiant IMDb doit avoir la forme tt1234567."));
        }

        var tmdbText = TmdbId.Trim();
        TmdbReference? tmdb = null;
        if (tmdbText.Length > 0)
        {
            if (TmdbReference.TryParse(tmdbText, SelectedKind.Value, out var parsed))
            {
                tmdb = parsed;
            }
            else
            {
                errors.Add(Tr.T("Le numéro TMDb doit être un nombre entier positif, ou de la forme tv/322888."));
            }
        }

        var link = WebLink.Trim();
        if (link.Length > 0 && !IsWebLink(link))
        {
            errors.Add(Tr.T("Le lien web doit commencer par https:// ou http://."));
        }

        var trailer = TrailerUrl.Trim();
        if (trailer.Length > 0 && !IsWebLink(trailer))
        {
            errors.Add(Tr.T("La bande-annonce doit être un lien https:// ou http://."));
        }

        if (errors.Count > 0)
        {
            LastError = string.Join(' ', errors);
            return false;
        }

        LastError = null;
        result = _original with
        {
            Kind = SelectedKind.Value,
            Title = Title.Trim(),
            OriginalTitle = OriginalTitle,
            AlternativeTitle = AlternativeTitle,
            Year = year,
            RuntimeMinutes = runtime,
            Tagline = Tagline,
            Overview = Overview,
            Certification = Certification,
            Countries = Countries,
            Studio = Studio,
            TmdbId = tmdb?.Id,
            TmdbKind = tmdb?.Kind,
            ImdbId = imdb,
            WebLink = link,
            UserRating = rating is null ? null : (double)Math.Round(rating.Value * 2, MidpointRounding.AwayFromZero) / 2,
            TmdbRating = (double?)tmdbRating,
            ImdbRating = (double?)imdbRating,
            ImdbVotes = imdbVotes,
            Tomatometer = tomatometer,
            Metascore = metascore,
            SpokenLanguages = SpokenLanguages,
            TrailerUrl = trailer,
            Comments = Comments,
            IsOwned = IsOwned,
            IsFavorite = IsFavorite,
            IsShortlisted = IsShortlisted,
            IsLocked = IsLocked,
            LockedFields = CurrentLocks,
            IsAdult = IsAdult,
            GenreCodes = Genres.Where(g => g.IsSelected).Select(g => g.Genre.Code).ToList(),
            Tags = SplitList(TagsText),
            Groups = SplitList(GroupsText),
            CollectionId = SelectedCollection.Value,
            Copy = (_original.Copy ?? new CopyInfo()) with
            {
                Number = number,
                CustomNumber = CustomNumber,
                MediumCode = SelectedMedium.Value,
                CaseCode = SelectedCase.Value,
                VersionCode = SelectedVersion.Value,
                Location = Location,
                DiscCount = discs,
                Ean = Ean,
                Price = price,
                Is3D = Is3D,
            },
        };
        return true;
    }

    /// <summary>« SF, huis clos ; culte » donne trois libellés, sans doublon ni vide.</summary>
    internal static IReadOnlyList<string> SplitList(string text) =>
        (text ?? string.Empty).Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    internal static bool IsImdbId(string value) =>
        value.Length is >= 9 and <= 12 && value.StartsWith("tt", StringComparison.Ordinal) && value[2..].All(char.IsAsciiDigit);

    private static bool IsWebLink(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http";

    private static IReadOnlyList<Choice<string?>> WithNone(IReadOnlyList<RefItem> items) =>
        [new(null, "(non précisé)"), .. items.Select(i => new Choice<string?>(i.Code, i.Label))];

    private static string Format(int? value) => value?.ToString(CultureInfo.CurrentCulture) ?? string.Empty;

    private static int? ParseInt(string text, string field, int min, int max, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var value) && value >= min && value <= max)
        {
            return value;
        }

        errors.Add(Tr.F("{0} : nombre entier attendu entre {1} et {2}.", Tr.T(field), min, max));
        return null;
    }

    private static decimal? ParseDecimal(string text, string field, decimal min, decimal max, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        // Accepte la virgule comme le point, quelle que soit la langue du système.
        var normalized = text.Trim().Replace(',', '.');
        if (decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) && value >= min && value <= max)
        {
            return value;
        }

        errors.Add(Tr.F("{0} : nombre attendu entre {1} et {2}.", Tr.T(field), min, max));
        return null;
    }
}
