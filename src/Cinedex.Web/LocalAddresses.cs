using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Cinedex.Web;

/// <summary>Adresses IPv4 de l'ordinateur sur le réseau local, celle de la carte qui a une passerelle d'abord.</summary>
public static class LocalAddresses
{
    // Cartes virtuelles (machines virtuelles, conteneurs, VPN d'entreprise) : leur adresse n'est pas celle qu'une télévision peut joindre.
    private static readonly string[] Virtual = ["virtual", "vmware", "vbox", "hyper-v", "vethernet", "docker", "wsl", "loopback", "tap-", "tun"];

    public static IReadOnlyList<IPAddress> Lan()
    {
        var found = new List<(IPAddress Address, bool Gateway)>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                {
                    continue;
                }

                var name = (nic.Name + " " + nic.Description).ToLowerInvariant();
                if (Virtual.Any(name.Contains))
                {
                    continue;
                }

                var properties = nic.GetIPProperties();
                var gateway = properties.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                foreach (var unicast in properties.UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily == AddressFamily.InterNetwork && IsPrivate(unicast.Address))
                    {
                        found.Add((unicast.Address, gateway));
                    }
                }
            }
        }
        catch (NetworkInformationException)
        {
            // Pas d'accès aux cartes réseau : on s'en tient à la boucle locale.
        }

        return [.. found.OrderByDescending(f => f.Gateway).Select(f => f.Address).Distinct()];
    }

    /// <summary>
    /// Plages privées (RFC 1918), adresses locales de lien et plage partagée 100.64.0.0/10 (celle de
    /// Tailscale, pour un accès à distance par VPN) : jamais une adresse publique d'Internet.
    /// </summary>
    public static bool IsPrivate(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal;
        }

        var b = address.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254) || (b[0] == 100 && b[1] >= 64 && b[1] <= 127);
    }
}
