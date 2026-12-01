using System.Text.RegularExpressions;

namespace Cinedex.Web;

/// <summary>
/// Bandes-annonces : seul l'identifiant d'une vidéo YouTube sort vers la page, vérifié caractère par
/// caractère. La page construit elle-même l'adresse du lecteur (youtube-nocookie.com) : une adresse
/// enregistrée dans la base n'est jamais recopiée telle quelle dans le HTML.
/// </summary>
public static partial class Trailers
{
    public static string? YouTubeId(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Length > 300 || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("https" or "http"))
        {
            return null;
        }

        var host = uri.Host.ToLowerInvariant();
        string? id = null;
        if (host is "youtu.be")
        {
            id = uri.AbsolutePath.Trim('/');
        }
        else if (host is "youtube.com" or "www.youtube.com" or "m.youtube.com" or "www.youtube-nocookie.com" or "youtube-nocookie.com")
        {
            var path = uri.AbsolutePath;
            if (path.StartsWith("/embed/", StringComparison.Ordinal) || path.StartsWith("/shorts/", StringComparison.Ordinal) || path.StartsWith("/v/", StringComparison.Ordinal))
            {
                id = path[(path.IndexOf('/', 1) + 1)..];
            }
            else if (path == "/watch")
            {
                id = uri.Query.TrimStart('?').Split('&')
                    .Select(p => p.Split('=', 2))
                    .FirstOrDefault(p => p.Length == 2 && p[0] == "v")?[1];
            }
        }

        return id is not null && VideoId().IsMatch(id) ? id : null;
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{11}$")]
    private static partial Regex VideoId();
}
