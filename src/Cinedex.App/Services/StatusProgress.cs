namespace Cinedex.App.Services;

/// <summary>
/// Remplace <see cref="Progress{T}"/> pour les messages d'état. Avec un contexte d'interface (fenêtre), les
/// signalements passent par lui, dans l'ordre, comme avant. Sans contexte (tests, tâches de fond),
/// <see cref="Progress{T}"/> les confiait au pool de threads : ils pouvaient s'exécuter en parallèle (compteur
/// incrémenté deux fois en même temps) ou après le compte rendu final, qu'ils écrasaient. Ici ils s'exécutent
/// tout de suite, un à la fois.
/// </summary>
public sealed class StatusProgress<T>(Action<T> handler) : IProgress<T>
{
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;
    private readonly Lock _gate = new();

    public void Report(T value)
    {
        if (_context is null)
        {
            Run(value);
        }
        else
        {
            _context.Post(static state =>
            {
                var (self, item) = ((StatusProgress<T>, T))state!;
                self.Run(item);
            }, (this, value));
        }
    }

    private void Run(T value)
    {
        lock (_gate)
        {
            handler(value);
        }
    }
}
