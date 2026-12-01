using System.Globalization;
using Avalonia.Controls;
using Cinedex.App.Services;
using Cinedex.App.ViewModels;
using Cinedex.App.Views;
using Cinedex.Data;

namespace Cinedex.UiTests;

/// <summary>La fenêtre de l'affichage web : activer, voir le QR code et le code, arrêter.</summary>
public sealed class WebShowcaseUiTests(UiSession ui)
{
    [Fact]
    public Task The_window_starts_the_web_view_shows_how_to_enter_and_stops_it() => ui.RunAsync(async () =>
    {
        using var catalog = new UiCatalog(40);
        var settings = new SettingsStore(catalog.Database);
        var images = Path.Combine(Path.GetDirectoryName(catalog.Database.DatabasePath)!, "images");
        var service = new WebShowcaseService(catalog.Database.DatabasePath, images, "tests", settings);
        var vm = new WebShowcaseViewModel(service)
        {
            HasFirewallRule = _ => true,
            AddFirewallRule = _ => throw new InvalidOperationException("Le pare-feu ne doit pas être touché en cet ordinateur seulement."),
        };
        Assert.False(vm.AllowLan);
        vm.PortText = (40000 + Environment.ProcessId % 20000).ToString(CultureInfo.InvariantCulture);
        var window = new WebShowcaseWindow { DataContext = vm };
        window.Show(catalog.Window);
        UiCatalog.Pump();

        await vm.StartCommand.ExecuteAsync(null);
        UiCatalog.Pump(100);
        try
        {
            Assert.True(service.IsRunning, vm.Message);
            Assert.True(vm.IsRunning);
            Assert.NotNull(vm.QrCode);
            Assert.Matches("^[0-9]{3} [0-9]{3}$", vm.Pin!);
            Assert.StartsWith("http://127.0.0.1:", vm.Address, StringComparison.Ordinal);
            Assert.Contains(window.GetLogicalDescendantsOfType<Image>(), i => i.Source == vm.QrCode);
            UiCatalog.Shot(window, "affichage-web");

            using var http = new HttpClient();
            using var page = await http.GetAsync(new Uri(service.Server!.LocalUrl + "api/home"), TestContext.Current.CancellationToken);
            Assert.Equal(System.Net.HttpStatusCode.Unauthorized, page.StatusCode);
        }
        finally
        {
            await vm.StopCommand.ExecuteAsync(null);
            window.Close();
        }

        Assert.False(service.IsRunning);
        Assert.Null(vm.QrCode);
    });
}

internal static class LogicalExtensions
{
    public static IEnumerable<T> GetLogicalDescendantsOfType<T>(this Avalonia.LogicalTree.ILogical root) =>
        Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(root).OfType<T>();
}
