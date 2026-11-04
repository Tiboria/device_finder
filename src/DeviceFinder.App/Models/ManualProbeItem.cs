namespace DeviceFinder.App.Models;

/// <summary>Ligne de résultat du mode « IP manuelle » (affichage, sans notification).</summary>
public sealed class ManualProbeItem
{
    public required string Ip { get; init; }
    public string Mac { get; init; } = "—";
    public string Vendor { get; init; } = "—";
    public required string Status { get; init; }
}
