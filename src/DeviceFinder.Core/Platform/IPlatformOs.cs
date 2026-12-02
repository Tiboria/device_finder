using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using DeviceFinder.Core.Services;

namespace DeviceFinder.Core.Platform;

/// <summary>Résultat d'une vérification/création de règle pare-feu (UDP 67 entrant).</summary>
public sealed record FirewallRuleResult(bool Ok, string Message);

/// <summary>
/// Couche d'abstraction du système d'exploitation : tout ce qui diffère entre
/// Windows et Linux (P/Invoke iphlpapi, netsh, Npcap, registre, élévation,
/// ouverture d'URL…) est derrière cette interface. Le cœur métier
/// (DeviceFinder.Core.Services / .Models) ne touche jamais l'OS directement.
/// </summary>
public interface IPlatformOs
{
    /// <summary>« Windows », « Linux »…</summary>
    string OsName { get; }

    /// <summary>Dossier de configuration de l'application (ex. %APPDATA%\DeviceFinder, ~/.config/DeviceFinder).</summary>
    string ConfigDirectory { get; }

    /// <summary>Vrai si le processus a les privilèges réseau requis (admin Windows / root ou capabilities Linux).</summary>
    bool IsElevated { get; }

    /// <summary>Clé Loc du message affiché quand les privilèges manquent.</summary>
    string PrivilegesHintKey { get; }

    /// <summary>Index d'interface (NET_IFINDEX / ifindex) à partir de l'Id de carte ; 0 si échec.</summary>
    uint GetIfIndex(string adapterId);

    /// <summary>Option socket IP_PKTINFO : 19 (Windows), 8 (Linux).</summary>
    int IpPktInfoOption { get; }

    /// <summary>Nom de device de capture attendu pour la carte (\Device\NPF_{GUID} / ifname).</summary>
    string? CaptureDeviceNameFor(AdapterInfo adapter);

    /// <summary>Vrai si un nom de device de capture correspond à la carte.</summary>
    bool CaptureDeviceNameMatches(string candidateName, AdapterInfo adapter);

    /// <summary>
    /// Résolution MAC d'une IP par ARP, limitée à la carte sélectionnée
    /// (équivalent de SendARP Windows : requête ARP émise sur le lien direct).
    /// </summary>
    PhysicalAddress? SendArp(IPAddress destination, IPAddress? source, AdapterInfo? adapter);

    /// <summary>Pose une IP alias (/24) sur la carte — jamais persistante.</summary>
    bool AddAliasIp(AdapterInfo adapter, string aliasIp);

    /// <summary>Retire une IP alias de la carte.</summary>
    bool RemoveAliasIp(string adapterName, string aliasIp);

    /// <summary>Bloque une socket sur la carte sélectionnée si l'OS le permet (no-op sinon).</summary>
    void BindSocketToAdapter(Socket socket, AdapterInfo adapter);

    /// <summary>Vrai si la capture de paquets est disponible (Npcap / libpcap).</summary>
    bool PacketCaptureAvailable();

    /// <summary>Chemin d'un installeur de pilote de capture embarqué, ou null (Linux : libpcap système).</summary>
    string? FindCaptureInstaller();

    /// <summary>Installe le pilote de capture (Windows : Npcap ; Linux : non applicable).</summary>
    (bool Success, string Message) InstallCaptureDriver(string installerPath, bool silent);

    /// <summary>
    /// Installation guidée du pilote de capture « en un clic » : Windows = installeur
    /// Npcap embarqué ; Linux = paquet libpcap via le gestionnaire de paquets détecté
    /// (pkexec si disponible, sinon la commande est retournée pour une exécution manuelle).
    /// </summary>
    (bool Success, string Message) InstallCaptureDriverAuto();

    /// <summary>Clé Loc de la consigne d'installation du pilote de capture sur cet OS.</summary>
    string PacketCaptureInstallHintKey { get; }

    /// <summary>Ouvre une URL dans le navigateur par défaut de l'OS.</summary>
    bool OpenUrl(string url);

    /// <summary>Garantit la règle pare-feu « UDP 67 entrant » pour le serveur DHCP intégré.</summary>
    FirewallRuleResult EnsureDhcpInboundUdp67Rule();
}
