namespace Cinedex.Core.Titles;

/// <summary>Résultat du contrôle d'intégrité d'un fichier vidéo.</summary>
public enum IntegrityStatus
{
    /// <summary>Rien d'anormal au niveau de contrôle fait.</summary>
    Ok,

    /// <summary>Fichier de taille nulle.</summary>
    Empty,

    /// <summary>Plus court que ce qu'annonce son propre en-tête (copie interrompue, disque plein).</summary>
    Truncated,

    /// <summary>Aucun format, aucune piste reconnue, ou l'outil a échoué.</summary>
    Unreadable,

    /// <summary>Le décodage complet a rencontré des erreurs (image abîmée en cours de film).</summary>
    Errors,
}

/// <summary>Profondeur du contrôle.</summary>
public enum IntegrityLevel
{
    /// <summary>En-têtes et structure (MediaInfo, ou ffprobe) : quelques dixièmes de seconde par fichier.</summary>
    Quick,

    /// <summary>Décodage de tout le fichier (ffmpeg, ou ffprobe) : de l'ordre de la durée du film divisée par la vitesse du poste.</summary>
    Full,
}

public sealed record IntegrityResult(IntegrityStatus Status, IntegrityLevel Level, string? Detail = null)
{
    public bool IsDefect => Status != IntegrityStatus.Ok;
}

public static class IntegrityCodes
{
    public static string Of(IntegrityStatus status) => status switch
    {
        IntegrityStatus.Ok => "ok",
        IntegrityStatus.Empty => "empty",
        IntegrityStatus.Truncated => "truncated",
        IntegrityStatus.Unreadable => "unreadable",
        _ => "errors",
    };

    public static string Of(IntegrityLevel level) => level == IntegrityLevel.Full ? "full" : "quick";

    public static IntegrityStatus Status(string? code) => code switch
    {
        "ok" => IntegrityStatus.Ok,
        "empty" => IntegrityStatus.Empty,
        "truncated" => IntegrityStatus.Truncated,
        "unreadable" => IntegrityStatus.Unreadable,
        _ => IntegrityStatus.Errors,
    };

    public static IntegrityLevel Level(string? code) => code == "full" ? IntegrityLevel.Full : IntegrityLevel.Quick;
}
