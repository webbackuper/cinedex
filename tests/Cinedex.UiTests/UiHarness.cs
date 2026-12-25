using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cinedex.App.ViewModels;
using Cinedex.App.Views;
using Cinedex.Core;
using Cinedex.App.Services;
using Cinedex.Core.Metadata;
using Cinedex.Core.Titles;
using Cinedex.Data;
using Cinedex.Media;
using Cinedex.Metadata.Tmdb;
using Cinedex.Tests;
using Microsoft.Extensions.Logging.Abstractions;

[assembly: AssemblyFixture(typeof(Cinedex.UiTests.UiSession))]

namespace Cinedex.UiTests;

/// <summary>
/// Application Cinedex réelle (styles, thèmes, fenêtres) sur la plate-forme Avalonia sans affichage, avec le moteur
/// de rendu Skia : les fenêtres sont mesurées, disposées et dessinées comme à l'écran, et pilotées au clavier et à
/// la souris comme par un utilisateur.
/// </summary>
public static class UiTestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<Cinedex.App.App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .WithInterFont();
}

/// <summary>Une seule session Avalonia pour tous les tests d'interface (le fil de l'interface est unique).</summary>
public sealed class UiSession : IDisposable
{
    public HeadlessUnitTestSession Session { get; } = HeadlessUnitTestSession.StartNew(typeof(UiTestApp));

    public Task Run(Action action) => Session.Dispatch(action, TestContext.Current.CancellationToken);

    /// <summary>Test qui attend le temps réel (minuteries de l'interface, comme la recherche à la frappe).</summary>
    /// <remarks>
    /// Avalonia.Headless n'a pas de Dispatch(Func&lt;Task&gt;) : passé tel quel, le test se liait à Dispatch&lt;T&gt;(Func&lt;T&gt;)
    /// avec T = Task et finissait, réussi, à son premier await, sans exécuter la suite. Le Task&lt;bool&gt; choisit la
    /// surcharge qui attend la fin du test.
    /// </remarks>
    public Task RunAsync(Func<Task> action) => Session.Dispatch(
        async () =>
        {
            await action();
            return true;
        },
        TestContext.Current.CancellationToken);

    /// <summary>
    /// La session n'est pas arrêtée explicitement : son arrêt attend la fin du fil de l'interface, qui garde des
    /// minuteries de la fenêtre principale ; la fin du processus de test la libère.
    /// </summary>
    public void Dispose()
    {
    }
}

/// <summary>Un catalogue de test ouvert dans une vraie fenêtre principale.</summary>
internal sealed class UiCatalog : IDisposable
{
    private readonly TempDirectory _temp = new();

    /// <param name="people">Ajoute des films avec distribution et réalisateurs (galerie des personnes).</param>
    /// <param name="undo">Branche le journal d'annulation des opérations en masse (Ctrl+Z).</param>
    public UiCatalog(int titles, bool people = false, bool undo = false)
    {
        var paths = new AppPaths(_temp.Path, isPortable: true);
        paths.EnsureCreated();
        Database = new CatalogDatabase(paths.CatalogDatabasePath("tests"));
        Database.Initialize(paths.BackupsDirectory);
        if (titles > 0)
        {
            CatalogSeeder.Seed(Database, titles);
        }

        // Affiches du catalogue généré : l'icône de Cinedex, sous les noms attendus par le générateur.
        var images = paths.CatalogImagesDirectory("tests");
        Directory.CreateDirectory(Path.Combine(images, "seed"));
        for (var i = 0; i < 6; i++)
        {
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Assets", "poster.png"), Path.Combine(images, "seed", $"{i}.jpg"), overwrite: true);
        }

        Titles = new TitleRepository(Database);
        Window = new MainWindow { Width = 1600, Height = 1000 };
        ViewModel = new MainWindowViewModel(
            Titles,
            paths,
            Window,
            images: new ImageStore(Database, images),
            media: people ? SeedPeople(images) : null,
            extras: new Cinedex.App.Services.CatalogExtras(Undo: undo ? new UndoJournal(Database) : null, Home: new HomeRepository(Database)));
        Window.DataContext = ViewModel;
        var watch = Stopwatch.StartNew();
        ViewModel.Load();
        Window.Show();
        Window.Activate();
        Pump();
        OpenedIn = watch.Elapsed;

        // La liste est lue en arrière-plan : les tests partent d'un catalogue affiché.
        Settle();
        ListedIn = watch.Elapsed;
    }

    public CatalogDatabase Database { get; }

    /// <summary>
    /// Attend que la liste affichée corresponde à la vue demandée. Un changement de filtre ou de tri relit la
    /// liste en arrière-plan : le test laisse tourner le répartiteur jusqu'à ce que le résultat soit installé.
    /// </summary>
    public void Settle()
    {
        var until = DateTime.UtcNow.AddSeconds(30);
        do
        {
            Pump(15);
        }
        while (!ViewModel.ViewRefresh.IsCompleted && DateTime.UtcNow < until);

        Assert.True(ViewModel.ViewRefresh.IsCompleted, "La relecture de la liste n'a pas abouti en 30 secondes.");
        Pump();
    }

    /// <summary>Douze films, chacun avec un réalisateur et six acteurs pris parmi quarante (TMDb injoignable).</summary>
    private MediaContext SeedPeople(string images)
    {
        var metadata = new MetadataRepository(Database);
        for (var film = 0; film < 12; film++)
        {
            var credits = new List<MetadataCredit> { new(CreditRole.Director, 9000 + (film % 5), $"Réalisateur {film % 5 + 1}", null, 0, null) };
            credits.AddRange(Enumerable.Range(0, 6).Select(i => new MetadataCredit(CreditRole.Actor, 100 + ((film * 3) + i) % 40, $"Acteur {((film * 3) + i) % 40 + 1}", "Rôle", i, null)));
            metadata.Create(new MetadataRecord { Kind = TitleKind.Movie, SourceId = 50_000 + film, Title = $"Film {film + 1}", Year = 1990 + film, Credits = credits }, ImportOptions.Default);
        }

        var store = new ImageStore(Database, images);
        var offline = new TmdbClient(new HttpClient(new OfflineHandler()), _ => ValueTask.FromResult<string?>(null));
        var people = new PeopleService(new PeopleRepository(Database), offline, store, NullLogger<PeopleService>.Instance);
        var files = new MediaFileRepository(Database);
        var import = new LibraryImportService(Titles, files, store, null, () => new MediaProbe("absent", "absent"), NullLogger<LibraryImportService>.Instance);
        return new MediaContext(files, import, new SettingsStore(Database), People: people);
    }

    private sealed class OfflineHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
    }

    public TitleRepository Titles { get; }

    public MainWindow Window { get; }

    public MainWindowViewModel ViewModel { get; }

    /// <summary>Temps entre le chargement du catalogue et la première image dessinée (fenêtre utilisable).</summary>
    public TimeSpan OpenedIn { get; }

    /// <summary>Temps entre le chargement du catalogue et la liste complète installée.</summary>
    public TimeSpan ListedIn { get; }

    public T Find<T>(Func<T, bool>? predicate = null)
        where T : Visual => Window.GetVisualDescendants().OfType<T>().First(c => predicate?.Invoke(c) ?? true);

    public IEnumerable<T> All<T>()
        where T : Visual => Window.GetVisualDescendants().OfType<T>();

    /// <summary>Laisse l'interface travailler : files d'attente, minuteries, mise en page et rendu.</summary>
    public static void Pump(int milliseconds = 0)
    {
        var until = DateTime.UtcNow.AddMilliseconds(milliseconds);
        do
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            if (milliseconds > 0)
            {
                Thread.Sleep(15);
            }
        }
        while (DateTime.UtcNow < until);

        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Attend en laissant tourner la boucle de l'interface : les minuteries (DispatcherTimer) se déclenchent.</summary>
    /// <summary>
    /// Met le focus clavier dans la liste des titres, comme Tab : sur une ligne. Depuis Avalonia 12, ListBox.Focus()
    /// ne prend pas le focus lui-même et la touche suivante partait ailleurs.
    /// </summary>
    public ListBox FocusTitleList()
    {
        var list = Find<ListBox>(l => l.Classes.Contains("titles"));
        var row = (list.SelectedIndex >= 0 ? list.ContainerFromIndex(list.SelectedIndex) : null)
            ?? list.GetRealizedContainers().FirstOrDefault()
            ?? throw new InvalidOperationException("Aucune ligne affichée.");
        Assert.True(row.Focus(), "La liste des titres ne prend pas le focus.");
        Pump();
        return list;
    }

    /// <summary>
    /// Fait tourner le répartiteur jusqu'à <paramref name="done"/> (30 s au plus) et renvoie le plus long passage :
    /// ce que la fenêtre aurait mis, au pire, à répondre pendant ce temps.
    /// </summary>
    public static TimeSpan LongestJobUntil(Func<bool> done)
    {
        var longest = TimeSpan.Zero;
        var until = DateTime.UtcNow.AddSeconds(30);
        var watch = new Stopwatch();
        while (!done() && DateTime.UtcNow < until)
        {
            watch.Restart();
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            if (watch.Elapsed > longest)
            {
                longest = watch.Elapsed;
            }

            Thread.Sleep(5);
        }

        Assert.True(done(), "L'opération n'a pas abouti en 30 secondes.");
        return longest;
    }

    public static async Task Wait(int milliseconds)
    {
        await Task.Delay(milliseconds, TestContext.Current.CancellationToken);
        Pump();
    }

    /// <summary>Capture de la fenêtre dans le dossier désigné par CINEDEX_UI_SHOTS (revue visuelle des tests).</summary>
    public static void Shot(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("CINEDEX_UI_SHOTS") is not { Length: > 0 } folder)
        {
            return;
        }

        Directory.CreateDirectory(folder);
        Pump();
        using var frame = window.CaptureRenderedFrame();
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        frame?.Save(file, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    /// <summary>Temps mesurés : fichier désigné par CINEDEX_PERF_LOG s'il est défini.</summary>
    /// <summary>
    /// Mesure de durée. Elle est toujours consignée ; elle n'échoue que si <c>CINEDEX_PERF_STRICT=1</c>, ce
    /// que fait l'intégration continue ordinaire. Ailleurs (poste chargé, chaîne de publication), une machine
    /// lente ne doit pas se faire passer pour une régression du code.
    /// </summary>
    public static void Budget(string label, TimeSpan elapsed, TimeSpan budget)
    {
        Report($"{label} : {elapsed.TotalMilliseconds:0} ms (budget {budget.TotalMilliseconds:0} ms)");
        if (Environment.GetEnvironmentVariable("CINEDEX_PERF_STRICT") == "1")
        {
            Assert.True(elapsed < budget, $"{label} : {elapsed.TotalMilliseconds:0} ms, budget {budget.TotalMilliseconds:0} ms");
        }
    }

    public static void Report(string line)
    {
        TestContext.Current.SendDiagnosticMessage(line);
        if (Environment.GetEnvironmentVariable("CINEDEX_PERF_LOG") is { Length: > 0 } log)
        {
            File.AppendAllText(log, line + Environment.NewLine);
        }
    }

    public void Dispose()
    {
        // Une relecture de la liste encore en route (Échap relance la vue) et les travaux en file sont menés à
        // leur fin ici, fenêtre ouverte puis fermée. Laissés à la remise à zéro du Dispatcher entre deux tests,
        // ils tournaient une fois l'application de test démontée : « Could not create glyphTypeface … Inter »,
        // par intermittence, et le test suivant en pâtissait.
        var until = DateTime.UtcNow.AddSeconds(10);
        do
        {
            Pump(15);
        }
        while (!ViewModel.ViewRefresh.IsCompleted && DateTime.UtcNow < until);

        // Fenêtre fermée puis vidée : une suite d'arrière-plan qui arrive plus tard (image chargée, notification
        // du modèle) ne touche plus aucun contrôle et ne demande plus de mise en page.
        Window.Close();
        Window.DataContext = null;
        Window.Content = null;
        Pump();
        _temp.Dispose();
    }
}
