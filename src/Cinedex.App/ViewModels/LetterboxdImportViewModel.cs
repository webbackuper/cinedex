using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using Cinedex.Core.Localization;
using Cinedex.Core.Titles;
using Cinedex.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cinedex.App.ViewModels;

/// <summary>
/// Import de l'historique Letterboxd : lecture de l'export (.zip ou CSV), aperçu des correspondances, puis écriture
/// de l'aperçu seulement. Cinedex ne fait qu'ajouter : un visionnage déjà présent le même jour n'est pas doublé,
/// une note ne remplit que « Ma note » vide. Un deuxième import du même fichier n'ajoute donc rien. L'import
/// s'annule par Ctrl+Z comme les autres opérations en masse.
/// </summary>
public sealed partial class LetterboxdImportViewModel(ViewingImportRepository imports, UndoJournal? undo = null) : ObservableObject
{
    private ViewingImportPlan _viewings = ViewingImportPlan.Empty;
    private RatingImportPlan _ratings = RatingImportPlan.Empty;

    public ObservableCollection<ViewingMatch> ToAdd { get; } = [];

    public ObservableCollection<RatingMatch> RatingsToSet { get; } = [];

    /// <summary>Déjà dans Cinedex : visionnages du même jour, et notes que Cinedex garde.</summary>
    public ObservableCollection<string> AlreadyPresent { get; } = [];

    public ObservableCollection<UnmatchedViewing> Unmatched { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    public partial bool HasPreview { get; private set; }

    [ObservableProperty]
    public partial string? PreviewSummary { get; private set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = Tr.T("Choisissez l'export Letterboxd (.zip) : sur letterboxd.com, Settings > Data > Export your data.");

    [ObservableProperty]
    public partial string? FileName { get; private set; }

    /// <summary>Vrai si l'import a écrit quelque chose (la fenêtre principale se relit).</summary>
    public bool Changed { get; private set; }

    public bool HasUnmatched => Unmatched.Count > 0;

    public string ApplyText => Tr.F("Ajouter {0} visionnage(s) et {1} note(s)", ToAdd.Count, RatingsToSet.Count);

    private bool CanApply() => !IsBusy && HasPreview && ToAdd.Count + RatingsToSet.Count > 0;

    /// <summary>Lit l'export et prépare l'aperçu, sans rien écrire.</summary>
    public async Task LoadAsync(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        IsBusy = true;
        FileName = Path.GetFileName(path);
        try
        {
            var (export, viewings, ratings) = await Task.Run(() =>
            {
                var read = LetterboxdExport.Read(path);
                return (read, imports.Plan(read.Viewings), imports.PlanRatings(read.Ratings));
            });
            Show(viewings, ratings, export.Rejected);
            Status = Tr.F("{0} : {1} visionnage(s) et {2} note(s) lus. Rien n'est encore écrit.", string.Join(", ", export.Files), export.Viewings.Count, export.Ratings.Count);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Show(ViewingImportPlan.Empty, RatingImportPlan.Empty, []);
            Status = Tr.F("Export illisible : {0}", ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Écrit exactement l'aperçu affiché, en une transaction par sorte, avec de quoi l'annuler.</summary>
    [RelayCommand(CanExecute = nameof(CanApply))]
    private void Apply()
    {
        var ids = ToAdd.Select(m => m.TitleId).Concat(RatingsToSet.Select(m => m.TitleId)).Distinct().ToList();
        int viewings = 0, ratings = 0;
        void Work()
        {
            viewings = imports.Apply(_viewings);
            ratings = imports.ApplyRatings(_ratings);
        }

        if (undo is null)
        {
            Work();
        }
        else
        {
            undo.Run(Tr.F("Import Letterboxd ({0} titre(s))", ids.Count), ids, Work);
        }

        Changed |= viewings + ratings > 0;
        Status = Tr.F("{0} visionnage(s) et {1} note(s) ajouté(s). Un nouvel import du même fichier n'ajoutera rien.", viewings, ratings);
        Show(ViewingImportPlan.Empty, RatingImportPlan.Empty, []);
        HasPreview = false;
    }

    /// <summary>Rapport des lignes non rapprochées, une par ligne (titre, année, raison), à copier ou garder.</summary>
    public string UnmatchedReport()
    {
        var report = new StringBuilder();
        foreach (var miss in Unmatched)
        {
            report.Append(miss.Source.Name);
            if (miss.Source.Year is { } year)
            {
                report.Append(" (").Append(year.ToString(CultureInfo.InvariantCulture)).Append(')');
            }

            report.Append('\t').Append(miss.Reason).Append('\t').AppendLine(miss.Source.SourceId);
        }

        return report.ToString();
    }

    private void Show(ViewingImportPlan viewings, RatingImportPlan ratings, IReadOnlyList<string> rejected)
    {
        _viewings = viewings;
        _ratings = ratings;
        ToAdd.Clear();
        RatingsToSet.Clear();
        AlreadyPresent.Clear();
        Unmatched.Clear();
        foreach (var match in viewings.ToAdd)
        {
            ToAdd.Add(match);
        }

        foreach (var match in ratings.ToSet)
        {
            RatingsToSet.Add(match);
        }

        foreach (var match in viewings.AlreadyPresent)
        {
            AlreadyPresent.Add(match.WatchedAt is { } when ? Tr.F("{0} : vu le {1}", match.Title, when[..10]) : Tr.F("{0} : déjà vu", match.Title));
        }

        foreach (var match in ratings.Kept)
        {
            AlreadyPresent.Add(Tr.F("{0} : note Letterboxd {1}. {2}", match.Title, match.RatingText, match.CurrentText));
        }

        // Un film absent du catalogue revient dans le journal, les vus et les notes : une seule ligne au rapport.
        foreach (var miss in viewings.Unmatched.Concat(ratings.Unmatched).DistinctBy(m => (m.Source.Name, m.Source.Year)))
        {
            Unmatched.Add(miss);
        }

        foreach (var line in rejected)
        {
            Unmatched.Add(new UnmatchedViewing(new ExternalViewing(line, line, null, null, null, null, null), Tr.T("Ligne illisible")));
        }

        HasPreview = viewings.ToAdd.Count + viewings.AlreadyPresent.Count + ratings.ToSet.Count + ratings.Kept.Count + Unmatched.Count > 0;
        PreviewSummary = Tr.F(
            "{0} visionnage(s) et {1} note(s) à ajouter · {2} déjà dans Cinedex · {3} non rapproché(s)",
            ToAdd.Count,
            RatingsToSet.Count,
            AlreadyPresent.Count,
            Unmatched.Count);
        OnPropertyChanged(nameof(ApplyText));
        OnPropertyChanged(nameof(HasUnmatched));
        ApplyCommand.NotifyCanExecuteChanged();
    }
}
