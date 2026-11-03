using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;

namespace DeviceFinder.App.Services;

/// <summary>
/// Gestion des IP alias posées par l'application sur la carte Ethernet sélectionnée :
/// ajout via netsh (store=active : jamais persistant), traçabilité dans les paramètres,
/// suppression. Aucune autre carte n'est jamais modifiée.
/// </summary>
public sealed class AliasIpService
{
    private readonly AppSettings _settings;
    private readonly object _gate = new();

    public AliasIpService(AppSettings settings)
    {
        _settings = settings;
    }

    public event Action<string>? StatusMessage;

    /// <summary>
    /// Trouve la première adresse libre du /24 du device en partant de .100.
    /// « Libre » = personne ne répond à un SendARP sur cette adresse, et ce n'est pas l'IP du device.
    /// </summary>
    public static string? FindFreeAliasIp(string deviceIp, IPAddress? sourceIp = null)
    {
        if (!IPAddress.TryParse(deviceIp, out var device))
        {
            return null;
        }
        var bytes = device.GetAddressBytes();
        for (int host = 100; host <= 199; host++)
        {
            bytes[3] = (byte)host;
            var candidate = new IPAddress(bytes);
            if (candidate.Equals(device))
            {
                continue;
            }
            var resident = SendArpResolver.TryResolve(candidate, sourceIp);
            if (resident is null)
            {
                return candidate.ToString();
            }
        }
        return null;
    }

    /// <summary>Ajoute une IP alias (store=active) sur la carte sélectionnée et la trace dans les paramètres.</summary>
    public bool AddAlias(AdapterInfo adapter, string aliasIp, string? deviceMac = null)
    {
        var args = $"interface ipv4 add address name=\"{adapter.Name}\" address={aliasIp} mask=255.255.255.0 store=active";
        var (exitCode, output) = RunNetsh(args);
        if (exitCode != 0)
        {
            StatusMessage?.Invoke($"netsh a échoué (code {exitCode}) : {TrimOutput(output)}");
            return false;
        }
        lock (_gate)
        {
            _settings.Aliases.Add(new AliasRecord
            {
                AdapterId = adapter.Id,
                AdapterName = adapter.Name,
                Ip = aliasIp,
                AddedUtc = DateTime.UtcNow,
                DeviceMac = deviceMac,
            });
            _settings.Save();
        }
        return true;
    }

    /// <summary>Supprime une IP alias (toutes cartes confondues : utilisé au nettoyage).</summary>
    public bool RemoveAlias(AliasRecord record)
    {
        if (string.IsNullOrEmpty(record.AdapterName) || string.IsNullOrEmpty(record.Ip))
        {
            return false;
        }
        // On tente la suppression active et persistante pour couvrir les résidus éventuels.
        RunNetsh($"interface ipv4 delete address name=\"{record.AdapterName}\" address={record.Ip} store=active");
        var (exitCode, output) = RunNetsh(
            $"interface ipv4 delete address name=\"{record.AdapterName}\" address={record.Ip} store=persistent");
        bool success = exitCode == 0;
        if (!success)
        {
            // Une adresse ajoutée en store=active peut ne pas exister en store=persistent : pas une erreur.
            StatusMessage?.Invoke($"Suppression de l'alias {record.Ip} : {TrimOutput(output)}");
        }
        return true;
    }

    /// <summary>Supprime toutes les IP alias tracées et vide la liste.</summary>
    public void RemoveAllAliases()
    {
        List<AliasRecord> records;
        lock (_gate)
        {
            records = _settings.Aliases.ToList();
        }
        foreach (var record in records)
        {
            try
            {
                RemoveAlias(record);
            }
            catch (Exception ex)
            {
                StatusMessage?.Invoke($"Échec de la suppression de l'alias {record.Ip} : {ex.Message}");
            }
        }
        lock (_gate)
        {
            _settings.Aliases.Clear();
            _settings.Save();
        }
    }

    public IReadOnlyList<AliasRecord> GetAliases()
    {
        lock (_gate)
        {
            return _settings.Aliases.ToList();
        }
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
            ?? throw new InvalidOperationException("Impossible de lancer netsh.");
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
