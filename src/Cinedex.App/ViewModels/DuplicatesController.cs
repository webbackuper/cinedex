using Cinedex.App.Services;
using Cinedex.Core.Localization;
using Cinedex.Core.Titles;
using Cinedex.Data;

namespace Cinedex.App.ViewModels;

/// <summary>
/// Les doublons vus de la fenêtre principale, extraits de MainWindowViewModel (ARC-01, étape 2) : la vue des
/// doublons du bandeau gauche (<see cref="DuplicatesViewModel"/>), la fiche ouverte depuis un groupe, et la
/// fusion des titres sélectionnés. La fenêtre ne fait qu'héberger la vue et relire sa liste après une fusion.
/// </summary>
internal sealed class DuplicatesController
{
    private readonly DuplicateMerger _merger;
    private readonly IDialogs _dialogs;
    private readonly Action<string> _status;
    private readonly Action<long?> _reload;
    private readonly Func<long, TitleNavigation, Task> _edit;

    /// <param name="openChanged">La vue s'ouvre (vrai : elle remplace toute autre vue de la zone centrale) ou se ferme.</param>
    /// <param name="status">Message pour la ligne d'état.</param>
    /// <param name="reload">Relit les listes du bandeau et la liste des titres, en sélectionnant ce titre s'il est donné.</param>
    /// <param name="edit">Ouvre la fiche d'un titre, avec Précédent / Suivant sur ces titres.</param>
    public DuplicatesController(
        DuplicateMerger merger,
        IDialogs dialogs,
        Func<IReadOnlyList<long>, IReadOnlyList<TitleSummary>> ordered,
        Action<bool> openChanged,
        Action<string> status,
        Action<long?> reload,
        Func<long, TitleNavigation, Task> edit)
    {
        _merger = merger;
        _dialogs = dialogs;
        _status = status;
        _reload = reload;
        _edit = edit;
        var view = new DuplicatesViewModel(merger, dialogs.ConfirmAsync, ordered);
        view.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DuplicatesViewModel.IsOpen))
            {
                openChanged(view.IsOpen);
            }
            else if (e.PropertyName == nameof(DuplicatesViewModel.Message) && view.Message is { } message)
            {
                status(message);
            }
        };
        view.Merged += (_, _) =>
        {
            reload(null);

            // La relecture annonce le nombre de titres ; ce qu'on veut lire ici, c'est ce que la fusion a fait.
            if (view.Message is { } done)
            {
                status(done);
            }
        };
        View = view;
    }

    public DuplicatesViewModel View { get; }

    /// <summary>Une autre vue est choisie : la vue des doublons se ferme.</summary>
    public void Release()
    {
        if (View.IsOpen)
        {
            View.IsOpen = false;
        }
    }

    /// <summary>
    /// Une fiche cliquée dans la vue des doublons : elle s'ouvre, et Précédent / Suivant parcourent son groupe,
    /// pour comparer les fiches avant de fusionner.
    /// </summary>
    public async Task OpenAsync(TitleSummary? title)
    {
        if (title is null || View.GroupOf(title) is not { } group)
        {
            return;
        }

        await _edit(title.Id, TitleNavigation.For(Tr.T("Doublons") + TitleNavigation.Separator + group.Label, group.TitleIds, title.Id));
        if (View.IsOpen)
        {
            // Une fiche modifiée (année, numéro TMDb) peut ne plus être en double : la vue est relue.
            await View.FindCommand.ExecuteAsync(null);
        }
    }

    /// <summary>
    /// Fusionne les titres choisis en une seule fiche, sur la seule affirmation de l'utilisateur : rien ne
    /// vérifie qu'ils désignent le même film. D'où l'avertissement, et la sauvegarde faite avant.
    /// </summary>
    public async Task MergeAsync(IReadOnlyList<TitleSummary> chosen)
    {
        ArgumentNullException.ThrowIfNull(chosen);
        var keep = chosen.OrderByDescending(t => t.Id == chosen.Min(c => c.Id) ? 0 : 1).First();
        if (!await _dialogs.ConfirmAsync(
                "Fusionner les films sélectionnés",
                Tr.F("Réunir ces {0} fiches en une seule ?\n\n{1}\n\nAttention : Cinedex ne vérifie pas qu'il s'agit du même film, c'est vous qui l'affirmez. Les fiches absorbées sont supprimées et leurs fichiers vidéo rattachés à celle qui reste ; rien n'est effacé sur le disque, et une sauvegarde de la base est faite avant.",
                    chosen.Count, string.Join("\n", chosen.Take(8).Select(t => "· " + t.TitleWithYear)) + (chosen.Count > 8 ? "\n· …" : string.Empty))))
        {
            return;
        }

        TitleMerge result;
        try
        {
            // La sauvegarde annoncée dans la question est faite ici, par le chemin commun à toutes les fusions.
            result = _merger.MergeChosen(chosen.Select(t => t.Id).ToList());
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException)
        {
            _status(ex.Message);
            return;
        }

        _reload(keep.Id);
        _status(result.Merged == 0 ? Tr.T("Rien à fusionner.") : DuplicateMerger.Describe(result));
    }
}
