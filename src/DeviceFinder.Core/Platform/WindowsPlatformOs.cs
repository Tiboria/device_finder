using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using DeviceFinder.Core.Services;
using Microsoft.Win32;

namespace DeviceFinder.Core.Platform;

/// <summary>
/// Implémentation Windows : P/Invoke iphlpapi (SendARP, GetAdapterIndex), netsh
/// (alias IP, règle pare-feu), registre (détection Npcap), installeur Npcap
/// embarqué dans l'assembly d'entrée, élévation UAC (requireAdministrator).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsPlatformOs : IPlatformOs
{
    public string OsName => "Windows";

    public string ConfigDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeviceFinder");

    public bool IsElevated
    {
        get
        {
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }
    }

    public string PrivilegesHintKey => "Privileges.NeededWindows";

    public int IpPktInfoOption => 19; // IP_PKTINFO (Windows)

    public uint GetIfIndex(string adapterId)
    {
        try
        {
            var name = (adapterId ?? "").Trim().Trim('{', '}');
            if (name.Length > 0 && GetAdapterIndex(name, out var index) == 0)
            {
                return index;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"GetIfIndex({adapterId}) failed: {ex.Message}");
        }
        return 0;
    }

    [DllImport("iphlpapi.dll", CharSet = CharSet.Unicode)]
    private static extern int GetAdapterIndex(string adapterName, out uint ifIndex);

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern int SendARP(uint destinationIp, uint sourceIp, byte[] macAddress, ref int physicalAddressLength);

    public string? CaptureDeviceNameFor(AdapterInfo adapter)
    {
        var guid = adapter.Id.Trim().Trim('{', '}');
        return "\\\\Device\\\\NPF_{" + guid + "}";
    }

    public bool CaptureDeviceNameMatches(string candidateName, AdapterInfo adapter)
    {
        // Le nom de device Npcap est \\Device\\NPF_{GUID} : on compare sur le GUID nu.
        var guid = adapter.Id.Trim().Trim('{', '}');
        return candidateName.Contains(guid, StringComparison.OrdinalIgnoreCase);
    }

    public PhysicalAddress? SendArp(IPAddress destination, IPAddress? source, AdapterInfo? adapter)
    {
        if (destination.AddressFamily != AddressFamily.InterNetwork)
        {
            return null;
        }
        var destBytes = destination.GetAddressBytes();
        uint dest = (uint)(destBytes[0] | (destBytes[1] << 8) | (destBytes[2] << 16) | (destBytes[3] << 24));

        uint src = 0;
        if (source is not null && source.AddressFamily == AddressFamily.InterNetwork)
        {
            var srcBytes = source.GetAddressBytes();
            src = (uint)(srcBytes[0] | (srcBytes[1] << 8) | (srcBytes[2] << 16) | (srcBytes[3] << 24));
        }

        var mac = new byte[6];
        int len = mac.Length;
        int result = SendARP(dest, src, mac, ref len);
        if (result == 0 && len == 6 && mac.Any(b => b != 0))
        {
            return new PhysicalAddress(mac);
        }
        return null;
    }

    public bool AddAliasIp(AdapterInfo adapter, string aliasIp) =>
        RunNetsh($"interface ipv4 add address name=\"{adapter.Name}\" address={aliasIp} mask=255.255.255.0 store=active").ExitCode == 0;

    public bool RemoveAliasIp(string adapterName, string aliasIp)
    {
        // On tente la suppression active et persistante pour couvrir les résidus éventuels.
        RunNetsh($"interface ipv4 delete address name=\"{adapterName}\" address={aliasIp} store=active");
        var (exitCode, _) = RunNetsh($"interface ipv4 delete address name=\"{adapterName}\" address={aliasIp} store=persistent");
        return exitCode == 0;
    }

    public void BindSocketToAdapter(Socket socket, AdapterInfo adapter)
    {
        // Pas d'équivalent nécessaire : le ciblage repose sur le scopage des réponses
        // (sous-réseau du pool inexistant ailleurs) et l'IP_PKTINFO.
    }

    public bool PacketCaptureAvailable()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\npcap");
            if (key is not null)
            {
                return true;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Npcap: registry access failed: {ex.Message}");
        }
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "Npcap");
            return File.Exists(Path.Combine(dir, "wpcap.dll"));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Nom de la ressource embarquée contenant l'installeur Npcap (assembly d'entrée).</summary>
    public const string EmbeddedInstallerResourceName = "DeviceFinder.Resources.npcap-1.88.exe";

    public string? FindCaptureInstaller()
    {
        // 1) Ressource embarquée dans l'exécutable (assembly d'entrée : DeviceFinder.App).
        try
        {
            var assembly = Assembly.GetEntryAssembly();
            using var stream = assembly?.GetManifestResourceStream(EmbeddedInstallerResourceName);
            if (stream is not null)
            {
                var dir = Path.Combine(Path.GetTempPath(), "DeviceFinder");
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, "npcap-1.88.exe");
                using var file = File.Create(path);
                stream.CopyTo(file);
                return path;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Npcap: embedded resource extraction failed: {ex.Message}");
        }
        // 2) Fichier livré à côté de l'exécutable.
        var baseDir = AppContext.BaseDirectory;
        var directories = new[] { baseDir, Path.Combine(baseDir, "redist"), Path.Combine(baseDir, "Npcap") };
        foreach (var dir in directories)
        {
            try
            {
                if (!Directory.Exists(dir))
                {
                    continue;
                }
                var exe = Directory.EnumerateFiles(dir, "npcap*.exe")
                    .OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();
                if (exe is not null)
                {
                    return exe;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Npcap: installer lookup failed in {dir}: {ex.Message}");
            }
        }
        return null;
    }

    public (bool Success, string Message) InstallCaptureDriver(string installerPath, bool silent)
    {
        if (!File.Exists(installerPath))
        {
            return (false, Loc.Fmt("Npcap.InstallerNotFound", installerPath));
        }
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = installerPath,
                Arguments = silent ? "/S" : "",
                UseShellExecute = true,
                CreateNoWindow = false,
            };
            using var process = Process.Start(psi);
            if (process is null)
            {
                return (false, Loc.Get("Npcap.CannotLaunch"));
            }
            if (!process.WaitForExit(900_000))
            {
                return (false, Loc.Fmt("Npcap.Timeout", 900));
            }
            if (process.ExitCode != 0)
            {
                return (false, Loc.Fmt("Npcap.ExitCode", process.ExitCode));
            }
            return PacketCaptureAvailable()
                ? (true, Loc.Get("Npcap.Installed"))
                : (false, Loc.Get("Npcap.NotInstalledAfter"));
        }
        catch (Exception ex)
        {
            return (false, Loc.Fmt("Npcap.InstallFailed", ex.Message));
        }
    }

    public string PacketCaptureInstallHintKey => "Npcap.BannerHowTo";

    public (bool Success, string Message) InstallCaptureDriverAuto()
    {
        var installer = FindCaptureInstaller();
        if (installer is null)
        {
            return (false, Loc.Get("Pcap.NoInstaller"));
        }
        return InstallCaptureDriver(installer, silent: false);
    }

    public bool OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            return true;
        }
        catch
        {
            return false;
        }
    }

    // ---------------------------------------------------------------- Pare-feu (UDP 67 entrant)

    // Nom de règle NEUTRE EN LANGUE (identique fr/en) : recréée à chaque activation.
    private const string FirewallRuleName = "Device Finder DHCP (UDP 67)";

    /// <summary>Noms historiques de la règle, supprimés à chaque activation (migrations).</summary>
    private static readonly string[] LegacyFirewallRuleNames =
    {
        "Device Finder — DHCP entrant UDP 67",
    };

    public FirewallRuleResult EnsureDhcpInboundUdp67Rule()
    {
        foreach (var name in LegacyFirewallRuleNames.Prepend(FirewallRuleName))
        {
            RunNetsh($"advfirewall firewall delete rule name=\"{name}\"");
        }

        var program = Environment.ProcessPath;
        var add = "advfirewall firewall add rule " +
            $"name=\"{FirewallRuleName}\" dir=in action=allow protocol=UDP localport=67 profile=any";
        if (!string.IsNullOrEmpty(program))
        {
            add += $" program=\"{program}\"";
        }
        var (code, output) = RunNetsh(add);
        if (code == 0)
        {
            return new FirewallRuleResult(true, Loc.Get("Dhcp.FirewallOk"));
        }
        return new FirewallRuleResult(false, Loc.Fmt("Dhcp.FirewallManual", TrimOutput(output)));
    }

    private static (int ExitCode, string Output) RunNetsh(string arguments)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "netsh",
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Cannot start netsh.");
        string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit(15_000);
        return (process.ExitCode, output);
    }

    private static string TrimOutput(string output)
    {
        var text = output.Replace("\r", "").Replace("\n", " ").Trim();
        return text.Length > 300 ? text[..300] : text;
    }
}
