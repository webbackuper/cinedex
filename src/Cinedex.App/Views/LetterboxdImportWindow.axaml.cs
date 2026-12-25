using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Cinedex.App.ViewModels;
using Cinedex.Core.Localization;

namespace Cinedex.App.Views;

public sealed partial class LetterboxdImportWindow : Window
{
    public LetterboxdImportWindow() => InitializeComponent();

    private LetterboxdImportViewModel? ViewModel => DataContext as LetterboxdImportViewModel;

    private async void OnPick(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Tr.T("Export Letterboxd"),
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType(Tr.T("Export Letterboxd (.zip, .csv)")) { Patterns = ["*.zip", "*.csv"] },
                FilePickerFileTypes.All,
            ],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path && ViewModel is { } vm)
        {
            await vm.LoadAsync(path);
        }
    }

    private async void OnCopyReport(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is { } vm && Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(vm.UnmatchedReport());
        }
    }

    private async void OnSaveReport(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Tr.T("Enregistrer le rapport"),
            SuggestedFileName = "letterboxd-non-rapproches.txt",
            DefaultExtension = "txt",
        });
        if (file is not null)
        {
            await using var stream = await file.OpenWriteAsync();
            await using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            await writer.WriteAsync(vm.UnmatchedReport());
        }
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close(ViewModel?.Changed == true);
}
