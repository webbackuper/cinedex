using Cinedex.App.Services;
using Cinedex.Core;
using Cinedex.Core.Localization;
using Cinedex.Core.Titles;
using Cinedex.Data;

namespace Cinedex.App.ViewModels;

/// <summary>
/// Ce qu'une opération longue lancée depuis la fenêtre principale partage avec elle : la barre d'occupation,
/// la ligne d'état et le bouton « Interrompre ». Sert aux parties extraites de MainWindowViewModel (ARC-01).
/// </summary>
internal interface IOperationHost
{
    bool IsBusy { get; set; }

    string Status { get; set; }

    /// <summary>Ouvre une opération interruptible ; à refermer par <see cref="EndCancellable"/>.</summary>
    CancellationTokenSource BeginCancellable();

    void EndCancellable();
}

/// <summary>
/// « Exporter vers un disque cadeau », extrait de la fenêtre principale (ARC-01, étape 1) : choix du disque USB
/// qui porte les films, plan vérifié avant d'écrire (fichiers hors du disque, place, coffret existant),
/// récapitulatif, puis export interruptible. Cinedex.exe en mode coffret, une copie nettoyée du catalogue aux
/// chemins relatifs, VLC, Catalogue.html et LISEZ-MOI.txt ; les films ne sont ni copiés ni touchés.
/// </summary>
internal sealed class GiftExportViewModel(
    IOperationHost host,
    IDialogs dialogs,
    GiftExportService export,
    TitleRepository titles,
    Func<IReadOnlyList<MediaFileEntry>> allFiles,
    Func<string?> catalogName,
    Func<IReadOnlyList<GiftDriveCandidate>> scanner)
{
    public async Task ExportAsync()
    {
        // Seuls les disques USB sont proposés ; celui qui porte le plus de fichiers du catalogue vient d'abord.
        var files = allFiles();
        GiftDriveCandidate drive;
        while (true)
        {
            var drives = GiftDrives.Select(scanner())
                .OrderByDescending(d => files.Count(f => f.FullPath.StartsWith(d.Root, StringComparison.OrdinalIgnoreCase)))
                .ThenBy(d => d.Root, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var refresh = Tr.T("Actualiser");
            if (drives.Count == 0)
            {
                var again = await dialogs.ChooseAsync(
                    Tr.T("Exporter vers un disque cadeau"),
                    Tr.T("Aucun disque USB n'est branché. Branchez le disque qui porte les films, puis cliquez sur « Actualiser »."),
                    refresh,
                    Tr.T("Annuler"));
                if (again != 0)
                {
                    return;
                }

                continue;
            }

            var choice = await dialogs.ChooseAsync(
                Tr.T("Exporter vers un disque cadeau"),
                Tr.T("Choisissez le disque USB qui porte déjà les films de ce catalogue. Cinedex y ajoute Cinedex.exe, le catalogue, VLC et Catalogue.html à la racine ; les films ne sont ni copiés ni modifiés."),
                [.. drives.Select(DriveLabel), refresh, Tr.T("Annuler")]);
            if (choice == drives.Count)
            {
                continue;
            }

            if (choice < 0 || choice > drives.Count)
            {
                return;
            }

            drive = drives[choice];
            if (drive.IsReady)
            {
                break;
            }

            await dialogs.InformAsync(
                Tr.T("Exporter vers un disque cadeau"),
                Tr.F("Le disque {0} n'est pas prêt ({1}). Ouvrez-le une fois dans l'Explorateur pour le réveiller, puis recommencez.", drive.Root, drive.NotReadyReason ?? string.Empty));
        }

        var name = drive.Name ?? catalogName() ?? AppPaths.DefaultCatalogName;
        GiftPlan plan;
        try
        {
            plan = await Task.Run(() => export.Plan(drive.Root, name));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await dialogs.InformAsync(Tr.T("Exporter vers un disque cadeau"), ex.Message);
            return;
        }

        if (plan.Problem is { } problem)
        {
            await dialogs.InformAsync(Tr.T("Exporter vers un disque cadeau"), problem);
            return;
        }

        if (!plan.HasRoom)
        {
            await dialogs.InformAsync(
                Tr.T("Exporter vers un disque cadeau"),
                Tr.F("Il manque de la place sur « {0} » : il faut {1}, et il reste {2} (unité d'allocation : {3}). Libérez de la place, puis recommencez.",
                    drive.Root, Size(plan.RequiredBytes), Size(plan.FreeBytes), Size(plan.ClusterBytes)));
            return;
        }

        var excluded = new List<long>();
        if (plan.OffDisk.Count > 0)
        {
            var list = string.Join("\n", plan.OffDisk.Take(12).Select(t => "• " + t.Title)) + (plan.OffDisk.Count > 12 ? "\n" + Tr.F("… et {0} autre(s)", plan.OffDisk.Count - 12) : string.Empty);
            var answer = await dialogs.ChooseAsync(
                Tr.T("Titres hors du disque"),
                Tr.F("{0} titre(s) ont un fichier ailleurs que sur « {1} » : le destinataire ne pourrait pas les lire.\n\n{2}", plan.OffDisk.Count, drive.Root, list),
                Tr.T("Les retirer du coffret"),
                Tr.T("Annuler"));
            if (answer != 0)
            {
                return;
            }

            excluded.AddRange(plan.OffDisk.Select(t => t.TitleId));
        }

        var incomplete = titles.Query(new TitleQuery(Filter: QuickFilter.NoMetadata)).Where(t => !excluded.Contains(t.Id)).Select(t => t.Title).ToList();
        var summary = Tr.F("Exporter {0} titre(s) vers « {1} » ({2}) ? Place utilisée : {3}.", plan.TitleCount, drive.Root, name, Size(plan.RequiredBytes));
        if (incomplete.Count > 0)
        {
            summary += "\n\n" + Tr.F("{0} fiche(s) sans infos (ni synopsis ni genre) : {1}", incomplete.Count, string.Join(", ", incomplete.Take(8)) + (incomplete.Count > 8 ? "…" : string.Empty));
        }

        if (!plan.HasPlayer)
        {
            summary += "\n\n" + Tr.T("VLC n'est pas fourni avec cette version de Cinedex : le coffret lira les films avec le lecteur vidéo de l'ordinateur.");
        }

        if (plan.Replaces)
        {
            summary += "\n\n" + Tr.T("Un coffret existe déjà sur ce disque : il est remplacé. Ce que le destinataire y a noté (vus, favoris, notes) serait perdu.");
        }

        summary += "\n\n" + Tr.T("Les prêts, l'historique de visionnage, vos notes, favoris, commentaires, prix et réglages ne sont pas copiés.");
        if (!await dialogs.ConfirmAsync(Tr.T("Exporter vers un disque cadeau"), summary))
        {
            return;
        }

        host.IsBusy = true;
        using var cancel = host.BeginCancellable();
        try
        {
            var progress = new StatusProgress<string>(m => host.Status = m);
            var result = await Task.Run(() => export.Export(plan, excluded, progress, cancel.Token));
            ActivityJournal.Current.Write($"Coffret exporté vers {result.TargetRoot} : {result.Titles} titre(s), {result.Files} fichier(s), {result.Images} image(s)");
            host.Status = Tr.F("Coffret prêt sur {0} : {1} titre(s).", result.TargetRoot, result.Titles);
            await dialogs.InformAsync(
                Tr.T("Coffret prêt"),
                Tr.F("Le coffret « {0} » est prêt sur {1} : {2} titre(s), {3} fichier(s) vidéo.\n\nPour l'essayer, lancez Cinedex.exe à la racine du disque (ou ouvrez Catalogue.html). Lisez LISEZ-MOI.txt avant de l'offrir.", name, result.TargetRoot, result.Titles, result.Files));
        }
        catch (OperationCanceledException)
        {
            ActivityJournal.Current.Write("Export du coffret interrompu");
            host.Status = Tr.T("Export interrompu : le disque est resté tel qu'il était.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            ActivityJournal.Current.Write($"Export du coffret impossible : {ex.Message}");
            await dialogs.InformAsync(Tr.T("Exporter vers un disque cadeau"), Tr.F("L'export n'a pas pu se terminer : {0}\n\nVos films ne sont pas touchés ; relancez l'export une fois le problème réglé.", ex.Message));
        }
        finally
        {
            host.EndCancellable();
            host.IsBusy = false;
        }
    }

    private static string DriveLabel(GiftDriveCandidate drive) => drive.IsReady
        ? Tr.F("{0} {1} ({2} libres, {3})", drive.Root, drive.Name ?? Tr.T("(sans nom)"), Size(drive.FreeBytes), drive.Format ?? "?")
        : Tr.F("{0} ({1})", drive.Root, drive.NotReadyReason ?? Tr.T("pas prêt"));

    private static string Size(long bytes) => bytes >= 1L << 30
        ? Tr.F("{0:0.0} Go", bytes / (double)(1L << 30))
        : Tr.F("{0:0} Mo", Math.Max(1, bytes / (double)(1L << 20)));
}
