using Cinedex.Core.Metadata;

namespace Cinedex.App.ViewModels;

/// <summary>Boîtes de dialogue ouvertes par les vues-modèles ; implémentée par la fenêtre principale.</summary>
public interface IDialogs
{
    Task<bool> EditTitleAsync(TitleEditorViewModel editor);

    Task<bool> ConfirmAsync(string title, string message);

    Task InformAsync(string title, string message);

    /// <summary>Question à plusieurs réponses ; renvoie le rang de celle choisie, ou -1 si la fenêtre est fermée.</summary>
    Task<int> ChooseAsync(string title, string message, params string[] answers);

    /// <summary>Met un texte dans le presse-papiers ; renvoie faux si le système ne le permet pas.</summary>
    Task<bool> CopyTextAsync(string text);

    Task<MetadataSearchResult?> SearchMetadataAsync(MetadataSearchViewModel search);

    Task<bool> EditSettingsAsync(SettingsViewModel settings);

    Task<bool> RuleSearchAsync(RuleSearchViewModel search);

    Task<bool> BulkEditAsync(BulkEditViewModel edit);

    Task<bool> ImportFolderAsync(ImportFolderViewModel import);

    Task ManageCatalogsAsync(CatalogsViewModel catalogs);

    Task<bool> ShowSeriesAsync(SeriesViewModel series);

    Task<bool> ShowPersonAsync(PersonViewModel person);

    Task<bool> ShowMatchReviewAsync(MatchReviewViewModel review);

    Task<bool> ShowCollectionsAsync(CollectionsViewModel collections);

    Task<bool> ShowSeriesTrackingAsync(SeriesTrackingViewModel tracking);

    /// <summary>Rapport « fichiers à remplacer » ; vrai si un titre a été choisi pour s'afficher.</summary>
    Task<bool> ShowReplacementReportAsync(ReplacementReportViewModel report) => Task.FromResult(false);

    /// <summary>Synchronisation des « vus » depuis Jellyfin ou Emby.</summary>
    Task ShowJellyfinSyncAsync(JellyfinSyncViewModel sync) => Task.CompletedTask;

    /// <summary>Import de l'historique Letterboxd ; vrai si quelque chose a été écrit.</summary>
    Task<bool> ShowLetterboxdImportAsync(LetterboxdImportViewModel import) => Task.FromResult(false);

    /// <summary>Contrôle d'intégrité des vidéos ; vrai si l'on ferme pour afficher un titre ou les titres en défaut.</summary>
    Task<bool> ShowIntegrityCheckAsync(IntegrityCheckViewModel check) => Task.FromResult(false);

    /// <summary>Fenêtre de l'affichage web (activation, QR code, code d'accès).</summary>
    Task ShowWebShowcaseAsync(WebShowcaseViewModel showcase) => Task.CompletedTask;

    /// <summary>Ouvre l'aide (fenêtre indépendante, non bloquante) ou la ramène au premier plan.</summary>
    void ShowHelp(HelpViewModel help);
}
