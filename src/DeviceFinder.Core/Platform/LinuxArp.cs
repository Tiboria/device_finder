using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace DeviceFinder.Core.Platform;

/// <summary>
/// Équivalent Linux de SendARP (iphlpapi) : requête ARP émise directement sur le
/// lien via un socket AF_PACKET brut, bindé sur l'interface sélectionnée, puis
/// attente de la réponse. Aucun routage intervient : la requête ne sort que par
/// la carte choisie, comme SendARP avec l'IP source de la carte sous Windows.
/// Nécessite CAP_NET_RAW (root ou setcap).
/// </summary>
internal static class LinuxArp
{
    private const int AfPacket = 17;
    private const int SockRaw = 3;
    private const int EthPAllNetworkOrder = 0x0300; // htons(ETH_P_ALL = 0x0003)
    private const int SolSocket = 1;
    private const int SoRcvTimeo = 20;
    private const ushort EthTypeArp = 0x0806;
    private const int ArpReplyOper = 2;

    [DllImport("libc", SetLastError = true)]
    private static extern int socket(int domain, int type, int protocol);

    [DllImport("libc", SetLastError = true)]
    private static extern int bind(int fd, byte[] addr, int addrLen);

    [DllImport("libc", SetLastError = true)]
    private static extern int send(int fd, byte[] buf, int len, int flags);

    [DllImport("libc", SetLastError = true)]
    private static extern int recv(int fd, byte[] buf, int len, int flags);

    [DllImport("libc", SetLastError = true)]
    private static extern int close(int fd);

    [DllImport("libc", SetLastError = true)]
    private static extern int setsockopt(int fd, int level, int optName, byte[] optVal, int optLen);

    [DllImport("libc", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern uint if_nametoindex(string ifname);

    /// <summary>Index d'interface à partir du nom (eth0…) ; 0 si inconnu.</summary>
    public static uint IfNameToIndex(string ifname) => if_nametoindex(ifname);

    /// <summary>
    /// Résout la MAC de <paramref name="destination"/> par ARP sur l'interface
    /// <paramref name="ifname"/> ; <paramref name="source"/> est l'IP émettrice (spa).
    /// Retourne null si aucune réponse dans le délai.
    /// </summary>
    public static PhysicalAddress? Resolve(IPAddress destination, IPAddress? source, string ifname, byte[] ifMac)
    {
        if (destination.AddressFamily != AddressFamily.InterNetwork || ifMac.Length != 6)
        {
            return null;
        }
        var ifIndex = if_nametoindex(ifname);
        if (ifIndex == 0)
        {
            return null;
        }
        var spa = source is not null && source.AddressFamily == AddressFamily.InterNetwork
            ? source.GetAddressBytes()
            : new byte[4];
        var tpa = destination.GetAddressBytes();
        var request = BuildArpRequest(ifMac, spa, tpa);

        int fd = socket(AfPacket, SockRaw, EthPAllNetworkOrder);
        if (fd < 0)
        {
            return null;
        }
        try
        {
            // Réception avec timeout : recv renvoie -1/EAGAIN à l'expiration.
            var tv = new byte[8];
            WriteInt64Le(tv, 0, 300_000); // 300 ms
            setsockopt(fd, SolSocket, SoRcvTimeo, tv, tv.Length);

            var sll = BuildSockaddrLl(ifIndex);
            if (bind(fd, sll, sll.Length) < 0)
            {
                return null;
            }

            var buffer = new byte[2048];
            // Jusqu'à 3 émissions (comme une résolution ARP classique) dans ~1 s.
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (send(fd, request, request.Length, 0) < 0)
                {
                    return null;
                }
                int n = recv(fd, buffer, buffer.Length, 0);
                if (n < 0)
                {
                    continue; // timeout : on réémet
                }
                var frame = new byte[n];
                Array.Copy(buffer, frame, n);
                var mac = ParseArpReplySha(frame, tpa);
                if (mac is not null)
                {
                    return new PhysicalAddress(mac);
                }
            }
            return null;
        }
        finally
        {
            close(fd);
        }
    }

    /// <summary>Trame Ethernet+ARP « who-has tpa tell spa » (42 octets). Fonction pure, testée unitairement.</summary>
    internal static byte[] BuildArpRequest(byte[] sha, byte[] spa, byte[] tpa)
    {
        var frame = new byte[42];
        // Ethernet : dst = broadcast, src = sha, ethertype = ARP.
        for (int i = 0; i < 6; i++)
        {
            frame[i] = 0xFF;
        }
        sha.CopyTo(frame, 6);
        frame[12] = (byte)(EthTypeArp >> 8);
        frame[13] = (byte)(EthTypeArp & 0xFF);
        // ARP : htype=1 (Ethernet), ptype=0x0800 (IPv4), hlen=6, plen=4, oper=1 (request).
        frame[14] = 0x00; frame[15] = 0x01;
        frame[16] = 0x08; frame[17] = 0x00;
        frame[18] = 0x06; frame[19] = 0x04;
        frame[20] = 0x00; frame[21] = 0x01;
        sha.CopyTo(frame, 22);   // sender hardware address
        spa.CopyTo(frame, 28);   // sender protocol address
        // target hardware address : 6 zéros (22+6 .. 34)
        tpa.CopyTo(frame, 38);   // target protocol address
        return frame;
    }

    /// <summary>
    /// Extrait la MAC émettrice d'une réponse ARP (oper=2) dont l'IP émettrice (spa)
    /// correspond à <paramref name="expectedSpa"/> ; null sinon. Fonction pure, testée unitairement.
    /// </summary>
    internal static byte[]? ParseArpReplySha(byte[] frame, byte[] expectedSpa)
    {
        if (frame.Length < 42)
        {
            return null;
        }
        if (frame[12] != (byte)(EthTypeArp >> 8) || frame[13] != (byte)(EthTypeArp & 0xFF))
        {
            return null;
        }
        if (frame[20] != 0x00 || frame[21] != ArpReplyOper)
        {
            return null;
        }
        for (int i = 0; i < 4; i++)
        {
            if (frame[28 + i] != expectedSpa[i])
            {
                return null;
            }
        }
        var sha = new byte[6];
        Array.Copy(frame, 22, sha, 0, 6);
        if (sha.All(b => b == 0))
        {
            return null;
        }
        return sha;
    }

    /// <summary>sockaddr_ll (20 octets) pour le bind AF_PACKET : famille 17, protocole ETH_P_ALL, ifindex, halen 6, adresse broadcast.</summary>
    private static byte[] BuildSockaddrLl(uint ifIndex)
    {
        var sll = new byte[20];
        WriteUInt16Le(sll, 0, AfPacket);
        // sll_protocol attendu en network byte order : ETH_P_ALL (0x0003) => 0x0300 en little-endian.
        WriteUInt16Le(sll, 2, 0x0300);
        WriteInt32Le(sll, 4, (int)ifIndex);
        sll[8] = 1;  // sll_hatype = ARPHRD_ETHER
        sll[9] = 0;  // sll_pkttype = PACKET_HOST
        sll[10] = 6; // sll_halen
        for (int i = 0; i < 6; i++)
        {
            sll[11 + i] = 0xFF; // sll_addr = broadcast
        }
        return sll;
    }

    private static void WriteUInt16Le(byte[] buffer, int offset, int value)
    {
        buffer[offset] = (byte)(value & 0xFF);
        buffer[offset + 1] = (byte)((value >> 8) & 0xFF);
    }

    private static void WriteInt32Le(byte[] buffer, int offset, int value)
    {
        buffer[offset] = (byte)(value & 0xFF);
        buffer[offset + 1] = (byte)((value >> 8) & 0xFF);
        buffer[offset + 2] = (byte)((value >> 16) & 0xFF);
        buffer[offset + 3] = (byte)((value >> 24) & 0xFF);
    }

    private static void WriteInt64Le(byte[] buffer, int offset, long value)
    {
        for (int i = 0; i < 8; i++)
        {
            buffer[offset + i] = (byte)((value >> (8 * i)) & 0xFF);
        }
    }
}
