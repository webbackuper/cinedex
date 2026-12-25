using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Cinedex.App.ViewModels;
using Cinedex.Core.Localization;

namespace Cinedex.App.Views;

public sealed partial class ReplacementReportWindow : Window
{
    public ReplacementReportWindow() => InitializeComponent();

    /// <summary>Double-clic sur un titre : la fenêtre se ferme et le titre s'affiche dans le catalogue.</summary>
    private void OnOpenScored(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ReplacementReportViewModel { Selected: { } row } vm)
        {
            vm.Choose(row.TitleId);
            Close(true);
        }
    }

    private void OnOpenUnread(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ReplacementReportViewModel { SelectedUnread: { } row } vm)
        {
            vm.Choose(row.TitleId);
            Close(true);
        }
    }

    private void OnResetWeights(object? sender, RoutedEventArgs e) => (DataContext as ReplacementReportViewModel)?.ResetWeights();

    private async void OnExport(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ReplacementReportViewModel vm)
        {
            return;
        }

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Tr.T("Exporter le rapport"),
            SuggestedFileName = ReplacementReportViewModel.ExportFileName,
            DefaultExtension = "csv",
            FileTypeChoices = [new FilePickerFileType(Tr.T("CSV (Excel, LibreOffice…)")) { Patterns = ["*.csv"] }],
        });
        if (file?.TryGetLocalPath() is not { Length: > 0 } path)
        {
            return;
        }

        try
        {
            vm.ExportTo(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            vm.Message = Tr.F("Export impossible : {0}", ex.Message);
        }
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close(false);
}
