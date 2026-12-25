using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Cinedex.App.Security;
using Cinedex.App.Services;
using Cinedex.App.ViewModels;
using Cinedex.App.Views;
using Cinedex.Core;
using Cinedex.Data;
using Microsoft.Extensions.DependencyInjection;

namespace Cinedex.App;

/// <summary>
/// Outil de développement : capture d'une fenêtre en PNG (vérification des traductions, de la mise en page), puis
/// sortie. Rien ne se passe sans la variable d'environnement CINEDEX_SNAPSHOT, qui donne le fichier à écrire.
/// Variantes : CINEDEX_SNAPSHOT_HELP, _RENAME=&lt;nom&gt;, _SCREENSAVER, _COLLECTIONS[=sync], _STATS[=&lt;onglet&gt;] et
/// _DELAY=&lt;ms&gt; (attente avant la capture, 2 500 ms par défaut).
/// </summary>
internal static class DevSnapshot
{
    public static void AttachIfRequested(
        IClassicDesktopStyleApplicationLifetime desktop, MainWindow window, AppPaths paths, Func<IServiceProvider?> services, Action<string> renameOpenCatalog)
    {
        if (Environment.GetEnvironmentVariable("CINEDEX_SNAPSHOT") is not { Length: > 0 } snapshot)
        {
            return;
        }

        window.Opened += async (_, _) =>
        {
            Window target = window;
            if (Environment.GetEnvironmentVariable("CINEDEX_SNAPSHOT_HELP") is { Length: > 0 })
            {
                target = new HelpWindow { DataContext = new HelpViewModel(HelpDocument.Load(Cinedex.Core.Localization.Tr.Current.Code)) };
                target.Show(window);
            }

            // Renommage du catalogue ouvert (fermeture, renommage, réouverture) avant la capture.
            if (Environment.GetEnvironmentVariable("CINEDEX_SNAPSHOT_RENAME") is { Length: > 0 } renameTo)
            {
                // Les vérifications du démarrage d'abord : pendant une opération, le renommage est refusé.
                for (var waited = 0; waited < 30_000 && window.DataContext is MainWindowViewModel { IsBusy: true } or MainWindowViewModel { IsBackupRunning: true }; waited += 200)
                {
                    await Task.Delay(200);
                }

                renameOpenCatalog(renameTo);
            }

            target = OpenOther(window, paths, services()) ?? target;

            await Task.Delay(int.TryParse(Environment.GetEnvironmentVariable("CINEDEX_SNAPSHOT_DELAY"), out var delay) ? delay : 2500);
            var size = new Avalonia.PixelSize((int)target.Bounds.Width, (int)target.Bounds.Height);
            using (var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(size))
            {
                bitmap.Render(target);
                using var file = File.Create(snapshot);
                bitmap.Save(file, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            }

            // Plus tard, pas ici : Opened peut arriver pendant le démarrage de la boucle d'Avalonia (StartCore), et un
            // arrêt demandé à ce moment-là se terminait sur une NullReferenceException fatale (avec un délai de 0 ms).
            Dispatcher.UIThread.Post(() => desktop.Shutdown(), DispatcherPriority.Background);
        };
    }

    /// <summary>Ouvre la fenêtre à capturer (diaporama, collections, réglages), s'il y en a une de demandée.</summary>
    private static Window? OpenOther(MainWindow window, AppPaths paths, IServiceProvider? services)
    {
        Window? target = null;
        if (Environment.GetEnvironmentVariable("CINEDEX_SNAPSHOT_SCREENSAVER") is { Length: > 0 } &&
            window.DataContext is MainWindowViewModel main && main.CreateScreenSaver() is { } slideshow)
        {
            target = new ScreenSaverWindow { DataContext = slideshow };
            target.Show(window);
        }

        if (Environment.GetEnvironmentVariable("CINEDEX_SNAPSHOT_COLLECTIONS") is { Length: > 0 } && services?.GetRequiredService<CollectionService>() is { } collectionService)
        {
            var collections = new CollectionsViewModel(collectionService);
            target = new CollectionsWindow { DataContext = collections };
            target.Show(window);
            if (Environment.GetEnvironmentVariable("CINEDEX_SNAPSHOT_COLLECTIONS") == "sync")
            {
                collections.SyncCommand.Execute(null);
            }
        }

        if (Environment.GetEnvironmentVariable("CINEDEX_SNAPSHOT_STATS") is { Length: > 0 } && services is not null)
        {
            var settings = new SettingsWindow
            {
                DataContext = new SettingsViewModel(
                    services.GetRequiredService<ISecretStore>(), services.GetRequiredService<SettingsStore>(), paths.DataRoot,
                    services.GetRequiredService<StatisticsRepository>().Compute())
                {
                    Maintenance = new MaintenanceViewModel(
                        services.GetRequiredService<MaintenanceRepository>(), new CatalogManager(paths), "catalogue",
                        paths.BackupsDirectory, services.GetRequiredService<ImageStore>().ImagesDirectory),
                    Export = new ExportViewModel(services.GetRequiredService<ExportRepository>(), services.GetRequiredService<SettingsStore>()),
                    Backups = new BackupsViewModel(services.GetRequiredService<BackupService>()),
                },
            };

            // CINEDEX_SNAPSHOT_STATS=<n> : onglet de rang n plutôt que les statistiques.
            settings.Opened += (_, _) =>
            {
                if (int.TryParse(Environment.GetEnvironmentVariable("CINEDEX_SNAPSHOT_STATS"), out var tab))
                {
                    settings.ShowTab(tab);
                }
                else
                {
                    settings.ShowStatistics();
                }
            };
            target = settings;
            target.Show(window);
        }

        return target;
    }
}
