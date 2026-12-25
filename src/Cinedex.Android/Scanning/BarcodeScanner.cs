using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Provider;
using Android.Runtime;

namespace Cinedex.Android.Scanning;

/// <summary>
/// Partage avec l'appareil photo du téléphone le seul dossier où il écrit la photo du code-barres
/// (<c>Resources/xml/scan_paths.xml</c>). Non exporté : seule l'application qui reçoit l'autorisation ponctuelle
/// d'écriture y accède.
/// </summary>
[ContentProvider([ScanFileProvider.Authority], Exported = false, GrantUriPermissions = true, Name = "io.github.webbackuper.cinedex.ScanFileProvider")]
[MetaData("android.support.FILE_PROVIDER_PATHS", Resource = "@xml/scan_paths")]
public sealed class ScanFileProvider : AndroidX.Core.Content.FileProvider
{
    public const string Authority = "io.github.webbackuper.cinedex.scans";

    public ScanFileProvider()
    {
    }

    private ScanFileProvider(nint javaReference, JniHandleOwnership transfer)
        : base(javaReference, transfer)
    {
    }
}

/// <summary>
/// Scan d'un code-barres : l'appareil photo du téléphone prend la photo (Cinedex n'a pas accès à la caméra et ne
/// demande pas l'autorisation), Cinedex la lit avec <see cref="BarcodeDecoder"/> puis l'efface. Rien ne part sur
/// le réseau.
/// </summary>
public static class BarcodeScanner
{
    public const int RequestCode = 4711;

    private const int MaxSide = 1600;

    private static TaskCompletionSource<bool>? _pending;

    /// <summary>
    /// Ouvre l'appareil photo ; vrai quand une photo a été prise, faux si l'on a renoncé. Lève
    /// <see cref="ActivityNotFoundException"/> si le téléphone n'a pas d'application d'appareil photo.
    /// </summary>
    public static Task<bool> TakePhotoAsync(Activity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        var file = PhotoFile(activity);
        if (file.Exists())
        {
            file.Delete();
        }

        var uri = AndroidX.Core.Content.FileProvider.GetUriForFile(activity, ScanFileProvider.Authority, file);
        var intent = new Intent(MediaStore.ActionImageCapture);
        intent.PutExtra(MediaStore.ExtraOutput, uri);
        intent.AddFlags(ActivityFlags.GrantWriteUriPermission | ActivityFlags.GrantReadUriPermission);
        _pending?.TrySetResult(false);
        _pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        activity.StartActivityForResult(intent, RequestCode);
        return _pending.Task;
    }

    /// <summary>À appeler depuis <c>OnActivityResult</c> de l'activité.</summary>
    public static void OnResult(int requestCode, Result resultCode)
    {
        if (requestCode == RequestCode)
        {
            _pending?.TrySetResult(resultCode == Result.Ok);
            _pending = null;
        }
    }

    /// <summary>Lit le code-barres de la dernière photo puis l'efface ; null si aucun code lisible.</summary>
    public static string? ReadAndDelete(Context context) => ReadAndDelete(context, BarcodeDecoder.Decode);

    /// <summary>Lit la dernière photo avec <paramref name="decode"/> (code-barres ou QR code) puis l'efface.</summary>
    public static string? ReadAndDelete(Context context, Func<byte[], int, int, string?> decode)
    {
        ArgumentNullException.ThrowIfNull(decode);
        var file = PhotoFile(context);
        try
        {
            if (!file.Exists() || file.Length() == 0)
            {
                return null;
            }

            // Réduite à 1 600 pixels au plus : assez pour un code-barres, et la mémoire du téléphone n'en souffre pas.
            var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
            BitmapFactory.DecodeFile(file.AbsolutePath, bounds);
            var sample = 1;
            while (Math.Max(bounds.OutWidth, bounds.OutHeight) / (sample * 2) >= MaxSide)
            {
                sample *= 2;
            }

            using var bitmap = BitmapFactory.DecodeFile(file.AbsolutePath, new BitmapFactory.Options { InSampleSize = sample, InPreferredConfig = Bitmap.Config.Argb8888 });
            if (bitmap is null)
            {
                return null;
            }

            int width = bitmap.Width, height = bitmap.Height;
            var argb = new int[width * height];
            bitmap.GetPixels(argb, 0, width, 0, 0, width, height);

            // Un entier ARGB en mémoire (petit-boutiste) donne les octets B, G, R, A : le format BGRA32 attendu.
            var bgra = new byte[argb.Length * 4];
            Buffer.BlockCopy(argb, 0, bgra, 0, bgra.Length);
            return decode(bgra, width, height);
        }
        finally
        {
            if (file.Exists())
            {
                file.Delete();
            }
        }
    }

    private static Java.IO.File PhotoFile(Context context)
    {
        var folder = new Java.IO.File(context.CacheDir, "scans");
        folder.Mkdirs();
        return new Java.IO.File(folder, "scan.jpg");
    }
}
