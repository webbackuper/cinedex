using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace Cinedex.App.Services;

/// <summary>
/// Règle du pare-feu Windows pour l'affichage web en réseau local : entrante, TCP, sur le seul port choisi,
/// pour Cinedex.exe seulement, réseaux privés seulement et depuis le sous-réseau local seulement. Jamais
/// pour les réseaux publics (Wi-Fi d'hôtel, de gare) ni de domaine. L'ajout et le retrait demandent les
/// droits d'administrateur : Windows affiche sa demande de confirmation (UAC).
/// </summary>
public static class WindowsFirewall
{
    public static string RuleName(int port) => string.Create(CultureInfo.InvariantCulture, $"Cinedex - affichage web (TCP {port})");

    /// <summary>La règle existe déjà (lecture, sans droits particuliers).</summary>
    public static bool HasRule(int port)
    {
        if (!OperatingSystem.IsWindows())
        {
            return true;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo("netsh")
            {
                ArgumentList = { "advfirewall", "firewall", "show", "rule", "name=" + RuleName(port) },
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (process is null)
            {
                return false;
            }

            process.StandardOutput.ReadToEnd();
            process.WaitForExit(10_000);
            return process.ExitCode == 0;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    /// <summary>Ajoute la règle (demande d'élévation). Faux si l'utilisateur refuse ou si netsh échoue.</summary>
    public static bool AddRule(int port, string program) =>
        RunElevated(string.Create(
            CultureInfo.InvariantCulture,
            $"advfirewall firewall add rule name=\"{RuleName(port)}\" dir=in action=allow protocol=TCP localport={port} profile=private remoteip=localsubnet program=\"{program}\" enable=yes"));

    public static bool RemoveRule(int port) =>
        RunElevated($"advfirewall firewall delete rule name=\"{RuleName(port)}\"");

    private static bool RunElevated(string arguments)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo("netsh", arguments)
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            if (process is null)
            {
                return false;
            }

            process.WaitForExit(30_000);
            return process.ExitCode == 0;
        }
        catch (Win32Exception)
        {
            // 1223 : l'utilisateur a refusé la demande d'élévation.
            return false;
        }
    }
}
