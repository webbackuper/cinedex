namespace Cinedex.Core.Titles;

/// <summary>
/// Codes-barres des boîtiers (EAN-13, EAN-8, UPC-A, UPC-E), ramenés à une forme unique pour comparer un code lu
/// ou tapé à celui d'un exemplaire. UPC-A (12 chiffres) est un EAN-13 qui commence par 0 ; UPC-E (8 chiffres
/// commençant par 0 ou 1) est la forme courte d'un UPC-A.
/// </summary>
public static class Barcode
{
    /// <summary>
    /// Forme canonique d'un code : EAN-13 pour EAN-13, UPC-A et UPC-E, 8 chiffres pour EAN-8. Les espaces et tirets
    /// sont ignorés. Null si ce n'est pas un code de boîtier valide (longueur ou chiffre de contrôle faux).
    /// </summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return null;
        }

        var digits = new string(input.Where(c => c is not (' ' or '-' or '\u00A0')).ToArray());
        if (digits.Length is not (8 or 12 or 13) || !digits.All(char.IsAsciiDigit))
        {
            return null;
        }

        if (digits.Length == 13)
        {
            return IsValid(digits) ? digits : null;
        }

        if (digits.Length == 12)
        {
            return IsValid(digits) ? "0" + digits : null;
        }

        // 8 chiffres : EAN-8 d'abord ; sinon UPC-E (système 0 ou 1) développé en UPC-A.
        if (IsValid(digits))
        {
            return digits;
        }

        return ExpandUpcE(digits) is { } upcA && IsValid(upcA) ? "0" + upcA : null;
    }

    /// <summary>
    /// Toutes les formes sous lesquelles un code peut avoir été saisi dans un exemplaire, pour comparer sans
    /// recalculer chaque valeur stockée : l'EAN-13 et, s'il commence par 0, l'UPC-A à 12 chiffres.
    /// </summary>
    public static IReadOnlyList<string> Forms(string canonical)
    {
        ArgumentNullException.ThrowIfNull(canonical);
        return canonical.Length == 13 && canonical[0] == '0' ? [canonical, canonical[1..]] : [canonical];
    }

    /// <summary>Chiffre de contrôle GS1 : poids 3 et 1 en alternance en partant de la droite.</summary>
    private static bool IsValid(string digits)
    {
        var sum = 0;
        for (var i = digits.Length - 2; i >= 0; i--)
        {
            var weight = (digits.Length - 2 - i) % 2 == 0 ? 3 : 1;
            sum += (digits[i] - '0') * weight;
        }

        return (10 - (sum % 10)) % 10 == digits[^1] - '0';
    }

    /// <summary>UPC-E (8 chiffres, système 0 ou 1) vers UPC-A (12 chiffres), d'après la règle du sixième chiffre.</summary>
    private static string? ExpandUpcE(string upcE)
    {
        if (upcE[0] is not ('0' or '1'))
        {
            return null;
        }

        var system = upcE[0];
        var d = upcE.Substring(1, 6);
        var check = upcE[7];
        var body = d[5] switch
        {
            '0' or '1' or '2' => $"{d[0]}{d[1]}{d[5]}0000{d[2]}{d[3]}{d[4]}",
            '3' => $"{d[0]}{d[1]}{d[2]}00000{d[3]}{d[4]}",
            '4' => $"{d[0]}{d[1]}{d[2]}{d[3]}00000{d[4]}",
            _ => $"{d[0]}{d[1]}{d[2]}{d[3]}{d[4]}0000{d[5]}",
        };
        return $"{system}{body}{check}";
    }
}
