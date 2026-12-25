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

    /// <summary>
    /// Trop d'essais : le PIN ne sert plus, pour cet appareil ou pour tous, jusqu'à la prochaine activation (le
    /// lien du QR code, lui, marche toujours).
    /// </summary>
    Locked,
}

/// <summary>
/// Les secrets d'une activation de l'affichage web, tous tirés au hasard (générateur cryptographique) à
/// chaque démarrage et oubliés à l'arrêt : rien n'est écrit sur le disque.
/// <list type="bullet">
/// <item>le jeton (256 bits) du lien et du QR code ;</item>
/// <item>un PIN à 6 chiffres, pour une télévision où l'on ne peut que taper : 5 erreurs d'un même appareil et il
/// lui est refusé, 30 erreurs en tout et il est désactivé pour tous. Un appareil du réseau ne peut donc plus, en
/// quelques essais, priver les autres du PIN ; et 30 essais sur un million de codes laissent 0,003 % de chances ;</item>
/// <item>les sessions des navigateurs admis, un cookie HttpOnly par navigateur, fermées après 12 heures sans
/// visite (le cookie circule en clair sur le réseau local : sa durée de vie est bornée).</item>
/// </list>
/// </summary>
public sealed class ShowcaseAccess
{
    public const int MaxPinFailures = 30;
    public const int MaxPinFailuresPerClient = 5;
    public const int MaxSessions = 64;

    /// <summary>Une session sans visite pendant ce temps est fermée.</summary>
    public static readonly TimeSpan SessionIdleLimit = TimeSpan.FromHours(12);

    private readonly ConcurrentDictionary<string, DateTimeOffset> _sessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _clientFailures = new(StringComparer.Ordinal);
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

    /// <summary>Le PIN est-il refusé à cet appareil (trop d'erreurs de sa part, ou de tous) ?</summary>
    public bool PinLockedFor(string? client) =>
        PinLocked || _clientFailures.TryGetValue(client ?? string.Empty, out var failures) && failures >= MaxPinFailuresPerClient;

    /// <summary>Vérifie un PIN saisi depuis <paramref name="client"/> (son adresse) ; les erreurs sont comptées par appareil et en tout.</summary>
    public PinResult TryPin(string? candidate, string? client = null)
    {
        if (PinLockedFor(client))
        {
            return PinResult.Locked;
        }

        var digits = new string([.. (candidate ?? string.Empty).Where(char.IsAsciiDigit)]);
        if (Same(digits, Pin))
        {
            return PinResult.Accepted;
        }

        var mine = _clientFailures.AddOrUpdate(client ?? string.Empty, 1, (_, count) => count + 1);
        var all = Interlocked.Increment(ref _pinFailures);
        return all >= MaxPinFailures || mine >= MaxPinFailuresPerClient ? PinResult.Locked : PinResult.Refused;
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

    /// <summary>Session ouverte et visitée depuis moins de <see cref="SessionIdleLimit"/> ; chaque visite la prolonge.</summary>
    public bool IsSession(string? session)
    {
        if (session is not { Length: > 0 } || !_sessions.TryGetValue(session, out var last))
        {
            return false;
        }

        var now = _clock.GetUtcNow();
        if (now - last > SessionIdleLimit)
        {
            _sessions.TryRemove(session, out _);
            return false;
        }

        _sessions.TryUpdate(session, now, last);
        return true;
    }

    /// <summary>Comparaison en temps constant : la durée ne dit rien du nombre de caractères justes.</summary>
    private static bool Same(string? candidate, string secret) =>
        candidate is not null &&
        CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(candidate)), SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    private static string NewSecret(int bytes) => Base64Url(RandomNumberGenerator.GetBytes(bytes));

    private static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
