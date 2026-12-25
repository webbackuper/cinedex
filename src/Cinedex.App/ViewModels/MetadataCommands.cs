using Cinedex.App.Services;
using Cinedex.Core;
using Cinedex.Core.Localization;
using Cinedex.Core.Metadata;
using Cinedex.Core.Titles;
using Cinedex.Data;
using Cinedex.Metadata.Tmdb;

namespace Cinedex.App.ViewModels;

/// <summary>Ce que les commandes TMDb demandent à la fenêtre principale.</summary>
internal interface IMetadataHost : IOperationHost
{
    IReadOnlyList<long> SelectedIds { get; }

    /// <summary>Vide le champ « Nouveau titre » une fois le titre ajouté.</summary>
    void ClearNewTitle();

    /// <summary>Relit toute la liste et pose cette sélection.</summary>
    void Refresh(IReadOnlyList<long> keep);

    /// <summary>Relit les lignes touchées (toute la liste au-delà de quelques centaines).</summary>
    void Touch(IReadOnlyList<long> ids);

    /// <summary>Relit le bandeau gauche (listes, étiquettes, listes de référence).</summary>
    void ReloadSideLists();

    /// <summary>Relit les suggestions affichées dans la fiche.</summary>
    void ReloadSuggestions();

    Task OpenSettingsAsync();

    /// <summary>Ouvre la revue des correspondances à vérifier.</summary>
    Task OpenReviewAsync();

    /// <summary>Fait l'opération en gardant de quoi l'annuler (Ctrl+Z).</summary>
    Task UndoableAsync(string label, IReadOnlyCollection<long> ids, Func<Task> work);

    /// <summary>Avertissement à joindre quand l'opération dépasse ce que Cinedex sait annuler ; vide sinon.</summary>
    string NoUndoWarning(int count);
}

/// <summary>
/// Commandes TMDb de la fenêtre principale, extraites de MainWindowViewModel (ARC-01, étape 5) : ajout depuis
/// TMDb, liaison ou mise à jour d'une fiche, mise à jour en lot, suggestions, compléter la liste de souhaits
/// depuis une liste de référence. Toutes passent par <see cref="RunAsync"/> : barre d'occupation, bouton
/// « Interrompre » relié aux appels TMDb, erreurs de TMDb traduites en message.
/// </summary>
internal sealed class MetadataCommands(
    IMetadataHost host,
    IDialogs dialogs,
    MetadataService metadata,
    TitleRepository titles,
    SuggestionRepository? suggestions,
    ReferenceListService? lists,
    ApiGate? gate)
{
    private static void Journal(string message) => ActivityJournal.Current.Write(message);

    /// <summary>
    /// Coordinateur des opérations TMDb, sur <see cref="LongOperation"/> : quota du jour remis à zéro, puis
    /// l'opération, interruptible. Un quota atteint, une clé refusée ou TMDb injoignable finissent en message ;
    /// la clé refusée ouvre les réglages.
    /// </summary>
    public Task RunAsync(Func<CancellationToken, Task> action) =>
        LongOperation.RunAsync(host, "Connexion à TMDb...", async token =>
        {
            gate?.Reset();
            try
            {
                await action(token);
            }
            catch (ApiLimitAbortedException ex)
            {
                // La relecture d'abord : lancée après, elle remplaçait l'explication par le nombre de titres.
                host.Refresh(host.SelectedIds);
                host.Status = ex.Message;
            }
            catch (TmdbAuthenticationException ex)
            {
                host.Status = ex.Message;
                await host.OpenSettingsAsync();
            }
            catch (Exception ex) when (ex is TmdbUnavailableException or KeyNotFoundException or HttpRequestException
                                       || (ex is TaskCanceledException && !token.IsCancellationRequested))
            {
                // Un délai dépassé côté réseau, pas l'interruption demandée : celle-ci finit sur « Interrompu. ».
                host.Status = ex.Message;
            }
        });

    /// <summary>Recherche sur TMDb (texte saisi ou boîte de recherche) et importe le titre choisi.</summary>
    public async Task AddFromTmdbAsync(string text)
    {
        var search = new MetadataSearchViewModel(metadata, text);
        if (await dialogs.SearchMetadataAsync(search) is not { } choice)
        {
            return;
        }

        await RunAsync(async token =>
        {
            var id = await metadata.ImportAsync(choice, ImportOptions.Default, token);
            host.ClearNewTitle();
            host.Refresh([id]);
            host.Status = Tr.F("« {0} » ajouté depuis TMDb", choice.Title);
            Journal($"Ajouté depuis TMDb : {choice.Title} (TMDb {choice.SourceId})");
        });
    }

    /// <summary>
    /// Associe le titre à une fiche TMDb (recherche par son titre et son année) ou, s'il l'est déjà, rafraîchit
    /// sa fiche. Un titre verrouillé n'est pas modifié.
    /// </summary>
    public async Task LinkAsync(TitleDetail detail)
    {
        // Une fiche déjà liée se rafraîchit depuis sa propre référence, section comprise : un téléfilm
        // rattaché à « tv » doit être redemandé à « tv », pas à « movie ».
        var reference = detail.Tmdb;
        var keepKind = reference is not null;
        if (reference is null)
        {
            var query = detail.Year is { } y ? $"{detail.Title} ({y})" : detail.Title;
            var search = new MetadataSearchViewModel(metadata, query);
            if (await dialogs.SearchMetadataAsync(search) is not { } choice)
            {
                return;
            }

            // Un choix fait dans la recherche décide aussi du genre : l'utilisateur a vu ce qu'il prenait.
            reference = new TmdbReference(choice.Kind, choice.SourceId);
        }

        await RunAsync(async token =>
        {
            var applied = await metadata.UpdateAsync(
                detail.Id, reference.Kind, reference.Id, ImportOptions.Default with { KeepKind = keepKind }, token);
            host.Touch([detail.Id]);
            host.Status = applied ? "Fiche mise à jour depuis TMDb" : "Titre verrouillé : non modifié";
            Journal(applied ? $"Fiche mise à jour depuis TMDb : {detail.Title} (TMDb {reference.Text})" : $"Titre verrouillé, non modifié : {detail.Title}");
        });
    }

    /// <summary>
    /// Met à jour ces titres depuis TMDb, après confirmation : les fiches existantes sont complétées sur place
    /// (identification par titre et année pour les titres scannés), aucune entrée n'est créée. Annulable par
    /// Ctrl+Z, y compris une mise à jour interrompue en chemin.
    /// </summary>
    public async Task UpdateAsync(IReadOnlyList<long> ids, string scope)
    {
        if (ids.Count == 0 || !await dialogs.ConfirmAsync(
                "Mettre à jour via TMDb",
                Tr.F("Mettre à jour {0} depuis TMDb ?\nLes fiches existantes sont complétées sur place, aucune entrée n'est créée. Les titres verrouillés sont ignorés.", scope) + host.NoUndoWarning(ids.Count)))
        {
            return;
        }

        await RunAsync(async token =>
        {
            var targets = ids.Select(titles.Get).OfType<TitleDetail>().ToList();
            var progress = host.TrackedProgress(targets.Count);
            BatchResult result = null!;
            try
            {
                await host.UndoableAsync(
                    Tr.F("Mise à jour via TMDb de {0} titre(s)", targets.Count),
                    targets.Select(t => t.Id).ToList(),
                    async () => result = await metadata.UpdateTitlesAsync(targets, ImportOptions.Default, progress, token));
            }
            finally
            {
                // Interrompue ou arrêtée par le quota, une partie des fiches a déjà changé : on la montre.
                host.ReloadSideLists();
                host.Touch(ids);
            }

            host.Status = Tr.F("{0} mis à jour, {1} à vérifier, {2} non trouvé(s), {3} ignoré(s), {4} échec(s)", result.Updated, result.ToReview, result.NotFound, result.Skipped, result.Failed);
            Journal($"Mise à jour via TMDb de {targets.Count} titre(s) : {result.Updated} mis à jour, {result.ToReview} à vérifier, {result.NotFound} non trouvé(s), {result.Skipped} ignoré(s), {result.Failed} échec(s)");
            if (result.ToReview > 0)
            {
                // Les titres sans ambiguïté sont à jour ; il ne reste que les choix à faire.
                await host.OpenReviewAsync();
            }
            else if (result.Messages is { Count: > 0 } messages)
            {
                await dialogs.InformAsync("Mise à jour via TMDb", host.Status + "\n\n" + string.Join('\n', messages.Take(30)));
            }
        });
    }

    /// <summary>
    /// Ajoute à la liste de souhaits les films de la liste choisie qui manquent au catalogue, étiquetés à son
    /// nom. Un appel TMDb par film : c'est long, et c'est pourquoi on le demande avant de le faire.
    /// </summary>
    public async Task AddMissingToWishlistAsync(ReferenceList list)
    {
        if (lists is null)
        {
            return;
        }

        if (!await dialogs.ConfirmAsync(
                "Compléter la liste de souhaits",
                Tr.F("Ajouter à votre liste de souhaits les {0} film(s) de « {1} » que vous n'avez pas ?\nChaque film demande sa fiche à TMDb : comptez une poignée de minutes. Ils seront marqués non possédés et étiquetés « {1} ».", list.Missing, list.Name)))
        {
            return;
        }

        await RunAsync(async token =>
        {
            var progress = host.TrackedProgress(list.Missing);
            var (added, notFound) = await lists.AddMissingToWishlistAsync(list, progress, token);
            host.ReloadSideLists();
            host.Refresh([]);
            host.Status = Tr.F("{0} film(s) ajouté(s) à la liste de souhaits, {1} introuvable(s) sur TMDb", added, notFound);
            Journal($"Liste « {list.Name} » : {added} film(s) ajoutés à la liste de souhaits, {notFound} introuvables sur TMDb");
        });
    }

    /// <summary>
    /// Demande les suggestions de TMDb pour un titre et les garde en base. À part de la commande, parce que
    /// l'onglet Recommandations de la fiche ouverte les demande pour le titre qu'il édite, pas pour l'affiché.
    /// </summary>
    public async Task FetchSuggestionsAsync(TitleDetail title)
    {
        if (title.TmdbId is not { } sourceId || suggestions is null)
        {
            return;
        }

        await RunAsync(async token =>
        {
            var found = await metadata.RecommendationsAsync(title.Kind, sourceId, token);
            suggestions.Save(title.Id, found);
            host.ReloadSuggestions();
            host.Status = found.Count == 0
                ? Tr.T("TMDb ne propose rien pour ce titre.")
                : Tr.F("{0} suggestion(s) de TMDb.", found.Count);
        });
    }

    /// <summary>
    /// Un film suggéré qu'on n'a pas : sa fiche est rapatriée de TMDb et il entre en liste de souhaits. La
    /// question est posée avant, puisque chaque ajout coûte un appel et une entrée au catalogue.
    /// </summary>
    public async Task AddSuggestionToWishlistAsync(TmdbSuggestion suggestion)
    {
        if (!await dialogs.ConfirmAsync(
                "Ajouter à la liste de souhaits",
                Tr.F("Ajouter « {0} » à votre liste de souhaits ? Sa fiche est rapatriée de TMDb, et il est marqué non possédé.", suggestion.Name)))
        {
            return;
        }

        await RunAsync(async token =>
        {
            var result = new MetadataSearchResult(suggestion.Kind, suggestion.TmdbId, suggestion.Name, null, suggestion.Year, null, suggestion.PosterPath, suggestion.Rating);
            var id = await metadata.ImportAsync(result, ImportOptions.Default, token);
            titles.SetOwned([id], false);
            host.ReloadSuggestions();
            host.Refresh([id]);
            host.Status = Tr.F("« {0} » ajouté à la liste de souhaits.", suggestion.Name);
            Journal($"Ajouté à la liste de souhaits depuis les suggestions TMDb : {suggestion.Name} (TMDb {suggestion.TmdbId})");
        });
    }
}
