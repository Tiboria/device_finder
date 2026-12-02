using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using DeviceFinder.Core.Services;
using SharpPcap;

namespace DeviceFinder.Core.Platform;

/// <summary>
/// Implémentation Linux : alias IP via iproute2 (« ip addr »), résolution ARP via
/// socket AF_PACKET brut (<see cref="LinuxArp"/>, équivalent de SendARP), index
/// d'interface via if_nametoindex, capture via libpcap natif (SharpPcap), config
/// dans $XDG_CONFIG_HOME/DeviceFinder, navigateur externe via xdg-open.
/// Privilèges : root OU capabilities CAP_NET_RAW + CAP_NET_ADMIN + CAP_NET_BIND_SERVICE
/// (setcap sur le binaire) — vérifiés via /proc/self/status.
/// </summary>
public sealed class LinuxPlatformOs : IPlatformOs
{
    public string OsName => "Linux";

    public string ConfigDirectory
    {
        get
        {
            var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            var root = string.IsNullOrEmpty(xdg)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config")
                : xdg;
            return Path.Combine(root, "DeviceFinder");
        }
    }

    // Bits de /proc/self/status CapEff : CAP_NET_BIND_SERVICE=10, CAP_NET_ADMIN=12, CAP_NET_RAW=13.
    private const int CapNetBindService = 10;
    private const int CapNetAdmin = 12;
    private const int CapNetRaw = 13;

    public bool IsElevated
    {
        get
        {
            if (geteuid() == 0)
            {
                return true;
            }
            return HasCapability(CapNetRaw) && HasCapability(CapNetAdmin) && HasCapability(CapNetBindService);
        }
    }

    public string PrivilegesHintKey => "Privileges.NeededLinux";

    [DllImport("libc", SetLastError = true)]
    private static extern uint geteuid();

    /// <summary>Vrai si la capability effective du processus contient le bit demandé (lecture de /proc/self/status).</summary>
    private static bool HasCapability(int bit)
    {
        try
        {
            foreach (var line in File.ReadLines("/proc/self/status"))
            {
                if (line.StartsWith("CapEff:", StringComparison.Ordinal))
                {
                    var hex = line["CapEff:".Length..].Trim();
                    var eff = Convert.ToUInt64(hex, 16);
                    return (eff & (1UL << bit)) != 0;
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"capabilities: read failed: {ex.Message}");
        }
        return false;
    }

    public int IpPktInfoOption => 8; // IP_PKTINFO (Linux)

    public uint GetIfIndex(string adapterId) => LinuxArp.IfNameToIndex(adapterId);

    public string? CaptureDeviceNameFor(AdapterInfo adapter) => adapter.Name; // libpcap : l'ifname (eth0…)

    public bool CaptureDeviceNameMatches(string candidateName, AdapterInfo adapter) =>
        string.Equals(candidateName, adapter.Name, StringComparison.Ordinal);

    public PhysicalAddress? SendArp(IPAddress destination, IPAddress? source, AdapterInfo? adapter)
    {
        // Carte sélectionnée si fournie, sinon carte portant l'IP source.
        NetworkInterface? nic = null;
        if (adapter is not null)
        {
            nic = NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(n => string.Equals(n.Name, adapter.Name, StringComparison.Ordinal)
                                  || string.Equals(n.Id, adapter.Id, StringComparison.Ordinal));
        }
        if (nic is null && source is not null)
        {
            nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n =>
                n.GetIPProperties().UnicastAddresses.Any(a =>
                    a.Address.AddressFamily == AddressFamily.InterNetwork && a.Address.Equals(source)));
        }
        if (nic is null)
        {
            return null;
        }
        var macBytes = nic.GetPhysicalAddress()?.GetAddressBytes();
        if (macBytes is not { Length: 6 })
        {
            return null;
        }
        return LinuxArp.Resolve(destination, source, nic.Name, macBytes);
    }

    public bool AddAliasIp(AdapterInfo adapter, string aliasIp) =>
        RunIp("addr", $"add {aliasIp}/24 dev \"{adapter.Name}\"").ExitCode == 0;

    public bool RemoveAliasIp(string adapterName, string aliasIp)
    {
        // L'alias a été posé en /24 ; la suppression sans masque fonctionne aussi, on précise /24.
        var (exitCode, _) = RunIp("addr", $"del {aliasIp}/24 dev \"{adapterName}\"");
        return exitCode == 0;
    }

    /// <summary>SO_BINDTODEVICE (25) : bloque la socket sur l'interface — scopage strict du serveur DHCP.</summary>
    public void BindSocketToAdapter(Socket socket, AdapterInfo adapter)
    {
        try
        {
            var value = Encoding.ASCII.GetBytes(adapter.Name + '\0');
            socket.SetSocketOption(SocketOptionLevel.Socket, (SocketOptionName)25, value);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"SO_BINDTODEVICE({adapter.Name}) failed: {ex.Message}");
        }
    }

    public bool PacketCaptureAvailable()
    {
        try
        {
            // libpcap présent et au moins un device énumérable.
            return CaptureDeviceList.Instance.Count > 0;
        }
        catch
        {
            return false;
        }
    }

    public string? FindCaptureInstaller() => null; // Linux : libpcap est un paquet système, pas un installeur embarqué.

    public (bool Success, string Message) InstallCaptureDriver(string installerPath, bool silent) =>
        (false, Loc.Get("Pcap.InstallHint.Linux"));

    /// <summary>
    /// Installation de libpcap via le gestionnaire de paquets détecté (apt-get, dnf, yum,
    /// pacman, zypper, apk). Avec pkexec : exécution avec prompt graphique root.
    /// Sans pkexec : retourne la commande à lancer manuellement en sudo.
    /// </summary>
    public (bool Success, string Message) InstallCaptureDriverAuto()
    {
        var (pm, args) = DetectPackageManager();
        if (pm is null)
        {
            return (false, Loc.Get("Pcap.AutoInstall.NoPackageManager"));
        }
        var command = $"{pm} {args}";
        if (!CommandExists("pkexec"))
        {
            return (false, Loc.Fmt("Pcap.AutoInstall.NeedRoot", "sudo " + command));
        }
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "pkexec",
                Arguments = command,
                UseShellExecute = true,
            };
            using var process = Process.Start(psi);
            if (process is null)
            {
                return (false, Loc.Fmt("Pcap.AutoInstall.NeedRoot", "sudo " + command));
            }
            process.WaitForExit(600_000);
            bool ok = process.ExitCode == 0 && PacketCaptureAvailable();
            return ok
                ? (true, Loc.Get("Pcap.AutoInstall.Done"))
                : (false, Loc.Fmt("Pcap.AutoInstall.Failed", process.ExitCode));
        }
        catch (Exception ex)
        {
            return (false, Loc.Fmt("Pcap.AutoInstall.Failed", ex.Message));
        }
    }

    /// <summary>(pm, args) détecté pour installer libpcap ; (null, null) si aucun gestionnaire connu.</summary>
    private static (string?Pm, string?Args) DetectPackageManager()
    {
        if (CommandExists("apt-get")) return ("apt-get", "install -y libpcap0.8");
        if (CommandExists("dnf")) return ("dnf", "install -y libpcap");
        if (CommandExists("yum")) return ("yum", "install -y libpcap");
        if (CommandExists("pacman")) return ("pacman", "-S --noconfirm libpcap");
        if (CommandExists("zypper")) return ("zypper", "--non-interactive install libpcap");
        if (CommandExists("apk")) return ("apk", "add libpcap");
        return (null, null);
    }

    public string PacketCaptureInstallHintKey => "Pcap.InstallHint.Linux";

    public bool OpenUrl(string url)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "xdg-open",
                Arguments = $"\"{url}\"",
                UseShellExecute = false,
            };
            using var process = Process.Start(psi);
            return process is not null;
        }
        catch
        {
            return false;
        }
    }

    public FirewallRuleResult EnsureDhcpInboundUdp67Rule()
    {
        // Best-effort : détecte un pare-feu actif (ufw, nftables, firewalld) et avertit
        // s'il faut autoriser l'UDP 67 entrant ; aucun pare-feu actif => OK.
        try
        {
            if (CommandExists("ufw"))
            {
                var (code, output) = Run("ufw", "status");
                if (code == 0 && output.Contains("active", StringComparison.OrdinalIgnoreCase)
                    && !output.Contains("inactive", StringComparison.OrdinalIgnoreCase))
                {
                    return new FirewallRuleResult(false, Loc.Get("Dhcp.FirewallLinuxWarnUfw"));
                }
            }
            if (CommandExists("nft"))
            {
                var (code, output) = Run("nft", "list ruleset");
                if (code == 0 && !string.IsNullOrWhiteSpace(output))
                {
                    return new FirewallRuleResult(false, Loc.Get("Dhcp.FirewallLinuxWarnNft"));
                }
            }
            if (CommandExists("firewall-cmd"))
            {
                var (code, output) = Run("firewall-cmd", "--state");
                if (code == 0 && output.Contains("running", StringComparison.OrdinalIgnoreCase))
                {
                    return new FirewallRuleResult(false, Loc.Get("Dhcp.FirewallLinuxWarnFirewalld"));
                }
            }
            return new FirewallRuleResult(true, Loc.Get("Dhcp.FirewallLinuxOk"));
        }
        catch (Exception ex)
        {
            return new FirewallRuleResult(false, Loc.Fmt("Dhcp.FirewallCheckFailed", ex.Message));
        }
    }

    private static bool CommandExists(string command)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(':'))
        {
            try
            {
                if (File.Exists(Path.Combine(dir, command)))
                {
                    return true;
                }
            }
            catch
            {
                // ignore
            }
        }
        return false;
    }

    private static (int ExitCode, string Output) RunIp(string noun, string args) => Run("ip", $"{noun} {args}");

    private static (int ExitCode, string Output) Run(string fileName, string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            using var process = Process.Start(psi);
            if (process is null)
            {
                return (-1, "");
            }
            string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            process.WaitForExit(15_000);
            return (process.ExitCode, output);
        }
        catch
        {
            return (-1, "");
        }
    }
}
