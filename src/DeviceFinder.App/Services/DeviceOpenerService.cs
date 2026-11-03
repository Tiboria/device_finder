using System.Diagnostics;
using DeviceFinder.App.Models;

namespace DeviceFinder.App.Services;

public enum OpenOutcome
{
    OpenedDirect,
    OpenedAfterAlias,
    Failed,
    Cancelled,
}

public sealed record OpenResult(OpenOutcome Outcome, string? Url = null, string? AliasIp = null, string? Message = null)
{
    public static OpenResult Ok(OpenOutcome outcome, string url, string? aliasIp = null, string? message = null) =>
        new(outcome, url, aliasIp, message);
}

/// <summary>
/// Ouverture de la page web d'administration d'un device en un clic :
/// - si le device est joignable : ouverture directe ;
/// - sinon : ajout automatique (sans confirmation) d'une IP alias dans le sous-réseau
///   du device sur la carte Ethernet sélectionnée, puis ouverture.
/// Seul un conflit de sous-réseau avec une autre carte active demande une confirmation.
/// </summary>
public sealed class DeviceOpenerService
{
    private readonly AliasIpService _aliasService;

    public DeviceOpenerService(AliasIpService aliasService)
    {
        _aliasService = aliasService;
    }

    /// <param name="confirmSubnetConflict">Affiché à l'utilisateur ; retourne vrai pour continuer.</param>
    /// <param name="progress">Messages d'état affichés dans la barre de statut.</param>
    public async Task<OpenResult> OpenDeviceAsync(
        AdapterInfo adapter,
        Device device,
        Func<string, bool> confirmSubnetConflict,
        Action<string>? progress = null)
    {
        if (device.CurrentIp is null)
        {
            return new OpenResult(OpenOutcome.Failed, Message: "IP inconnue pour ce device — laissez la détection continuer.");
        }
        var deviceIp = device.CurrentIp;
        progress?.Invoke($"Test de joignabilité de {deviceIp}…");
        bool reachable = await ReachabilityMonitor.PingAsync(deviceIp, 900);

        string? aliasIp = null;
        if (!reachable)
        {
            aliasIp = AliasIpService.FindFreeAliasIp(deviceIp, adapter.PrimaryIpv4);
            if (aliasIp is null)
            {
                return new OpenResult(OpenOutcome.Failed,
                    Message: $"Aucune adresse libre trouvée dans le /24 de {deviceIp} (plage .100–.199).");
            }
            if (NetworkAdapterService.HasSubnetConflictOnOtherAdapter(adapter.Id, System.Net.IPAddress.Parse(deviceIp), out var conflict))
            {
                bool go = confirmSubnetConflict(
                    $"Conflit de sous-réseau détecté :\n{conflict}\n\n" +
                    $"Ajouter quand même l'adresse temporaire {aliasIp} sur « {adapter.Name} » ?");
                if (!go)
                {
                    return new OpenResult(OpenOutcome.Cancelled);
                }
            }

            progress?.Invoke($"Ajout de l'adresse temporaire {aliasIp} sur « {adapter.Name} »…");
            if (!_aliasService.AddAlias(adapter, aliasIp, device.Mac))
            {
                return new OpenResult(OpenOutcome.Failed, Message: $"Échec de l'ajout de l'IP alias {aliasIp}.");
            }

            // Laisser le stack ARP/ping prendre en compte l'alias, puis re-tester.
            for (int attempt = 0; attempt < 10; attempt++)
            {
                progress?.Invoke($"Device non encore joignable, nouvel essai ({attempt + 1}/10)…");
                if (await ReachabilityMonitor.PingAsync(deviceIp, 900))
                {
                    reachable = true;
                    break;
                }
                await Task.Delay(700);
            }
        }

        var url = $"http://{deviceIp}/";
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            return new OpenResult(OpenOutcome.Failed, Message: $"Impossible d'ouvrir le navigateur : {ex.Message}");
        }

        return reachable
            ? new OpenResult(OpenOutcome.OpenedDirect, Url: url)
            : new OpenResult(OpenOutcome.OpenedAfterAlias, Url: url, AliasIp: aliasIp,
                Message: $"Page ouverte via l'alias {aliasIp} (le device ne répond toujours pas au ping : page peut-être lente ou sur un autre port).");
    }
}
