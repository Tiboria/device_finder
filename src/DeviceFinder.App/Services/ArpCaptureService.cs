using PacketDotNet;
using SharpPcap;

namespace DeviceFinder.App.Services;

/// <summary>
/// Capture des trames ARP sur la carte sélectionnée (Npcap via SharpPcap, mode promiscuous).
/// Toute trame ARP émise par l'équipement — probe de passerelle, ARP gratuit, réponse à un
/// scan — révèle sa MAC et son IP source dans l'en-tête ARP, quel que soit son sous-réseau.
/// C'est le mécanisme de référence pour les équipements en IP fixe.
/// </summary>
public sealed class ArpCaptureService : IDisposable
{
    private ICaptureDevice? _device;
    private string? _selfMac;

    /// <summary>(MAC au format AA:BB:CC:DD:EE:FF, IP source du champ sender ARP).</summary>
    public event Action<string, string>? DeviceObservation;

    public bool IsRunning { get; private set; }
    public string? LastError { get; private set; }

    public bool Start(AdapterInfo adapter)
    {
        Stop();
        _selfMac = adapter.Mac;
        try
        {
            // Le nom de device Npcap est du type \Device\NPF_{GUID}, où {GUID} est l'Id de la carte.
            foreach (var candidate in CaptureDeviceList.Instance)
            {
                if (candidate.Name is not null
                    && candidate.Name.Contains(adapter.Id, StringComparison.OrdinalIgnoreCase))
                {
                    _device = candidate;
                    break;
                }
            }
            if (_device is null)
            {
                LastError = $"Aucun handle de capture trouvé pour la carte « {adapter.Name} »";
                IsRunning = false;
                return false;
            }

            _device.Open(DeviceModes.Promiscuous);
            _device.Filter = "arp";
            _device.OnPacketArrival += OnPacketArrival;
            _device.StartCapture();
            IsRunning = true;
            LastError = null;
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            IsRunning = false;
            Stop();
            return false;
        }
    }

    public void Stop()
    {
        var device = _device;
        _device = null;
        if (device is null)
        {
            IsRunning = false;
            return;
        }
        try
        {
            if (IsRunning)
            {
                device.StopCapture();
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"ARP: StopCapture : {ex.Message}");
        }
        try
        {
            device.Close();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"ARP: Close : {ex.Message}");
        }
        IsRunning = false;
    }

    public void Dispose() => Stop();

    private void OnPacketArrival(object? sender, PacketCapture args)
    {
        try
        {
            var raw = args.GetPacket();
            var packet = Packet.ParsePacket(raw.LinkLayerType, raw.Data);
            var arp = packet.Extract<ArpPacket>();
            if (arp?.SenderHardwareAddress is null)
            {
                return;
            }
            var macBytes = arp.SenderHardwareAddress.GetAddressBytes();
            if (macBytes.Length != 6 || macBytes.All(b => b == 0x00))
            {
                return;
            }
            var mac = SendArpResolver.FormatMac(arp.SenderHardwareAddress);
            if (_selfMac is not null && string.Equals(mac, _selfMac, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            var ip = arp.SenderProtocolAddress?.ToString();
            if (string.IsNullOrEmpty(ip))
            {
                return;
            }
            DeviceObservation?.Invoke(mac, ip);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"ARP: paquet ignoré : {ex.Message}");
        }
    }
}
