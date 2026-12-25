using Cinedex.App.Services;
using Cinedex.App.ViewModels;
using Cinedex.Core;
using Cinedex.Core.Titles;
using Cinedex.Data;
using Cinedex.Media;
using Microsoft.Data.Sqlite;

namespace Cinedex.Tests;

/// <summary>
/// Gel du comportement de « Exporter vers un disque cadeau » vu de la fenêtre principale (ARC-01, étape 1) :
/// choix du disque, questions posées, ce qui est écrit ou non. Tout se passe dans un dossier temporaire
/// présenté comme un disque USB. Même groupe que GiftExportTests : la base des chemins relatifs est globale.
/// </summary>
[Collection(nameof(GiftExportTests))]
public sealed class GiftExportFlowTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly CatalogDatabase _db;
    private readonly TitleRepository _titles;
    private readonly MediaFileRepository _files;
    private readonly string _disk;
    private readonly string _exe;
    private readonly MainWindowViewModelTests.FakeDialogs _dialogs = new();

    public GiftExportFlowTests()
    {
        var source = Directory.CreateDirectory(Path.Combine(_temp.Path, "source")).FullName;
        _db = new CatalogDatabase(Path.Combine(source, "cinedex.db"));
        _db.Initialize(Path.Combine(source, "backups"));
        _titles = new TitleRepository(_db);
        _files = new MediaFileRepository(_db) { VolumeProvider = () => new Volumes([]) };
        _disk = Directory.CreateDirectory(Path.Combine(_temp.Path, "NOEL2026")).FullName;
        Film("Heat", 1995, Path.Combine(_disk, "Films", "Heat (1995).mkv"));
        Film("Casino", 1995, Path.Combine(_temp.Path, "PC", "Casino.mkv"));
        var bin = Directory.CreateDirectory(Path.Combine(_temp.Path, "bin")).FullName;
        _exe = Path.Combine(bin, "Cinedex.exe");
        File.WriteAllBytes(_exe, new byte[3000]);
    }

    public void Dispose()
    {
        MediaPaths.RelativeBase = null;
        SqliteConnection.ClearAllPools();
        _temp.Dispose();
    }

    private void Film(string title, int year, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[64]);
        _files.Attach(_titles.Add(new NewTitle(TitleKind.Movie, title, year)), path, 64);
    }

    private GiftDriveCandidate Usb(bool ready = true) =>
        new(_disk, "NOEL2026", "exFAT", 1L << 40, DriveType.Fixed, ready, IsSystem: false, IsUsb: true, ready ? null : "verrouillé");

    private MainWindowViewModel Vm(Func<IReadOnlyList<GiftDriveCandidate>> drives, long free = 1L << 40) =>
        new(_titles, new AppPaths(Path.Combine(_temp.Path, "app"), isPortable: false), _dialogs)
        {
            GiftExport = new GiftExportService(_titles, _files, _db, Path.Combine(_temp.Path, "source", "images"), new PeopleRepository(_db))
            {
                ExecutablePath = _exe,
                PlayerDirectory = Path.Combine(_temp.Path, "pas-de-vlc"),
                DiskInfo = _ => (free, 4096),
            },
            DriveScanner = drives,
        };

    private bool Exported => File.Exists(Path.Combine(_disk, "Cinedex.exe"));

    [Fact]
    public async Task Without_a_usb_drive_the_user_is_asked_to_plug_one_and_nothing_is_written()
    {
        var vm = Vm(() => [new GiftDriveCandidate(@"C:\", "Système", "NTFS", 1L << 40, DriveType.Fixed, true, IsSystem: true, IsUsb: false)]);
        _dialogs.Choices.Enqueue(1); // Annuler

        await vm.ExportGiftCommand.ExecuteAsync(null);

        Assert.Contains("Aucun disque USB", Assert.Single(_dialogs.Asked), StringComparison.Ordinal);
        Assert.False(Exported);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task A_drive_that_is_not_ready_is_explained_then_the_list_is_offered_again()
    {
        var vm = Vm(() => [Usb(ready: false)]);
        _dialogs.Choices.Enqueue(0); // le disque, pas prêt
        _dialogs.Choices.Enqueue(2); // Annuler

        await vm.ExportGiftCommand.ExecuteAsync(null);

        Assert.Equal(2, _dialogs.Asked.Count);
        Assert.Contains("pas prêt", Assert.Single(_dialogs.Informed), StringComparison.Ordinal);
        Assert.False(Exported);
    }

    [Fact]
    public async Task Titles_off_the_disk_are_offered_for_removal_then_the_export_is_confirmed_and_written()
    {
        var vm = Vm(() => [Usb()]);
        _dialogs.Choices.Enqueue(0); // le disque
        _dialogs.Choices.Enqueue(0); // retirer les titres hors du disque
        string? summary = null;
        _dialogs.Confirmed = m => summary = m;
        _dialogs.Answer = true;

        await vm.ExportGiftCommand.ExecuteAsync(null);

        Assert.Contains("Casino", _dialogs.Asked[1], StringComparison.Ordinal);
        Assert.NotNull(summary);
        Assert.Contains("Exporter 1 titre(s)", summary, StringComparison.Ordinal);
        Assert.Contains("VLC n'est pas fourni", summary, StringComparison.Ordinal);
        Assert.Contains("ne sont pas copiés", summary, StringComparison.Ordinal);
        Assert.True(Exported);
        Assert.StartsWith("Coffret prêt", vm.Status, StringComparison.Ordinal);
        Assert.Contains("est prêt sur", Assert.Single(_dialogs.Informed), StringComparison.Ordinal);
        Assert.False(vm.IsBusy);
        Assert.False(vm.CanCancelOperation);
    }

    [Fact]
    public async Task Refusing_a_question_writes_nothing()
    {
        var vm = Vm(() => [Usb()]);
        _dialogs.Choices.Enqueue(0);
        _dialogs.Choices.Enqueue(1); // garder les titres hors du disque : annule
        await vm.ExportGiftCommand.ExecuteAsync(null);
        Assert.False(Exported);
        Assert.Equal(0, _dialogs.Confirmations);

        _dialogs.Choices.Enqueue(0);
        _dialogs.Choices.Enqueue(0);
        _dialogs.Answer = false; // refuse le récapitulatif
        await vm.ExportGiftCommand.ExecuteAsync(null);
        Assert.False(Exported);
        Assert.Equal(1, _dialogs.Confirmations);
    }

    [Fact]
    public async Task Not_enough_room_is_reported_before_any_question_about_titles()
    {
        var vm = Vm(() => [Usb()], free: 4096);
        _dialogs.Choices.Enqueue(0);

        await vm.ExportGiftCommand.ExecuteAsync(null);

        Assert.Contains("Il manque de la place", Assert.Single(_dialogs.Informed), StringComparison.Ordinal);
        Assert.Single(_dialogs.Asked);
        Assert.False(Exported);
    }

    [Fact]
    public void Export_is_offered_outside_a_gift_only()
    {
        Assert.True(Vm(() => []).CanExportGift);
        Assert.False(new MainWindowViewModel(_titles, new AppPaths(_temp.Path, isPortable: false), _dialogs).CanExportGift);
    }
}
