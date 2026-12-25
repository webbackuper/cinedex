using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Cinedex.Android.ViewModels;
using Cinedex.Core.Localization;
using Cinedex.Core.Titles;

namespace Cinedex.Android.Views;

public sealed partial class MainView : UserControl
{
    public MainView() => InitializeComponent();

    private CatalogViewModel? ViewModel => DataContext as CatalogViewModel;

    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // Bouton Retour d'Android : ferme la fiche avant de quitter l'application.
        if (TopLevel.GetTopLevel(this) is { } top)
        {
            top.BackRequested += (_, args) =>
            {
                if (ViewModel is { HasDetail: true } vm)
                {
                    vm.BackCommand.Execute(null);
                    args.Handled = true;
                }
            };
        }
    }

    private void OnTitleChosen(object? sender, SelectionChangedEventArgs e)
    {
        if (TitleList.SelectedItem is TitleSummary title)
        {
            ViewModel?.OpenCommand.Execute(title);
            TitleList.SelectedItem = null;
        }
    }

    private async void OnRefresh(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is { } vm)
        {
            await vm.RefreshAsync();
        }
    }

    private async void OnConnect(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is { } vm)
        {
            await vm.ConnectAsync();
        }
    }

    /// <summary>Photo du QR code affiché par l'ordinateur : il porte l'adresse et l'accès.</summary>
    private async void OnScanQr(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm || MainActivity.Current is not { } activity)
        {
            return;
        }

        try
        {
            if (await Scanning.BarcodeScanner.TakePhotoAsync(activity))
            {
                var text = await Task.Run(() => Scanning.BarcodeScanner.ReadAndDelete(activity, Scanning.BarcodeDecoder.DecodeQr));
                await vm.ConnectWithLinkAsync(text);
            }
        }
        catch (global::Android.Content.ActivityNotFoundException)
        {
            vm.ShowScanError(Tr.T("Aucune application d'appareil photo sur ce téléphone : tapez les chiffres du code-barres dans la recherche."));
        }
    }

    /// <summary>Photo du code-barres par l'appareil photo du téléphone, lue ici puis effacée.</summary>
    private async void OnScan(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm || MainActivity.Current is not { } activity)
        {
            return;
        }

        try
        {
            if (!await Scanning.BarcodeScanner.TakePhotoAsync(activity))
            {
                return;
            }

            var code = await Task.Run(() => Scanning.BarcodeScanner.ReadAndDelete(activity));
            vm.ShowBarcode(code);
        }
        catch (global::Android.Content.ActivityNotFoundException)
        {
            vm.ShowScanError(Tr.T("Aucune application d'appareil photo sur ce téléphone : tapez les chiffres du code-barres dans la recherche."));
        }
    }

    private async void OnImport(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
        {
            return;
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Tr.T("Sauvegarde Cinedex (.zip)"),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(Tr.T("Sauvegarde Cinedex (.zip)")) { Patterns = ["*.zip"], MimeTypes = ["application/zip"] }],
        });
        if (files.Count == 0)
        {
            return;
        }

        // Copie locale d'abord : le flux du sélecteur Android ne permet pas toujours de se positionner dans l'archive.
        var local = Path.Combine(Path.GetTempPath(), "cinedex-import.zip");
        await using (var source = await files[0].OpenReadAsync())
        await using (var copy = File.Create(local))
        {
            await source.CopyToAsync(copy);
        }

        await using (var archive = File.OpenRead(local))
        {
            vm.Import(archive);
        }

        File.Delete(local);
    }
}
