using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Cinedex.App.Views;

namespace Cinedex.App.Controls;

/// <summary>
/// Image locale décodée en arrière-plan, à la largeur d'affichage : faire défiler des milliers d'affiches ne
/// bloque jamais l'interface. Une image déjà en cache s'affiche immédiatement. Les décodages passent par
/// <see cref="DecodeQueue"/> : la demande la plus récente d'abord, et celle d'une ligne recyclée depuis est sautée.
/// </summary>
public sealed class AsyncImage : Image
{
    public static readonly StyledProperty<string?> PathProperty =
        AvaloniaProperty.Register<AsyncImage, string?>(nameof(Path));

    public static readonly StyledProperty<int> DecodeWidthProperty =
        AvaloniaProperty.Register<AsyncImage, int>(nameof(DecodeWidth), 200);

    private int _version;

    static AsyncImage()
    {
        PathProperty.Changed.AddClassHandler<AsyncImage>((image, _) => image.Reload());
        DecodeWidthProperty.Changed.AddClassHandler<AsyncImage>((image, _) => image.Reload());
    }

    protected override Type StyleKeyOverride => typeof(Image);

    public string? Path
    {
        get => GetValue(PathProperty);
        set => SetValue(PathProperty, value);
    }

    /// <summary>Largeur de décodage en pixels (environ deux fois la largeur affichée, pour les écrans haute densité).</summary>
    public int DecodeWidth
    {
        get => GetValue(DecodeWidthProperty);
        set => SetValue(DecodeWidthProperty, value);
    }

    private void Reload()
    {
        var version = ++_version;
        var path = Path;
        var width = DecodeWidth;
        if (path is null)
        {
            Source = null;
            return;
        }

        if (PathToBitmapConverter.TryGetCached(path, width, out var cached))
        {
            Source = cached;
            return;
        }

        // Ligne recyclée par la liste virtualisée : l'ancienne affiche disparaît tout de suite.
        Source = null;
        DecodeQueue.Enqueue(
            path,
            width,
            isWanted: () => Volatile.Read(ref _version) == version,
            done: bitmap => Dispatcher.UIThread.Post(() =>
            {
                if (version == _version)
                {
                    Source = bitmap;
                }
            }));
    }
}

/// <summary>
/// File de décodage des images, partagée par toutes les <see cref="AsyncImage"/>. Un défilement rapide lançait
/// un décodage par ligne traversée (300 pour 20 lignes visibles), chacun gardé ensuite dans le cache : les
/// affiches à l'écran attendaient derrière des affiches déjà parties. Ici la demande la plus récente passe
/// d'abord, une demande dont la ligne a changé d'image est sautée sans être décodée, et la file est bornée.
/// </summary>
internal static class DecodeQueue
{
    /// <summary>Au-delà, la demande la plus ancienne est abandonnée : sa ligne a presque sûrement quitté l'écran.</summary>
    public const int MaxPending = 256;

    private static readonly int Workers = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
    private static readonly Lock Gate = new();
    private static readonly LinkedList<Request> Pending = new();
    private static int _running;

    public static void Enqueue(string path, int width, Func<bool> isWanted, Action<Bitmap?> done)
    {
        lock (Gate)
        {
            Pending.AddFirst(new Request(path, width, isWanted, done));
            if (Pending.Count > MaxPending)
            {
                Pending.RemoveLast();
            }

            if (_running >= Workers)
            {
                return;
            }

            _running++;
        }

        _ = Task.Run(Work);
    }

    private static void Work()
    {
        while (true)
        {
            Request request;
            lock (Gate)
            {
                if (Pending.First is not { } first)
                {
                    _running--;
                    return;
                }

                request = first.Value;
                Pending.RemoveFirst();
            }

            if (request.IsWanted())
            {
                request.Done(PathToBitmapConverter.Load(request.Path, request.Width));
            }
        }
    }

    private sealed record Request(string Path, int Width, Func<bool> IsWanted, Action<Bitmap?> Done);
}
