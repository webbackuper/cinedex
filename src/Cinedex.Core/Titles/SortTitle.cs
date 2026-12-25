using System.Globalization;
using System.Text;

namespace Cinedex.Core.Titles;

/// <summary>
/// Calcule la clé de tri d'un titre : articles initiaux ignorés (« The », « Le », « L' »...), accents retirés, casse ignorée,
/// nombres comparés par leur valeur (« Rocky 2 » avant « Rocky 10 ») : chaque suite de chiffres est complétée par des
/// zéros sur <see cref="NumberWidth"/> positions.
/// </summary>
public static class SortTitle
{
    public static readonly IReadOnlyList<string> DefaultPrefixes =
    [
        "The ", "A ", "An ", "Le ", "La ", "Les ", "L'", "L’", "Un ", "Une ", "Des ", "Der ", "Die ", "Das ", "El ", "Los ", "Las ", "Il ", "Lo ", "Gli ", "De ", "Het ",
    ];

    public static string Compute(string title, IEnumerable<string>? prefixes = null)
    {
        ArgumentNullException.ThrowIfNull(title);
        var trimmed = title.Trim();
        foreach (var prefix in prefixes ?? DefaultPrefixes)
        {
            if (trimmed.Length > prefix.Length && trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed[prefix.Length..].TrimStart();
                break;
            }
        }

        return PadNumbers(RemoveDiacritics(trimmed).ToUpperInvariant());
    }

    /// <summary>Largeur des nombres dans la clé : au-delà (un million), l'ordre redevient celui des caractères.</summary>
    public const int NumberWidth = 6;

    private static string PadNumbers(string value)
    {
        if (!value.Any(char.IsAsciiDigit))
        {
            return value;
        }

        var builder = new StringBuilder(value.Length + 8);
        var i = 0;
        while (i < value.Length)
        {
            if (!char.IsAsciiDigit(value[i]))
            {
                builder.Append(value[i++]);
                continue;
            }

            var start = i;
            while (i < value.Length && char.IsAsciiDigit(value[i]))
            {
                i++;
            }

            // « 007 » et « 7 » valent pareil ; l'année ou le numéro départage ensuite.
            var digits = value.AsSpan(start, i - start).TrimStart('0');
            if (digits.IsEmpty)
            {
                digits = "0";
            }

            builder.Append('0', Math.Max(0, NumberWidth - digits.Length)).Append(digits);
        }

        return builder.ToString();
    }

    private static string RemoveDiacritics(string value)
    {
        var decomposed = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(c);
            }
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }
}
