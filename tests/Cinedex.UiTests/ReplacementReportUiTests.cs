using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Cinedex.App.ViewModels;
using Cinedex.App.Views;
using Cinedex.Data;

namespace Cinedex.UiTests;

/// <summary>Fenêtre « fichiers à remplacer » : la liste se dessine, triée par score, et les poids recalculent.</summary>
public sealed class ReplacementReportUiTests(UiSession ui)
{
    [Fact]
    public Task The_report_window_draws_its_rows_sorted_by_score_and_recomputes_on_a_weight_change() => ui.Run(() =>
    {
        using var catalog = new UiCatalog(2000);
        var watch = Stopwatch.StartNew();
        var vm = new ReplacementReportViewModel(new ReplacementRepository(catalog.Database), new SettingsStore(catalog.Database));
        var window = new ReplacementReportWindow { DataContext = vm };
        window.Show();
        UiCatalog.Pump(100);
        UiCatalog.Report($"Rapport « fichiers à remplacer » ouvert (2000 titres) : {watch.ElapsedMilliseconds} ms");

        Assert.NotEmpty(vm.Rows);
        Assert.Equal(vm.Rows.Select(r => r.Score).OrderDescending(), vm.Rows.Select(r => r.Score));
        var list = window.GetVisualDescendants().OfType<ListBox>().First();
        Assert.NotEmpty(list.GetRealizedContainers());

        var before = vm.Rows[0].Score;
        vm.NoSubtitles = 0;
        UiCatalog.Pump(50);
        Assert.True(vm.Rows.Count == 0 || vm.Rows[0].Score < before || before == 0);
        window.Close();
    });
}
