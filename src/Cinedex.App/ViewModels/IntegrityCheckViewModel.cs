using System.Collections.ObjectModel;
using Cinedex.Core.Localization;
using Cinedex.Core.Titles;
using Cinedex.Data;
using Cinedex.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cinedex.App.ViewModels;

/// <summary>Un fichier signalé par le contrôle d'intégrité.</summary>
public sealed class IntegrityRow(IntegrityDefect defect)
{
    public IntegrityDefect Defect { get; } = defect;

    public long TitleId => Defect.TitleId;

    public string Title => Defect.Year is { } year ? $"{Defect.Title} ({year})" : Defect.Title;

    public string Status => IntegrityCheckViewModel.Describe(Defect.Result.Status);

    public string Level => Defect.Result.Level == IntegrityLevel.Full ? Tr.T("contrôle complet") : Tr.T("contrôle rapide");

    public string? Detail => Defect.Result.Detail;

    public string Path => Defect.FullPath;
}

/// <summary>
/// Contrôle d'intégrité des fichiers vidéo, en lecture seule : repère les fichiers vides, tronqués ou
/// illisibles avant d'offrir un disque. Un fichier à la fois, en priorité basse ; annulable ; une reprise ne
/// recontrôle pas les fichiers inchangés (même taille, même date). Un disque débranché ou un partage réseau
/// absent est constaté une fois pour son dossier racine et ses fichiers sont comptés « absents ».
/// </summary>
public sealed partial class IntegrityCheckViewModel : ObservableObject
{
    private readonly IntegrityRepository _repository;
    private readonly IntegrityChecker _checker;
    private readonly IReadOnlyList<long> _selection;
    private Action? _stop;

    public IntegrityCheckViewModel(IntegrityRepository repository, IntegrityChecker checker, IReadOnlyList<long>? selection = null)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(checker);
        _repository = repository;
        _checker = checker;
        _selection = selection ?? [];
        SelectionOnly = _selection.Count > 1;
        LoadDefects();
    }

    public ObservableCollection<IntegrityRow> Defects { get; } = [];

    public bool HasDefects => Defects.Count > 0;

    [ObservableProperty]
    public partial IntegrityRow? Selected { get; set; }

    public string DefectsHeader => Tr.F("{0} fichier(s) en défaut", Defects.Count);

    public bool HasSelection => _selection.Count > 0;

    public string SelectionText => Tr.F("Seulement les {0} titre(s) sélectionné(s)", _selection.Count);

    [ObservableProperty]
    public partial bool SelectionOnly { get; set; }

    /// <summary>Décodage complet ; proposé seulement si ffmpeg ou ffprobe est installé.</summary>
    [ObservableProperty]
    public partial bool FullCheck { get; set; }

    public bool CanCheck => _checker.CanCheckQuick;

    public bool CanCheckFull => _checker.CanCheckFull;

    public string ToolsText =>
        !_checker.CanCheckQuick
            ? Tr.T("Ni MediaInfo ni ffprobe n'est disponible : indiquez leur emplacement dans Réglages > Lecture et outils.")
            : Tr.F("Contrôle rapide : {0}.", _checker.QuickTool!) + " "
                + (_checker.FullTool is { } full
                    ? Tr.F("Contrôle complet : {0}, trouvé sur ce poste.", full)
                    : Tr.T("Contrôle complet indisponible : il faut ffmpeg ou ffprobe installé sur ce poste (Cinedex ne les fournit pas)."));

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial double Progress { get; set; }

    [ObservableProperty]
    public partial string? ProgressText { get; set; }

    [ObservableProperty]
    public partial string? Message { get; set; }

    public int CheckedCount { get; private set; }

    public int SkippedCount { get; private set; }

    public int AbsentCount { get; private set; }

    public int FoundCount { get; private set; }

    /// <summary>Fichiers présents mais non contrôlés (verrouillés, accès refusé) : rien n'est enregistré, ils seront repris.</summary>
    public int FailedCount { get; private set; }

    /// <summary>Titre à afficher dans le catalogue en fermant (double-clic sur une ligne).</summary>
    public long? ChosenTitleId { get; private set; }

    /// <summary>Vrai si l'on ferme pour afficher tous les titres en défaut dans le catalogue.</summary>
    public bool ShowDefectsInCatalog { get; private set; }

    /// <summary>Vrai si au moins un résultat a été enregistré (le filtre du catalogue est à relire).</summary>
    public bool Changed { get; private set; }

    public void Choose(long titleId) => ChosenTitleId = titleId;

    public void ShowInCatalog() => ShowDefectsInCatalog = true;

    public static string Describe(IntegrityStatus status) => status switch
    {
        IntegrityStatus.Empty => Tr.T("Fichier vide"),
        IntegrityStatus.Truncated => Tr.T("Fichier tronqué"),
        IntegrityStatus.Unreadable => Tr.T("Illisible ou format non reconnu"),
        IntegrityStatus.Errors => Tr.T("Erreurs au décodage"),
        _ => Tr.T("Sans défaut"),
    };

    private bool CanStart() => !IsRunning && CanCheck;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        using var cancel = new CancellationTokenSource();
        _stop = cancel.Cancel;
        IsRunning = true;
        Message = null;
        CheckedCount = SkippedCount = AbsentCount = FoundCount = FailedCount = 0;
        var level = FullCheck && CanCheckFull ? IntegrityLevel.Full : IntegrityLevel.Quick;
        var scope = SelectionOnly && HasSelection ? _selection : null;
        var progress = new Progress<(int Done, int Total, string Name)>(p =>
        {
            Progress = p.Total == 0 ? 1 : (double)p.Done / p.Total;
            ProgressText = Tr.F("{0} / {1} : {2}", p.Done, p.Total, p.Name);
        });
        var stopped = false;
        try
        {
            await Task.Run(() => RunAsync(scope, level, progress, cancel.Token), CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            stopped = true;
        }
        finally
        {
            _stop = null;
            IsRunning = false;
        }

        LoadDefects();
        Progress = 1;
        ProgressText = null;
        var counts = Tr.F(
            "{0} fichier(s) contrôlé(s), {1} inchangé(s) depuis le dernier contrôle, {2} absent(s) (disque débranché ?), {3} en défaut.",
            CheckedCount,
            SkippedCount,
            AbsentCount,
            FoundCount);
        if (FailedCount > 0)
        {
            counts += " " + Tr.F("{0} fichier(s) non lu(s) (verrouillé ou accès refusé), repris au prochain contrôle.", FailedCount);
        }

        Message = stopped
            ? Tr.T("Arrêté.") + " " + counts + " " + Tr.T("Relancer reprend sans recontrôler les fichiers déjà faits.")
            : counts;
    }

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Cancel() => _stop?.Invoke();

    private async Task RunAsync(IReadOnlyCollection<long>? scope, IntegrityLevel level, IProgress<(int, int, string)> progress, CancellationToken cancellationToken)
    {
        var targets = _repository.Targets(scope);
        var roots = new Dictionary<string, bool>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        for (var i = 0; i < targets.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var target = targets[i];
            progress.Report((i, targets.Count, System.IO.Path.GetFileName(target.FullPath)));
            if (!RootAvailable(roots, target.FullPath))
            {
                AbsentCount++;
                continue;
            }

            var info = new FileInfo(target.FullPath);
            if (!info.Exists)
            {
                AbsentCount++;
                continue;
            }

            var stamp = IntegrityRepository.Stamp(info.LastWriteTimeUtc);
            if (target.IsUpToDate(info.Length, stamp, level))
            {
                SkippedCount++;
                continue;
            }

            IntegrityResult result;
            try
            {
                result = await _checker.CheckAsync(target.FullPath, level, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                AbsentCount++;
                continue;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                // Fichier verrouillé, accès refusé, outil qui ne démarre pas : rien n'est enregistré, il sera repris.
                FailedCount++;
                continue;
            }

            _repository.Save(target.FileId, result, info.Length, stamp);
            Changed = true;
            CheckedCount++;
            if (result.IsDefect)
            {
                FoundCount++;
            }
        }

        progress.Report((targets.Count, targets.Count, string.Empty));
    }

    /// <summary>
    /// Le dossier racine du fichier (lettre de disque, partage réseau) est-il joignable ? Vérifié une fois par
    /// racine : un partage absent peut mettre plusieurs secondes à répondre, il ne faut pas l'attendre par fichier.
    /// </summary>
    private static bool RootAvailable(Dictionary<string, bool> roots, string path)
    {
        var root = System.IO.Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root))
        {
            return true;
        }

        if (!roots.TryGetValue(root, out var available))
        {
            available = Directory.Exists(root);
            roots[root] = available;
        }

        return available;
    }

    private void LoadDefects()
    {
        Defects.Clear();
        foreach (var defect in _repository.Defects())
        {
            Defects.Add(new IntegrityRow(defect));
        }

        OnPropertyChanged(nameof(HasDefects));
        OnPropertyChanged(nameof(DefectsHeader));
    }
}
