using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using DeviceFinder.Core.Platform;

namespace DeviceFinder.Core.Services;

/// <summary>Résultat de la garantie d'un alias sur un sous-réseau.</summary>
/// <param name="Ok">Un alias est disponible dans le /24 (posé ou déjà existant).</param>
/// <param name="Cancelled">L'utilisateur a refusé de continuer (conflit de sous-réseau).</param>
/// <param name="AliasIp">L'adresse alias, si Ok.</param>
/// <param name="Message">Message d'état ou d'erreur.</param>
public sealed record AliasEnsureResult(bool Ok, bool Cancelled, string? AliasIp, string? Message);

/// <summary>
/// Gestion des IP alias posées par l'application sur la carte Ethernet sélectionnée :
/// ajout via la couche platform (netsh store=active sous Windows, « ip addr add » sous
/// Linux : jamais persistant) avec vérification que l'adresse est bien active après
/// pose (conflit DAD détecté par l'OS => retrait et candidat suivant), traçabilité
/// dans les paramètres, suppression. Aucune autre carte n'est modifiée.
/// </summary>
public sealed class AliasIpService
{
    private const int MaxAliasAttempts = 5;
    private readonly AppSettings _settings;
    private readonly object _gate = new();

    /// <summary>
    /// Marqueur tracé dans <see cref="AliasRecord.DeviceMac"/> pour l'adresse IP du
    /// mini-serveur DHCP posée sur la carte : l'alias reste identifiable et supprimable
    /// séparément (à la désactivation du serveur), tout en étant couvert par le
    /// nettoyage global à la fermeture.
    /// </summary>
    public const string DhcpMarkerMac = "dhcp-serveur";

    public AliasIpService(AppSettings settings)
    {
        _settings = settings;
    }

    public event Action<string>? StatusMessage;

    /// <summary>
    /// Trouve la première adresse libre du /24 de deviceIp en partant de .100.
    /// « Libre » = personne ne répond à une requête ARP sur cette adresse (émise
    /// sur la carte sélectionnée), ce n'est pas l'IP du device, pas une IP locale
    /// du PC et pas un candidat déjà essayé.
    /// </summary>
    public static string? FindFreeAliasIp(string deviceIp, IPAddress? sourceIp = null, ISet<string>? exclude = null, AdapterInfo? adapter = null)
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
            var text = candidate.ToString();
            if (candidate.Equals(device))
            {
                continue;
            }
            if (exclude is not null && exclude.Contains(text))
            {
                continue;
            }
            if (LocalHostFilter.IsLocalIp(text))
            {
                continue;
            }
            var resident = SendArpResolver.TryResolve(candidate, sourceIp, adapter);
            if (resident is null)
            {
                return text;
            }
        }
        return null;
    }

    /// <summary>Alias déjà posé (tracé) dans le /24 de l'IP donnée, ou null.</summary>
    public AliasRecord? FindExistingAliasInSubnet(string targetIp)
    {
        if (!IPAddress.TryParse(targetIp, out var target))
        {
            return null;
        }
        var targetNet = NetworkAdapterService.ToUint(target) & NetworkAdapterService.MaskFromPrefix(24);
        lock (_gate)
        {
            return _settings.Aliases.FirstOrDefault(record =>
                IPAddress.TryParse(record.Ip, out var ip)
                && (NetworkAdapterService.ToUint(ip) & NetworkAdapterService.MaskFromPrefix(24)) == targetNet);
        }
    }

    /// <summary>
    /// Garantit qu'une IP alias existe sur la carte dans le /24 de targetIp :
    /// - réutilise un alias déjà posé dans ce /24 (double-clic idempotent) ;
    /// - sinon vérifie par SendARP que le candidat est libre, le pose, puis vérifie
    ///   qu'il est bien actif sur la carte (conflit Windows) ; en cas de refus,
    ///   retire l'alias et essaie le candidat suivant.
    /// </summary>
    public async Task<AliasEnsureResult> EnsureAliasForSubnetAsync(
        AdapterInfo adapter,
        string targetIp,
        string? deviceMac,
        Func<string, Task<bool>> confirmSubnetConflict,
        Action<string>? progress = null)
    {
        var existing = FindExistingAliasInSubnet(targetIp);
        if (existing is not null)
        {
            progress?.Invoke(Loc.Fmt("Alias.Reused", existing.Ip, adapter.Name));
            return new AliasEnsureResult(true, false, existing.Ip, null);
        }

        if (NetworkAdapterService.HasSubnetConflictOnOtherAdapter(adapter.Id, IPAddress.Parse(targetIp), out var conflict))
        {
            bool go = await confirmSubnetConflict(
                Loc.Fmt("Conflict.AliasConfirm", conflict, targetIp, adapter.Name));
            if (!go)
            {
                return new AliasEnsureResult(false, true, null, null);
            }
        }

        var tried = new HashSet<string>();
        for (int attempt = 1; attempt <= MaxAliasAttempts; attempt++)
        {
            var candidate = FindFreeAliasIp(targetIp, adapter.PrimaryIpv4, tried, adapter);
            if (candidate is null)
            {
                return new AliasEnsureResult(false, false, null,
                    Loc.Fmt("Alias.NoFreeAddress", targetIp));
            }
            tried.Add(candidate);
            progress?.Invoke(Loc.Fmt("Alias.Adding", candidate, adapter.Name));
            if (AddAlias(adapter, candidate, deviceMac, verify: true))
            {
                return new AliasEnsureResult(true, false, candidate, null);
            }
            progress?.Invoke(
                Loc.Fmt("Alias.RejectedByOs", candidate, attempt + 1, MaxAliasAttempts));
        }
        return new AliasEnsureResult(false, false, null,
            Loc.Get("Alias.EnsureFailed"));
    }

    /// <summary>
    /// Ajoute une IP alias (/24, jamais persistante : store=active Windows / ip addr Linux)
    /// sur la carte sélectionnée et la trace dans les paramètres. Avec
    /// <paramref name="verify"/> : vérifie après un court délai que l'adresse est bien
    /// active sur la carte ; si l'OS l'a refusée (adresse en double détectée par DAD),
    /// retire l'alias et échoue proprement.
    /// </summary>
    public bool AddAlias(AdapterInfo adapter, string aliasIp, string? deviceMac = null, bool verify = false)
    {
        if (!PlatformOs.Current.AddAliasIp(adapter, aliasIp))
        {
            StatusMessage?.Invoke(Loc.Fmt("Alias.AddFailed", aliasIp, adapter.Name));
            return false;
        }

        if (verify)
        {
            // Vérification DAD (Duplicate Address Detection) : l'OS peut accepter la
            // commande puis invalider l'adresse (doublon détecté sur le lien).
            // On attend que l'état se stabilise : Duplicate => retrait et candidat suivant.
            const int maxWaitMs = 4000;
            bool duplicate = false;
            bool present = false;
            for (int waited = 0; waited < maxWaitMs; waited += 250)
            {
                Thread.Sleep(250);
                switch (GetAddressState(adapter.Id, aliasIp))
                {
                    case AddressState.Active:
                        present = true;
                        break;
                    case AddressState.Duplicate:
                        duplicate = true;
                        break;
                    case AddressState.Tentative:
                    case AddressState.Absent:
                        present = false;
                        break;
                }
                if (present || duplicate)
                {
                    break;
                }
            }
            // Toujours Tentative après le délai maximal (lien muet, DAD sans conclusion) :
            // on garde l'adresse — seul un doublon explicite ou une absence est bloquant.
            if (!present && !duplicate && GetAddressState(adapter.Id, aliasIp) == AddressState.Tentative)
            {
                present = true;
            }
            if (duplicate || !present)
            {
                // L'adresse est refusée, en doublon ou introuvable sur la carte :
                // nettoyage et essai avec le candidat suivant.
                PlatformOs.Current.RemoveAliasIp(adapter.Name, aliasIp);
                StatusMessage?.Invoke(duplicate
                    ? Loc.Fmt("Alias.DuplicateDetected", aliasIp)
                    : Loc.Fmt("Alias.NotActivated", aliasIp));
                return false;
            }
            LocalHostFilter.Refresh();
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
        // La suppression est idempotente côté platform (active + persistante Windows,
        // ip addr del Linux) : un alias déjà absent n'est pas une erreur.
        if (!PlatformOs.Current.RemoveAliasIp(record.AdapterName, record.Ip))
        {
            StatusMessage?.Invoke(Loc.Fmt("Alias.RemoveFailed", record.Ip, record.AdapterName));
        }
        LocalHostFilter.Refresh();
        return true;
    }

    /// <summary>Supprime toutes les IP alias tracées et vide la liste.</summary>
    public void RemoveAllAliases()
    {
        lock (_gate)
        {
            foreach (var record in _settings.Aliases.ToList())
            {
                try
                {
                    RemoveAlias(record);
                }
                catch (Exception ex)
                {
                    StatusMessage?.Invoke(Loc.Fmt("Alias.DeleteFailed", record.Ip, ex.Message));
                }
            }
            _settings.Aliases.Clear();
            _settings.Save();
        }
    }

    /// <summary>
    /// Supprime uniquement les IP alias tracées portant ce marqueur (ex. l'adresse du
    /// mini-serveur DHCP), sans toucher aux alias posés pour des devices.
    /// </summary>
    public void RemoveAliasesWithMac(string markerMac)
    {
        List<AliasRecord> records;
        lock (_gate)
        {
            records = _settings.Aliases
                .Where(r => string.Equals(r.DeviceMac, markerMac, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
        foreach (var record in records)
        {
            try
            {
                RemoveAlias(record);
            }
            catch (Exception ex)
            {
                StatusMessage?.Invoke(Loc.Fmt("Alias.DeleteFailed", record.Ip, ex.Message));
            }
        }
        lock (_gate)
        {
            _settings.Aliases.RemoveAll(r =>
                string.Equals(r.DeviceMac, markerMac, StringComparison.OrdinalIgnoreCase));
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

    private enum AddressState
    {
        Absent,
        Tentative,
        Active,
        Duplicate,
    }

    /// <summary>
    /// État DAD d'une adresse sur une carte : Absent (non configurée),
    /// Tentative (DAD en cours), Active (DAD réussi), Duplicate (conflit détecté par Windows).
    /// </summary>
    private static AddressState GetAddressState(string adapterId, string ip)
    {
        try
        {
            var nic = NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(n => n.Id == adapterId);
            if (nic is null)
            {
                return AddressState.Absent;
            }
            var address = nic.GetIPProperties().UnicastAddresses
                .FirstOrDefault(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
                          && a.Address.ToString() == ip);
            if (address is null)
            {
                return AddressState.Absent;
            }
            // DuplicateAddressDetectionState n'est renseigné que sous Windows : sous Linux,
            // la présence de l'adresse dans la liste unicast vaut activation (Active).
            var state = OperatingSystem.IsWindows()
                ? address.DuplicateAddressDetectionState
                : System.Net.NetworkInformation.DuplicateAddressDetectionState.Preferred;
            if (state == System.Net.NetworkInformation.DuplicateAddressDetectionState.Duplicate
                || state == System.Net.NetworkInformation.DuplicateAddressDetectionState.Invalid)
            {
                return AddressState.Duplicate;
            }
            if (state == System.Net.NetworkInformation.DuplicateAddressDetectionState.Tentative)
            {
                return AddressState.Tentative;
            }
            return AddressState.Active;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Alias: check of {ip} on {adapterId} failed: {ex.Message}");
            return AddressState.Absent;
        }
    }

    /// <summary>Vrai si l'adresse est actuellement configurée sur la carte donnée.</summary>
    private static bool IsAddressOnAdapter(string adapterId, string ip)
    {
        try
        {
            var nic = NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(n => n.Id == adapterId);
            if (nic is null)
            {
                return false;
            }
            return nic.GetIPProperties().UnicastAddresses
                .Any(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
                          && a.Address.ToString() == ip);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Alias: check of {ip} on {adapterId} failed: {ex.Message}");
            return false;
        }
    }

}
