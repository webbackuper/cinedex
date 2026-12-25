using Avalonia.Controls;
using Avalonia.VisualTree;
using Cinedex.App.Security;
using Cinedex.App.ViewModels;
using Cinedex.App.Views;
using Cinedex.Data;
using Cinedex.Metadata.Jellyfin;

namespace Cinedex.UiTests;

/// <summary>Fenêtre de synchronisation Jellyfin : désactivée à l'ouverture, avertissement HTTP visible, aucun appel réseau.</summary>
public sealed class JellyfinSyncUiTests(UiSession ui)
{
    [Fact]
    public Task The_window_opens_disabled_and_warns_about_an_http_address() => ui.Run(() =>
    {
        using var catalog = new UiCatalog(0);
        using var http = new HttpClient(new NoNetwork());
        var vm = new JellyfinSyncViewModel(new SettingsStore(catalog.Database), new EmptyVault(), new ViewingImportRepository(catalog.Database), server => new JellyfinClient(http, server, () => null));
        var window = new JellyfinSyncWindow { DataContext = vm };
        window.Show();
        UiCatalog.Pump(100);

        Assert.False(vm.IsEnabled);
        var settingsCard = window.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("card"));
        Assert.False(settingsCard.IsEffectivelyEnabled);

        vm.IsEnabled = true;
        vm.Address = "http://192.168.1.10:8096";
        UiCatalog.Pump(50);
        Assert.True(settingsCard.IsEffectivelyEnabled);
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == vm.AddressWarning);
        Assert.False(vm.PreviewCommand.CanExecute(null)); // ni clé ni compte
        window.Close();
    });

    private sealed class EmptyVault : ISecretStore
    {
        public string? Read(string name) => null;

        public void Write(string name, string secret)
        {
        }

        public void Delete(string name)
        {
        }
    }

    private sealed class NoNetwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Aucun appel réseau attendu.");
    }
}
