using Cinedex.Core.Titles;
using Dapper;

namespace Cinedex.Data;

public sealed partial class TitleRepository
{
    /// <summary>
    /// Titres dont un exemplaire porte ce code-barres (EAN-13, EAN-8, UPC-A ou UPC-E), quelle que soit la forme
    /// sous laquelle il a été saisi (espaces, tirets, UPC-A sans le 0 de tête). Hors ligne : lit le catalogue seul.
    /// Une valeur saisie au chiffre de contrôle faux est retrouvée si ses chiffres sont exactement ceux du code.
    /// </summary>
    public IReadOnlyList<long> FindByBarcode(string? code)
    {
        if (Barcode.Normalize(code) is not { } canonical)
        {
            return [];
        }

        var typed = Digits(code!);
        using var connection = database.Open();
        return connection.Query<(long TitleId, string Ean)>("SELECT title_id, ean FROM copy WHERE ean IS NOT NULL AND ean <> '' ORDER BY title_id;")
            .Where(r => Barcode.Normalize(r.Ean) == canonical || Digits(r.Ean) == typed)
            .Select(r => r.TitleId)
            .Distinct()
            .ToList();
    }

    private static string Digits(string value) => new(value.Where(char.IsAsciiDigit).ToArray());
}
