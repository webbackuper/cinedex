using Cinedex.App.ViewModels;

namespace Cinedex.Tests;

/// <summary>Coordinateur commun des opérations longues (ARC-01, étape 4).</summary>
public sealed class LongOperationTests
{
    private sealed class Host : IOperationHost
    {
        public bool IsBusy { get; set; }

        public string Status { get; set; } = string.Empty;

        public CancellationTokenSource? Open { get; private set; }

        public int Ended { get; private set; }

        public CancellationTokenSource BeginCancellable() => Open = new CancellationTokenSource();

        public void EndCancellable() => Ended++;

        public IProgress<string> TrackedProgress(int total) => new Progress<string>(m => Status = m);
    }

    [Fact]
    public async Task The_busy_bar_and_the_stop_button_last_exactly_as_long_as_the_work()
    {
        var host = new Host();
        var seen = false;

        await LongOperation.RunAsync(host, "En cours", _ =>
        {
            seen = host.IsBusy && host.Status == "En cours" && host.Open is not null && host.Ended == 0;
            host.Status = "Fini";
            return Task.CompletedTask;
        });

        Assert.True(seen);
        Assert.False(host.IsBusy);
        Assert.Equal(1, host.Ended);
        Assert.Equal("Fini", host.Status);
    }

    [Fact]
    public async Task Stopping_ends_on_interrupted_and_an_error_still_releases_the_bar()
    {
        var host = new Host();
        await LongOperation.RunAsync(host, null, async token =>
        {
            await host.Open!.CancelAsync();
            token.ThrowIfCancellationRequested();
        });
        Assert.Equal("Interrompu.", host.Status);
        Assert.False(host.IsBusy);

        await Assert.ThrowsAsync<IOException>(() => LongOperation.RunAsync(host, null, _ => throw new IOException("disque")));
        Assert.False(host.IsBusy);
        Assert.Equal(2, host.Ended);

        // Un abandon que l'utilisateur n'a pas demandé (délai dépassé ailleurs) n'est pas maquillé en interruption.
        await Assert.ThrowsAsync<OperationCanceledException>(() => LongOperation.RunAsync(host, null, _ => throw new OperationCanceledException()));
        Assert.False(host.IsBusy);
    }
}
