using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Cinedex.App.Security;
using Cinedex.App.Services;
using Cinedex.App.ViewModels;
using Cinedex.App.Views;
using Cinedex.Core;
using Cinedex.Data;
using Cinedex.Metadata.Tmdb;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using Cinedex.Core.Localization;

namespace Cinedex.App;

public sealed class App : Application
{
    private ServiceProvider? _services;
    private Serilog.Core.Logger? _serilog;
    private AppPaths? _paths;
    private MainWindow? _window;
    private readonly UpdateService _updates = new();
    private WebShowcaseService? _webShowcase;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        AccessibleNames.Install();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _paths = AppPaths.Resolve();
            _paths.EnsureCreated();
            if (_paths.IsGift)
            {
                // Coffret : les chemins des films sont relatifs à la racine du disque, où se trouve l'exécutable.
                Cinedex.Data.MediaPaths.RelativeBase = AppContext.BaseDirectory;
            }

            _serilog = CreateLogger(_paths);
            GuardUiThread(_serilog, () => _window);
            Services.Appearance.Apply(Services.Appearance.Load(_paths.DataRoot));
            Services.Appearance.ApplyStyle(Services.Appearance.LoadStyle(_paths.DataRoot));
            ProxySettings.Current = ProxySettings.Load(_paths.DataRoot);
            Cinedex.Core.Localization.Tr.Use(LanguagePreference.Load(_paths.DataRoot));
            UiTranslator.Install(this);
            ActivityJournal.Configure(_paths.DataRoot, _paths.LogsDirectory)
                .Write($"Cinedex {typeof(App).Assembly.GetName().Version?.ToString(3)} démarré (langue {Cinedex.Core.Localization.Tr.Current.Code})");
            _window = new MainWindow();
            _window.ApplyStartupPlacement(_paths.DataRoot);
            OpenCatalog(new CatalogManager(_paths).Current);
            desktop.MainWindow = _window;
            if (Environment.GetEnvironmentVariable("CINEDEX_SNAPSHOT") is { Length: > 0 } snapshot)
            {
                // Outil de développement : capture de la fenêtre principale (vérification des traductions), puis sortie.
                _window.Opened += async (_, _) =>
                {
                    // CINEDEX_SNAPSHOT_HELP : capture de la fenêtre d'aide à la place.
                    Avalonia.Controls.Window target = _window;
                    if (Environment.GetEnvironmentVariable("CINEDEX_SNAPSHOT_HELP") is { Length: > 0 })
                    {
                        target = new HelpWindow { DataContext = new HelpViewModel(HelpDocument.Load(Cinedex.Core.Localization.Tr.Current.Code)) };
                        target.Show(_window);
                    }

                    // CINEDEX_SNAPSHOT_RENAME=<nom> : renomme le catalogue ouvert (fermeture, renommage, réouverture) avant la capture.
                    if (Environment.GetEnvironmentVariable("CINEDEX_SNAPSHOT_RENAME") is { Length: > 0 } renameTo)
                    {
                        // Les vérifications du démarrage d'abord : pendant une opération, le renommage est refusé.
                        for (var waited = 0; waited < 30_000 && _window.DataContext is MainWindowViewModel { IsBusy: true } or MainWindowViewModel { IsBackupRunning: true }; waited += 200)
                        {
                            await Task.Delay(200);
                        }

                        RenameOpenCatalog(renameTo);
                    }

                    // CINEDEX_SNAPSHOT_SCREENSAVER : capture du diaporama des affiches.
                    if (Environment.GetEnvironmentVariable("CINEDEX_SNAPSHOT_SCREENSAVER") is { Length: > 0 } &&
                        _window.DataContext is MainWindowViewModel main && main.CreateScreenSaver() is { } slideshow)
                    {
                        target = new ScreenSaverWindow { DataContext = slideshow };
                        target.Show(_window);
                    }

                    // CINEDEX_SNAPSHOT_COLLECTIONS : capture de la fenêtre des collections.
                    if (Environment.GetEnvironmentVariable("CINEDEX_SNAPSHOT_COLLECTIONS") is { Length: > 0 } && _services?.GetRequiredService<CollectionService>() is { } collectionService)
                    {
                        var collections = new CollectionsViewModel(collectionService);
                        target = new CollectionsWindow { DataContext = collections };
                        target.Show(_window);
                        if (Environment.GetEnvironmentVariable("CINEDEX_SNAPSHOT_COLLECTIONS") == "sync")
                        {
                            collections.SyncCommand.Execute(null);
                        }
                    }

                    if (Environment.GetEnvironmentVariable("CINEDEX_SNAPSHOT_STATS") is { Length: > 0 } && _services is { } services)
                    {
                        var settings = new SettingsWindow
                        {
                            DataContext = new SettingsViewModel(
                                services.GetRequiredService<ISecretStore>(), services.GetRequiredService<SettingsStore>(), _paths.DataRoot,
                                services.GetRequiredService<StatisticsRepository>().Compute())
                            {
                                Maintenance = new MaintenanceViewModel(
                                    services.GetRequiredService<MaintenanceRepository>(), new CatalogManager(_paths), "catalogue",
                                    _paths.BackupsDirectory, services.GetRequiredService<ImageStore>().ImagesDirectory),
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
                        target.Show(_window);
                    }

                    // CINEDEX_SNAPSHOT_DELAY : attente avant la capture, en millisecondes (téléchargements TMDb).
                    await Task.Delay(int.TryParse(Environment.GetEnvironmentVariable("CINEDEX_SNAPSHOT_DELAY"), out var delay) ? delay : 2500);
                    var size = new Avalonia.PixelSize((int)target.Bounds.Width, (int)target.Bounds.Height);
                    using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(size);
                    bitmap.Render(target);
                    using (var file = File.Create(snapshot))
                    {
                        bitmap.Save(file, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
                    }
                    desktop.Shutdown();
                };
            }
            desktop.Exit += (_, _) => ActivityJournal.Current.Write("Cinedex fermé");
            desktop.ShutdownRequested += (_, _) =>
            {
                StopWebShowcase();
                _services?.Dispose();
                _serilog.Dispose();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Renomme le catalogue ouvert. Rien ne doit plus tenir ses fichiers : une opération en cours le refuse,
    /// l'affichage web est arrêté, les services et le pool SQLite sont libérés. Le dossier est alors renommé
    /// (voir <see cref="CatalogRenamer"/>), puis le catalogue est rouvert sous son nouveau nom, ou sous l'ancien
    /// en cas d'échec, avec la cause à l'écran. L'affichage web qui tournait est relancé.
    /// </summary>
    private void RenameOpenCatalog(string newName)
    {
        var manager = new CatalogManager(_paths!);
        var current = manager.Current;
        if (IsOperationRunning())
        {
            ActivityJournal.Current.Write($"Renommage du catalogue « {current} » refusé : une opération est en cours");
            ShowMessage(Tr.T("Renommer le catalogue"), Tr.T("Une opération est en cours sur ce catalogue. Attendez qu'elle se termine, puis renommez-le."));
            return;
        }

        if (manager.RenameProblem(current, newName) is { } problem)
        {
            ActivityJournal.Current.Write($"Renommage du catalogue « {current} » refusé : {problem}");
            ShowMessage(Tr.T("Renommer le catalogue"), problem);
            return;
        }

        var webWasRunning = _webShowcase?.IsRunning == true;
        StopWebShowcase();
        _services?.Dispose();
        _services = null;
        SqliteConnection.ClearAllPools();
        var outcome = new CatalogRenameOutcome(false, current, string.Empty);
        try
        {
            outcome = new CatalogRenamer(manager).Rename(current, newName);
        }
        finally
        {
            OpenCatalog(outcome.Name);
        }

        if (webWasRunning && _webShowcase is { } showcase)
        {
            _ = showcase.StartAsync();
        }

        if (!outcome.Done)
        {
            ShowMessage(Tr.T("Renommer le catalogue"), outcome.Message);
        }
        else if (_window?.DataContext is MainWindowViewModel main)
        {
            main.Status = outcome.Message;
        }
    }

    /// <summary>Une opération longue tourne-t-elle sur le catalogue ouvert (fil de travail, sauvegarde) ?</summary>
    private bool IsOperationRunning() =>
        _window?.DataContext is MainWindowViewModel { IsBusy: true } or MainWindowViewModel { IsBackupRunning: true };

    private void ShowMessage(string title, string message)
    {
        if (_window is { } window)
        {
            _ = MessageWindow.ShowAsync(window, title, message, confirm: false);
        }
    }

    /// <summary>
    /// Restaure le catalogue ouvert depuis une sauvegarde. Comme pour le renommage, rien ne doit plus tenir la
    /// base : une opération en cours le refuse, l'affichage web est arrêté, les services et le pool SQLite sont
    /// libérés. La base est alors vérifiée puis remplacée (après une copie de sécurité, voir
    /// <see cref="BackupService.Restore"/>), et le catalogue rouvert. Un échec laisse la base en place et sa cause
    /// est montrée à l'écran ; l'affichage web qui tournait est relancé.
    /// </summary>
    private void RestoreOpenCatalog(string dumpPath)
    {
        var current = new CatalogManager(_paths!).Current;
        if (IsOperationRunning())
        {
            ActivityJournal.Current.Write($"Restauration de « {current} » refusée : une opération est en cours");
            ShowMessage(Tr.T("Restaurer une sauvegarde"), Tr.T("Une opération est en cours sur ce catalogue. Attendez qu'elle se termine, puis restaurez la sauvegarde."));
            return;
        }

        var webWasRunning = _webShowcase?.IsRunning == true;
        StopWebShowcase();
        _services?.Dispose();
        _services = null;
        SqliteConnection.ClearAllPools();
        string? failure = null;
        string? safety = null;
        try
        {
            safety = BackupService.Restore(dumpPath, _paths!.CatalogDatabasePath(current), _paths.CatalogImagesDirectory(current), _paths.BackupsDirectory);
            ActivityJournal.Current.Write($"Sauvegarde restaurée : {dumpPath} (copie de la base précédente : {safety ?? "aucune"})");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            failure = ex.Message;
            ActivityJournal.Current.Write($"Restauration impossible ({dumpPath}) : {ex.Message}");
        }
        finally
        {
            OpenCatalog(current);
        }

        if (webWasRunning && _webShowcase is { } showcase)
        {
            _ = showcase.StartAsync();
        }

        if (failure is not null)
        {
            ShowMessage(Tr.T("Restaurer une sauvegarde"), Tr.F("La sauvegarde n'a pas été restaurée : {0}", failure));
        }
        else if (_window?.DataContext is MainWindowViewModel main)
        {
            main.Status = safety is null
                ? Tr.F("Sauvegarde restaurée : {0}", Path.GetFileName(dumpPath))
                : Tr.F("Sauvegarde restaurée : {0}. La base précédente est gardée dans {1}.", Path.GetFileName(dumpPath), safety);
        }
    }

    /// <summary>Ouvre un catalogue : ferme le précédent, reconstruit les services sur la nouvelle base, recharge la fenêtre.</summary>
    private void OpenCatalog(string name)
    {
        // L'affichage web montre le catalogue ouvert : il s'arrête quand on en change.
        StopWebShowcase();
        var previous = _services;
        _services = ConfigureServices(_paths!, name, _serilog!, _window);
        previous?.Dispose();
        SqliteConnection.ClearAllPools();

        // Base créée au premier accès : on l'ouvre avant de la mémoriser comme catalogue courant (premier lancement).
        _services.GetRequiredService<CatalogDatabase>();
        new CatalogManager(_paths!).SetCurrent(name);
        ActivityJournal.Current.Catalog = name;
        ActivityJournal.Current.Write($"Catalogue ouvert : {name}");

        var services = _services;
        if (_paths!.IsGift)
        {
            OpenGift(services, name);
            return;
        }

        var catalogs = new CatalogsViewModel(new CatalogManager(_paths!), name, OpenCatalog, services.GetRequiredService<SettingsStore>(), RenameOpenCatalog, RestoreOpenCatalog)
        {
            IsOperationRunning = IsOperationRunning,
        };
        var main = new MainWindowViewModel(
            services.GetRequiredService<TitleRepository>(),
            services.GetRequiredService<AppPaths>(),
            _window!,
            services.GetRequiredService<MetadataService>(),
            services.GetRequiredService<ImageStore>(),
            () => new SettingsViewModel(
                services.GetRequiredService<ISecretStore>(),
                services.GetRequiredService<SettingsStore>(),
                _paths!.DataRoot,
                services.GetRequiredService<StatisticsRepository>().Compute())
            {
                Updates = _updates,
                Maintenance = new MaintenanceViewModel(
                    services.GetRequiredService<MaintenanceRepository>(),
                    new CatalogManager(_paths!),
                    name,
                    _paths!.BackupsDirectory,
                    services.GetRequiredService<ImageStore>().ImagesDirectory),
                Export = new ExportViewModel(services.GetRequiredService<ExportRepository>(), services.GetRequiredService<SettingsStore>()),
                Backups = new BackupsViewModel(services.GetRequiredService<BackupService>()),
            },
            services.GetRequiredService<MediaContext>(),
            catalogs,
            new CatalogExtras(
                services.GetRequiredService<RecommendationRepository>(),
                services.GetRequiredService<SuggestionRepository>(),
                services.GetRequiredService<HomeRepository>(),
                services.GetRequiredService<StatisticsRepository>(),
                services.GetRequiredService<ReferenceListService>(),
                services.GetRequiredService<MaintenanceRepository>(),
                services.GetRequiredService<FileRenameService>()))
        {
            GiftExport = new GiftExportService(
                services.GetRequiredService<TitleRepository>(),
                services.GetRequiredService<MediaFileRepository>(),
                services.GetRequiredService<CatalogDatabase>(),
                services.GetRequiredService<ImageStore>().ImagesDirectory,
                services.GetRequiredService<PeopleRepository>()),
            WebShowcase = _webShowcase = new WebShowcaseService(
                _paths!.CatalogDatabasePath(name),
                services.GetRequiredService<ImageStore>().ImagesDirectory,
                name,
                services.GetRequiredService<SettingsStore>(),
                services.GetRequiredService<ILoggerFactory>().CreateLogger("Cinedex.Web")),
        };
        main.Updates = _updates;
        main.Load();
        _ = main.CheckForUpdatesAtStartupAsync();
        _window!.DataContext = main;
        _window.Title = Tr.F("Cinedex · {0}", name);
    }

    /// <summary>
    /// Coffret : consultation et lecture. Ni TMDb, ni réglages, ni catalogues, ni maintenance, ni recherche de
    /// mise à jour ; le client HTTP lui-même refuse tout appel. Vu, favori et note restent possibles.
    /// </summary>
    private void OpenGift(ServiceProvider services, string name)
    {
        var main = new MainWindowViewModel(
            services.GetRequiredService<TitleRepository>(),
            services.GetRequiredService<AppPaths>(),
            _window!,
            metadata: null,
            services.GetRequiredService<ImageStore>(),
            settings: null,
            services.GetRequiredService<MediaContext>(),
            catalogs: null,
            new CatalogExtras(
                services.GetRequiredService<RecommendationRepository>(),
                services.GetRequiredService<SuggestionRepository>(),
                services.GetRequiredService<HomeRepository>(),
                services.GetRequiredService<StatisticsRepository>()));
        main.Load();
        _window!.DataContext = main;
        _window.Title = Tr.F("{0} · Cinedex", _paths!.GiftName ?? name);
        ActivityJournal.Current.Write($"Coffret ouvert : {_paths.GiftName}");
    }
    private void StopWebShowcase()
    {
        if (_webShowcase is { } showcase)
        {
            _webShowcase = null;
            // Hors du fil d'interface : l'arrêt de Kestrel attend ses connexions sans bloquer le répartiteur.
            Task.Run(showcase.StopAsync).GetAwaiter().GetResult();
        }
    }

    private static Serilog.Core.Logger CreateLogger(AppPaths paths)
    {
        var serilog = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(
                Path.Combine(paths.LogsDirectory, "cinedex-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                formatProvider: System.Globalization.CultureInfo.InvariantCulture)
            .CreateLogger();
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            serilog.Fatal(e.ExceptionObject as Exception, "Erreur non gérée");
            serilog.Dispose();
        };
        TaskScheduler.UnobservedTaskException += (_, e) => serilog.Error(e.Exception, "Erreur non observée dans une tâche");
        return serilog;
    }

    /// <summary>
    /// Filet du fil d'interface. Un gestionnaire d'événement <c>async void</c> qui lève une exception
    /// imprévue la remet au répartiteur, et sans ce filet l'application se ferme en emportant le travail en
    /// cours. Ici l'erreur est consignée, montrée, et l'application continue. Les erreurs attendues gardent
    /// leur traitement là où elles surviennent : ce filet n'est que pour ce que personne n'a prévu.
    /// </summary>
    internal static void GuardUiThread(Serilog.ILogger serilog, Func<Avalonia.Controls.Window?> owner)
    {
        Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            serilog.Error(e.Exception, "Erreur non gérée sur le fil d'interface");
            e.Handled = true;
            if (_reportingUiError)
            {
                // Une erreur pendant l'affichage de la précédente : on s'en tient au journal, sans boucle.
                return;
            }

            _reportingUiError = true;
            _ = ReportUiErrorAsync(owner(), e.Exception);
        };
    }

    private static bool _reportingUiError;

    private static async Task ReportUiErrorAsync(Avalonia.Controls.Window? owner, Exception exception)
    {
        try
        {
            if (owner is not null)
            {
                await MessageWindow.ShowAsync(
                    owner,
                    "Erreur inattendue",
                    Tr.F("Une erreur inattendue s'est produite, et Cinedex continue.\n\n{0}\n\nLe détail est dans le journal.", exception.Message),
                    confirm: false);
            }
        }
        finally
        {
            _reportingUiError = false;
        }
    }

    internal static ServiceProvider ConfigureServices(AppPaths paths, string catalog, Serilog.ILogger serilog, IApiLimitPrompt? prompt = null)
    {
        paths.EnsureCreated();
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddSerilog(serilog, dispose: false));
        services.AddSingleton(paths);
        services.AddSingleton(_ => new ApiGate(prompt));
        services.AddSingleton(sp =>
        {
            var database = new CatalogDatabase(paths.CatalogDatabasePath(catalog), sp.GetRequiredService<ILogger<CatalogDatabase>>());
            database.Initialize(paths.BackupsDirectory);
            return database;
        });
        services.AddSingleton<TitleRepository>();
        services.AddSingleton<SettingsStore>();
        services.AddSingleton<MetadataRepository>();
        services.AddSingleton(sp => new ImageStore(sp.GetRequiredService<CatalogDatabase>(), paths.CatalogImagesDirectory(catalog)));
        services.AddSingleton(SecretStore.ForCurrentPlatform());
        // Un seul client HTTP (TMDb, OMDb, notes IMDb, images) ; son proxy suit Réglages > Réseau sans redémarrer.
        // Un coffret n'appelle jamais le réseau : toute requête échoue comme une absence de connexion.
        services.AddSingleton(_ => paths.IsGift
            ? new HttpClient(new OfflineHandler())
            : TmdbClient.CreateHttpClient(new SwitchableProxy(() => ProxySettings.Current)));
        services.AddSingleton(sp =>
        {
            var secrets = sp.GetRequiredService<ISecretStore>();
            var settings = sp.GetRequiredService<SettingsStore>();
            // Le jeton est relu à chaque appel : un changement dans les réglages s'applique sans redémarrer.
            return new TmdbClient(
                sp.GetRequiredService<HttpClient>(),
                _ => ValueTask.FromResult(secrets.Read(SecretStore.TmdbToken)),
                new TmdbOptions
                {
                    Language = settings.Get(SettingsViewModel.LanguageKey) ?? "fr-FR",
                    CertificationCountry = settings.Get(SettingsViewModel.CountryKey) ?? "FR",
                },
                sp.GetRequiredService<ILogger<TmdbClient>>());
        });
        services.AddSingleton(sp =>
        {
            var secrets = sp.GetRequiredService<ISecretStore>();
            return new Cinedex.Metadata.Ratings.OmdbClient(
                sp.GetRequiredService<HttpClient>(),
                _ => ValueTask.FromResult(secrets.Read(SecretStore.OmdbKey)));
        });
        services.AddSingleton(sp => new Cinedex.Metadata.Ratings.ImdbRatingsDataset(sp.GetRequiredService<HttpClient>(), paths.CacheDirectory));
        services.AddSingleton<RatingsService>();
        services.AddSingleton<PeopleRepository>();
        services.AddSingleton<PeopleService>();
        services.AddSingleton<MatchReviewRepository>();
        services.AddSingleton<StatisticsRepository>();
        services.AddSingleton<MaintenanceRepository>();
        services.AddSingleton<RecommendationRepository>();
        services.AddSingleton<SuggestionRepository>();
        services.AddSingleton<HomeRepository>();
        services.AddSingleton<ReferenceListRepository>();
        services.AddSingleton(sp => new Cinedex.Metadata.Ratings.ImdbTopChart(sp.GetRequiredService<HttpClient>(), paths.CacheDirectory));
        services.AddSingleton<ReferenceListService>();
        services.AddSingleton<FileRenameService>();
        services.AddSingleton<ExportRepository>();
        services.AddSingleton(sp => new BackupService(
            sp.GetRequiredService<MaintenanceRepository>(),
            sp.GetRequiredService<SettingsStore>(),
            catalog,
            paths.DataRoot,
            paths.BackupsDirectory,
            sp.GetRequiredService<ImageStore>().ImagesDirectory));
        services.AddSingleton<CollectionRepository>();
        services.AddSingleton<CollectionService>();
        services.AddSingleton<MetadataService>();
        services.AddSingleton<MediaFileRepository>();
        services.AddSingleton<SeriesRepository>();
        services.AddSingleton<NfoService>();
        services.AddSingleton(sp => new LibraryImportService(
            sp.GetRequiredService<TitleRepository>(),
            sp.GetRequiredService<MediaFileRepository>(),
            sp.GetRequiredService<ImageStore>(),
            sp.GetRequiredService<MetadataService>(),
            // Relu à chaque import : un chemin MediaInfo ou ffprobe changé dans les réglages s'applique sans redémarrer.
            () => new Cinedex.Media.MediaProbe(
                sp.GetRequiredService<SettingsStore>().Get(MediaContext.FfprobeKey),
                sp.GetRequiredService<SettingsStore>().Get(MediaContext.MediaInfoKey)),
            sp.GetRequiredService<ILogger<LibraryImportService>>(),
            sp.GetRequiredService<SeriesRepository>(),
            sp.GetRequiredService<NfoService>(),
            sp.GetRequiredService<ApiGate>()));
        services.AddSingleton(sp => new MediaContext(
            sp.GetRequiredService<MediaFileRepository>(),
            sp.GetRequiredService<LibraryImportService>(),
            sp.GetRequiredService<SettingsStore>(),
            sp.GetRequiredService<NfoService>(),
            sp.GetRequiredService<RatingsService>(),
            sp.GetRequiredService<SeriesRepository>(),
            sp.GetRequiredService<PeopleService>(),
            sp.GetRequiredService<ApiGate>(),
            sp.GetRequiredService<BackupService>(),
            sp.GetRequiredService<ExportRepository>()));
        return services.BuildServiceProvider();
    }
}
