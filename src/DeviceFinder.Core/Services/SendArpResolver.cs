using System.Net;
using System.Net.NetworkInformation;
using DeviceFinder.Core.Platform;

namespace DeviceFinder.Core.Services;

/// <summary>
/// Façade de résolution MAC d'une IP par ARP, limitée à la carte sélectionnée :
/// délègue à <see cref="IPlatformOs.SendArp"/> (SendARP iphlpapi sous Windows,
/// requête ARP sur socket AF_PACKET sous Linux).
/// </summary>
internal static class SendArpResolver
{
    /// <summary>Résout la MAC d'une IP ; null si aucune réponse ARP sur la carte.</summary>
    public static PhysicalAddress? TryResolve(IPAddress ipAddress, IPAddress? sourceIp = null, AdapterInfo? adapter = null) =>
        PlatformOs.Current.SendArp(ipAddress, sourceIp, adapter);

    public static string FormatMac(PhysicalAddress address)
    {
        return BitConverter.ToString(address.GetAddressBytes()).Replace('-', ':');
    }
}
