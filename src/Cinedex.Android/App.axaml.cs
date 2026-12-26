using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Cinedex.Android.ViewModels;
using Cinedex.Android.Views;
using Cinedex.Core.Localization;
using Cinedex.Data;

namespace Cinedex.Android;

public sealed class App : Avalonia.Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // Langue du téléphone, si Cinedex la connaît (sinon français).
        Tr.Use(Tr.SystemDefault());
        if (ApplicationLifetime is ISingleViewApplicationLifetime single)
        {
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cinedex");
            // Actualisation par le réseau local : sockets gérées par .NET, sans redirection ni cookie automatique ;
            // le client lui-même refuse toute adresse hors du réseau local.
            var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(10) })
            {
                Timeout = Timeout.InfiniteTimeSpan,
            };
            var refresh = new Refresh.CatalogRefresh(http, Path.Combine(root, "refresh"));
            single.MainView = new MainView { DataContext = new CatalogViewModel(new PortableCatalog(root), refresh) };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
