using Cinedex.App.Services;

namespace Cinedex.Tests;

/// <summary>
/// Sans contexte d'interface, <see cref="Progress{T}"/> confiait chaque message au pool de threads : un message
/// pouvait écraser le compte rendu final et deux messages simultanés perdaient une étape du compteur.
/// </summary>
public sealed class StatusProgressTests
{
    [Fact]
    public void Without_a_window_messages_are_handled_at_once_and_in_order()
    {
        var seen = new List<int>();
        var progress = new StatusProgress<int>(seen.Add);

        for (var i = 0; i < 100; i++)
        {
            progress.Report(i);
        }

        Assert.Equal(Enumerable.Range(0, 100), seen);
    }

    [Fact]
    public void Messages_reported_from_several_threads_never_lose_a_step()
    {
        var count = 0;
        var progress = new StatusProgress<int>(_ => count++);

        Parallel.For(0, 10_000, i => progress.Report(i));

        Assert.Equal(10_000, count);
    }
}
