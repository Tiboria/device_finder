using DeviceFinder.Core.Platform;

namespace DeviceFinder.Core.Services;

/// <summary>
/// Détection et installation guidée du pilote de capture de paquets :
/// Npcap sous Windows (installeur embarqué dans l'exécutable, extrait vers le
/// dossier temporaire et lancé si Npcap est absent — un seul fichier à copier
/// sur clé USB), libpcap système sous Linux (paquet de la distribution).
/// Si le pilote est absent, la capture ARP est indisponible mais les autres
/// mécanismes de détection restent fonctionnels (dégradation propre, jamais de
/// blocage) ; le mode « IP manuelle » rend l'outil pleinement utilisable sans capture.
/// Toute la logique OS est déléguée à <see cref="IPlatformOs"/>.
/// </summary>
public static class PacketCaptureService
{
    /// <summary>Vrai si le pilote de capture est installé (Npcap / libpcap).</summary>
    public static bool IsInstalled() => PlatformOs.Current.PacketCaptureAvailable();

    /// <summary>Chemin d'un installeur de pilote embarqué, ou null (Linux : paquet système).</summary>
    public static string? FindInstaller() => PlatformOs.Current.FindCaptureInstaller();

    /// <summary>Installation du pilote de capture (Windows : assistant Npcap ; Linux : sans objet).</summary>
    public static (bool Success, string Message) Install(string installerPath, bool silent, int timeoutSeconds = 900) =>
        PlatformOs.Current.InstallCaptureDriver(installerPath, silent);

    /// <summary>Installation « un clic » du pilote de capture (Npcap embarqué / libpcap système).</summary>
    public static (bool Success, string Message) InstallAuto() =>
        PlatformOs.Current.InstallCaptureDriverAuto();

    /// <summary>Clé Loc de la consigne affichée quand le pilote de capture est absent.</summary>
    public static string InstallHintKey => PlatformOs.Current.PacketCaptureInstallHintKey;
}
