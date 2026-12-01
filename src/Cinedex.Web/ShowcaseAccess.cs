using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Cinedex.Web;

/// <summary>Résultat d'une saisie de code PIN.</summary>
public enum PinResult
{
    Accepted,
    Refused,

    /// <summary>Trop d'essais : le PIN ne sert plus jusqu'à la prochaine activation (le lien du QR code, lui, marche toujours).</summary>
    Locked,
}

/// <summary>
/// Les secrets d'une activation de l'affichage web, tous tirés au hasard (générateur cryptographique) à
/// chaque démarrage et oubliés à l'arrêt : rien n'est écrit sur le disque.
/// <list type="bullet">
/// <item>le jeton (256 bits) du lien et du QR code ;</item>
/// <item>un PIN à 6 chiffres, pour une télévision où l'on ne peut que taper : 10 erreurs et il est désactivé ;</item>
/// <item>les sessions des navigateurs admis, un cookie HttpOnly par navigateur.</item>
/// </list>
/// </summary>
public sealed class ShowcaseAccess
{
    public const int MaxPinFailures = 10;
    public const int MaxSessions = 64;

    private readonly ConcurrentDictionary<string, DateTimeOffset> _sessions = new(StringComparer.Ordinal);
    private readonly TimeProvider _clock;
    private int _pinFailures;

    public ShowcaseAccess(TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        Token = NewSecret(32);
        Pin = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    public string Token { get; }

    public string Pin { get; }

    public int PinFailures => Volatile.Read(ref _pinFailures);

    public bool PinLocked => PinFailures >= MaxPinFailures;

    public int SessionCount => _sessions.Count;

    public bool IsToken(string? candidate) => Same(candidate, Token);

    public PinResult TryPin(string? candidate)
    {
        if (PinLocked)
        {
            return PinResult.Locked;
        }

        var digits = new string([.. (candidate ?? string.Empty).Where(char.IsAsciiDigit)]);
        if (Same(digits, Pin))
        {
            return PinResult.Accepted;
        }

        return Interlocked.Increment(ref _pinFailures) >= MaxPinFailures ? PinResult.Locked : PinResult.Refused;
    }

    /// <summary>Ouvre une session ; au-delà de <see cref="MaxSessions"/>, la plus ancienne est fermée.</summary>
    public string OpenSession()
    {
        while (_sessions.Count >= MaxSessions)
        {
            var oldest = _sessions.OrderBy(s => s.Value).FirstOrDefault();
            if (oldest.Key is null || !_sessions.TryRemove(oldest.Key, out _))
            {
                break;
            }
        }

        var session = NewSecret(32);
        _sessions[session] = _clock.GetUtcNow();
        return session;
    }

    public bool IsSession(string? session) => session is { Length: > 0 } && _sessions.ContainsKey(session);

    /// <summary>Comparaison en temps constant : la durée ne dit rien du nombre de caractères justes.</summary>
    private static bool Same(string? candidate, string secret) =>
        candidate is not null &&
        CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(candidate)), SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    private static string NewSecret(int bytes) => Base64Url(RandomNumberGenerator.GetBytes(bytes));

    private static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
