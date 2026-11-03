using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace DeviceFinder.App.Services;

/// <summary>Carte réseau énumérée, utilisable comme élément du ComboBox.</summary>
public sealed record AdapterInfo
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Description { get; init; } = "";
    /// <summary>Première adresse IPv4 de la carte, null si aucune.</summary>
    public IPAddress? PrimaryIpv4 { get; init; }
    /// <summary>Toutes les adresses IPv4 de la carte.</summary>
    public IReadOnlyList<IPAddress> Ipv4Addresses { get; init; } = Array.Empty<IPAddress>();
    /// <summary>MAC de la carte au format AA:BB:CC:DD:EE:FF.</summary>
    public string? Mac { get; init; }
    public bool IsUp { get; init; }
    public OperationalStatus Status { get; init; }

    public override string ToString()
    {
        var ip = PrimaryIpv4?.ToString() ?? "pas d'IPv4";
        var state = IsUp ? "" : " (déconnectée)";
        return $"{Name} — {ip}{state}";
    }
}

/// <summary>
/// Énumération des cartes Ethernet du PC et utilitaires de sous-réseau.
/// </summary>
public static class NetworkAdapterService
{
    /// <summary>Cartes Ethernet physiques (les WiFi, boucles, tunnels sont exclus).</summary>
    public static List<AdapterInfo> GetEthernetAdapters()
    {
        var result = new List<AdapterInfo>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.NetworkInterfaceType != NetworkInterfaceType.Ethernet)
            {
                continue;
            }
            var props = nic.GetIPProperties();
            var v4s = props.UnicastAddresses
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => a.Address)
                .ToList();
            var macBytes = nic.GetPhysicalAddress()?.GetAddressBytes();
            var mac = macBytes is { Length: 6 }
                ? BitConverter.ToString(macBytes).Replace('-', ':')
                : null;
            result.Add(new AdapterInfo
            {
                Id = nic.Id,
                Name = nic.Name,
                Description = nic.Description,
                PrimaryIpv4 = v4s.FirstOrDefault(),
                Ipv4Addresses = v4s,
                Mac = mac,
                IsUp = nic.OperationalStatus == OperationalStatus.Up,
                Status = nic.OperationalStatus,
            });
        }
        return result;
    }

    /// <summary>Convertit une IPv4 en entier (ordre réseau, big-endian).</summary>
    public static uint ToUint(IPAddress address)
    {
        var b = address.GetAddressBytes();
        return (uint)((b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3]);
    }

    public static uint MaskFromPrefix(int prefixLength)
    {
        if (prefixLength <= 0)
        {
            return 0;
        }
        return uint.MaxValue << (32 - Math.Min(32, prefixLength));
    }

    /// <summary>Vrai si le réseau /24 de deviceIp chevauche un réseau actif d'une autre carte.</summary>
    public static bool HasSubnetConflictOnOtherAdapter(string selectedAdapterId, IPAddress deviceIp, out string conflictDescription)
    {
        uint devNet = ToUint(deviceIp) & MaskFromPrefix(24);
        uint devBroadcast = devNet | ~MaskFromPrefix(24);

        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.Id == selectedAdapterId || nic.OperationalStatus != OperationalStatus.Up)
            {
                continue;
            }
            foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
            {
                if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                {
                    continue;
                }
                int prefix = unicast.PrefixLength is > 0 and <= 32 ? unicast.PrefixLength : 32;
                uint mask = MaskFromPrefix(prefix);
                uint net = ToUint(unicast.Address) & mask;
                uint broadcast = net | ~mask;
                if (devNet <= broadcast && net <= devBroadcast)
                {
                    conflictDescription =
                        $"« {nic.Name} » ({nic.Description}) est active dans {unicast.Address}/{prefix}, " +
                        $"qui chevauche le sous-réseau {new IPAddress(devNet).ToString()}/24 du device.";
                    return true;
                }
            }
        }
        conflictDescription = "";
        return false;
    }
}
