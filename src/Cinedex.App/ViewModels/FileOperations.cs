using Cinedex.App.Services;
using Cinedex.Core;
using Cinedex.Core.Localization;

namespace Cinedex.App.ViewModels;

/// <summary>
/// Opérations sur les fichiers des titres, extraites de la fenêtre principale (ARC-01, étape 4) : renommage
/// d'après la fiche, écriture et mise à jour des .nfo, infos techniques, vérification des fichiers, copie des
/// chemins. Les opérations longues passent par <see cref="LongOperation"/> : barre d'occupation et bouton
/// « Interrompre ».
/// </summary>
/// <param name="selected">Titres sélectionnés.</param>
/// <param name="shown">Titres affichés, pris quand rien n'est sélectionné.</param>
/// <param name="touch">Relit les lignes touchées (ou toute la liste au-delà de quelques centaines).</param>
/// <param name="refresh">Relit toute la liste en gardant la sélection.</param>
internal sealed class FileOperations(
    IOperationHost host,
    IDialogs dialogs,
    MediaContext? media,
    FileRenameService? renames,
    Func<IReadOnlyList<long>> selected,
    Func<IReadOnlyList<long>> shown,
    Action<IReadOnlyList<long>> touch,
    Action refresh)
{
    public bool CanRename => renames is not null;

    private static void Journal(string message) => ActivityJournal.Current.Write(message);

    /// <summary>La sélection, ou tous les titres affichés quand rien n'est sélectionné.</summary>
    private (IReadOnlyList<long> Ids, bool FromSelection) Scope()
    {
        var ids = selected();
        return ids.Count > 0 ? (ids, true) : (shown(), false);
    }

    /// <summary>
    /// Renomme les fichiers vidéo de la sélection d'après leur fiche. Le plan est montré avant d'être
    /// appliqué : c'est la seule action du menu qui touche au disque, et elle ne se défait pas.
    /// </summary>
    public async Task RenameAsync()
    {
        if (renames is null)
        {
            return;
        }

        var planned = renames.Plan(selected());
        var doable = planned.Where(p => p.CanRename).ToList();
        if (doable.Count == 0)
        {
            host.Status = planned.Count == 0
                ? Tr.T("Aucun fichier vidéo dans la sélection.")
                : Tr.F("Rien à renommer : {0}", string.Join(", ", planned.Select(p => p.Problem).Distinct()));
            return;
        }

        var preview = string.Join("\n", doable.Take(8).Select(p => $"· {p.OldName}  →  {p.NewName}"));
        var skipped = planned.Count - doable.Count;
        if (!await dialogs.ConfirmAsync(
                "Renommer les fichiers",
                Tr.F("Renommer {0} fichier(s) sur le disque d'après leur fiche ?\n\n{1}{2}\n\nLe .nfo qui accompagne un fichier est renommé avec lui. Cette action ne se défait pas.",
                    doable.Count,
                    preview + (doable.Count > 8 ? "\n· …" : string.Empty),
                    skipped == 0 ? string.Empty : Tr.F("\n\n{0} fichier(s) laissé(s) de côté (déjà au bon nom, introuvable ou nom déjà pris).", skipped))))
        {
            return;
        }

        var done = renames.Apply(doable, out var problems);
        touch(selected());
        host.Status = problems.Count == 0
            ? Tr.F("{0} fichier(s) renommé(s)", done)
            : Tr.F("{0} fichier(s) renommé(s), {1} échec(s)", done, problems.Count);
        Journal($"Renommage de {done} fichier(s) d'après leur fiche, {problems.Count} échec(s)");
        if (problems.Count > 0)
        {
            await dialogs.InformAsync("Renommer les fichiers", string.Join('\n', problems.Take(20)));
        }
    }

    /// <summary>Crée ou complète le .nfo des fichiers de la sélection, ou de tous les titres affichés.</summary>
    public void WriteNfo()
    {
        if (media?.Nfo is not { } nfo)
        {
            return;
        }

        var written = Scope().Ids.Sum(id => nfo.WriteForTitle(id));
        host.Status = Tr.F("{0} fichier(s) .nfo créé(s) ou complété(s)", written);
        Journal($"{written} fichier(s) .nfo créé(s) ou complété(s)");
    }

    /// <summary>
    /// Réécrit le .nfo des fichiers de la sélection en remplaçant les valeurs déjà présentes, là où
    /// « Écrire les .nfo » se contente de compléter les champs vides. C'est ce qu'il faut après avoir corrigé
    /// des fiches : sans cela, le .nfo garde ce qu'il avait de faux. Une copie .nfo.bak est faite si le
    /// réglage le demande, et aucun fichier vidéo n'est touché.
    /// </summary>
    public async Task UpdateNfoAsync()
    {
        if (media?.Nfo is not { } nfo)
        {
            return;
        }

        var (ids, fromSelection) = Scope();
        var scope = fromSelection
            ? Tr.F("les {0} titre(s) sélectionné(s)", ids.Count)
            : Tr.F("les {0} titre(s) affiché(s)", ids.Count);
        if (ids.Count == 0 || !await dialogs.ConfirmAsync(
                "Mettre à jour les .nfo",
                Tr.F("Réécrire les .nfo existants de {0} depuis les fiches de Cinedex ?\nLes valeurs déjà présentes sont remplacées. Aucun .nfo n'est créé, et les fichiers vidéo ne sont pas touchés.", scope)))
        {
            return;
        }

        // « Mettre à jour » ne crée rien de lui-même : un film sans .nfo reste sans, sauf demande expresse.
        var options = new Cinedex.Media.NfoWriteOptions { OverwriteExisting = true, OnlyExisting = true, Backup = nfo.Settings.Backup };
        var written = ids.Sum(id => nfo.WriteForTitle(id, options));
        var created = 0;

        // Les films sans .nfo ne sont pas passés sous silence : on demande, une fois, s'il faut les créer.
        if (nfo.WithoutNfo(ids) is { Count: > 0 } missing && await dialogs.ConfirmAsync(
                "Créer les .nfo manquants",
                Tr.F("{0} film(s) de la sélection n'ont pas de .nfo. Les créer maintenant ?", missing.Count)))
        {
            created = missing.Sum(id => nfo.WriteForTitle(id, options with { OnlyExisting = false }));
        }

        host.Status = created == 0
            ? Tr.F("{0} fichier(s) .nfo mis à jour", written)
            : Tr.F("{0} fichier(s) .nfo mis à jour, {1} créé(s)", written, created);
        Journal($"{written} fichier(s) .nfo mis à jour depuis les fiches, {created} créé(s)");
    }

    /// <summary>
    /// Relit les infos techniques (MediaInfo) des fichiers de la sélection, ou de tous les titres affichés.
    /// Interruptible : ce qui a été lu avant l'interruption est gardé, et les lignes sont relues.
    /// </summary>
    public Task RefreshTechnicalAsync()
    {
        if (media is null)
        {
            return Task.CompletedTask;
        }

        var ids = Scope().Ids;
        return LongOperation.RunAsync(host, null, async token =>
        {
            try
            {
                var (read, tool) = await media.Import.RefreshTechnicalAsync(ids, host.TrackedProgress(ids.Sum(id => media.Files.FilesOf(id).Count)), token);
                host.Status = tool == "aucun"
                    ? "MediaInfo introuvable : indiquez son chemin dans les réglages."
                    : Tr.F("{0} fichier(s) analysé(s) avec {1}", read, tool);
            }
            finally
            {
                touch(selected());
            }
        });
    }

    /// <summary>Repère les fichiers introuvables et retrouve ceux qui ont été déplacés sous un dossier surveillé.</summary>
    public Task CheckFilesAsync()
    {
        if (media is null)
        {
            return Task.CompletedTask;
        }

        return LongOperation.RunAsync(host, "Vérification des fichiers...", async token =>
        {
            (int Missing, int Relinked) found;
            try
            {
                found = await media.Import.CheckFilesAsync(token);
            }
            finally
            {
                // La relecture d'abord, même interrompue (la présence est déjà notée) : lancée après le compte
                // rendu, elle le remplaçait par le nombre de titres.
                refresh();
            }

            var (missing, relinked) = found;
            host.Status = Tr.F("{0} fichier(s) introuvable(s) (disque non branché ?), {1} retrouvé(s) après déplacement", missing, relinked);
            Journal($"Vérification des fichiers : {missing} introuvable(s), {relinked} retrouvé(s) après déplacement");
        });
    }

    /// <summary>Copie les chemins des fichiers de la sélection : de quoi les reprendre dans un script ou un transfert.</summary>
    public async Task CopyPathsAsync()
    {
        if (media is null)
        {
            return;
        }

        var paths = selected().SelectMany(id => media.Files.FilesOf(id)).Select(f => f.FullPath).ToList();
        if (paths.Count == 0)
        {
            host.Status = Tr.T("Aucun fichier vidéo dans la sélection.");
            return;
        }

        host.Status = await dialogs.CopyTextAsync(string.Join(Environment.NewLine, paths))
            ? Tr.F("{0} chemin(s) copié(s)", paths.Count)
            : Tr.T("Presse-papiers indisponible.");
    }
}
