using Avalonia.Controls;
using Avalonia.VisualTree;
using Cinedex.App.ViewModels;
using Cinedex.App.Views;
using Cinedex.Data;
using Cinedex.Media;

namespace Cinedex.UiTests;

/// <summary>Fenêtre du contrôle d'intégrité : elle dit ce que le contrôle voit et ne voit pas, et ce qui manque sur le poste.</summary>
public sealed class IntegrityCheckUiTests(UiSession ui)
{
    [Fact]
    public Task The_window_says_what_mediainfo_cannot_see_and_greys_the_full_check_without_ffmpeg() => ui.Run(() =>
    {
        using var catalog = new UiCatalog(20);
        var missing = Path.Combine(Path.GetTempPath(), "cinedex-absent-" + Guid.NewGuid().ToString("N"));
        var checker = new IntegrityChecker(new MediaProbe(Path.Combine(missing, "ffprobe.exe"), Path.Combine(missing, "MediaInfo.exe")), Path.Combine(missing, "ffmpeg.exe"));
        var vm = new IntegrityCheckViewModel(new IntegrityRepository(catalog.Database, new MediaFileRepository(catalog.Database)), checker);
        var window = new IntegrityCheckWindow { DataContext = vm };
        window.Show();
        UiCatalog.Pump(100);

        var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Empty).ToList();
        Assert.Contains(texts, t => t.Contains("image abîmée au milieu", StringComparison.Ordinal));
        Assert.Contains(texts, t => t.Contains("Cinedex ne les fournit pas", StringComparison.Ordinal));
        Assert.Contains(texts, t => t.Contains("Ni MediaInfo ni ffprobe", StringComparison.Ordinal));

        var full = window.GetVisualDescendants().OfType<CheckBox>().Single(c => (c.Content as string)?.StartsWith("Contrôle complet", StringComparison.Ordinal) == true);
        Assert.False(full.IsEnabled);
        Assert.False(vm.StartCommand.CanExecute(null));
        window.Close();
    });
}
