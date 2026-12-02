namespace DeviceFinder.Core.Platform;

/// <summary>Accès au <see cref="IPlatformOs"/> de la machine courante (détection automatique).</summary>
public static class PlatformOs
{
    private static readonly Lazy<IPlatformOs> _current = new(() =>
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowsPlatformOs();
        }
        if (OperatingSystem.IsLinux())
        {
            return new LinuxPlatformOs();
        }
        throw new PlatformNotSupportedException("Device Finder ne cible que Windows et Linux.");
    });

    public static IPlatformOs Current => _current.Value;
}
