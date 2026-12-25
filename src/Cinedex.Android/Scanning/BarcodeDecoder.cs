using Cinedex.Core.Titles;
using ZXing;
using ZXing.Common;

namespace Cinedex.Android.Scanning;

/// <summary>
/// Lit le code-barres d'un boîtier (EAN-13, EAN-8, UPC-A, UPC-E) dans une photo, avec ZXing.Net, sur le
/// téléphone : rien ne part sur le réseau. Le code est tourné au besoin (boîtier photographié de côté) et peut
/// être clair sur fond sombre. Sans Android : les tests le font tourner sur des images fabriquées.
/// </summary>
public static class BarcodeDecoder
{
    private static readonly BarcodeFormat[] Formats = [BarcodeFormat.EAN_13, BarcodeFormat.EAN_8, BarcodeFormat.UPC_A, BarcodeFormat.UPC_E];

    /// <summary>Code canonique (voir <see cref="Barcode.Normalize"/>) lu dans une image BGRA 32 bits ; null si rien n'est lisible.</summary>
    public static string? Decode(byte[] bgra, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(bgra);
        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = true,
            Options = new DecodingOptions { PossibleFormats = Formats, TryHarder = true, TryInverted = true },
        };
        var result = reader.Decode(new RGBLuminanceSource(bgra, width, height, RGBLuminanceSource.BitmapFormat.BGRA32));
        return result is null ? null : Barcode.Normalize(result.Text);
    }

    /// <summary>Texte d'un QR code (le lien de l'affichage web de l'ordinateur) ; null si rien n'est lisible.</summary>
    public static string? DecodeQr(byte[] bgra, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(bgra);
        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = true,
            Options = new DecodingOptions { PossibleFormats = [BarcodeFormat.QR_CODE], TryHarder = true, TryInverted = true },
        };
        return reader.Decode(new RGBLuminanceSource(bgra, width, height, RGBLuminanceSource.BitmapFormat.BGRA32))?.Text;
    }
}
