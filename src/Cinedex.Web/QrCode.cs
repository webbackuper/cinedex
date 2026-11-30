using QRCoder;

namespace Cinedex.Web;

/// <summary>QR code du lien d'accès, en PNG, calculé sur place (aucun service en ligne).</summary>
public static class QrCode
{
    public static byte[] Png(string text, int pixelsPerModule = 8)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        using var code = new PngByteQRCode(data);
        return code.GetGraphic(pixelsPerModule);
    }
}
