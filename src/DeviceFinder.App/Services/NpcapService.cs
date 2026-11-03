using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace DeviceFinder.App.Services;

/// <summary>
/// Détection et installation guidée de Npcap.
/// Si Npcap est absent, la capture ARP est indisponible mais les autres mécanismes
/// de détection restent fonctionnels (dégradation propre, jamais de blocage).
/// </summary>
public static class NpcapService
{
    public static bool IsInstalled()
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
            Debug.WriteLine($"Npcap: accès registre échoué : {ex.Message}");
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

    /// <summary>Cherche l'installeur Npcap livré avec l'application (à côté de l'exécutable ou dans redist/).</summary>
    public static string? FindInstaller()
    {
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
                Debug.WriteLine($"Npcap: recherche installeur échouée dans {dir} : {ex.Message}");
            }
        }
        return null;
    }

    /// <summary>
    /// Installation silencieuse de Npcap (NSIS : option /S).
    /// L'option « install for Nmap-compatible mode » (winpcap-mode) n'est pas passée, donc désactivée.
    /// L'application est déjà élevée (requireAdministrator), aucun prompt UAC supplémentaire.
    /// </summary>
    public static (bool Success, string Message) InstallSilently(string installerPath, int timeoutSeconds = 180)
    {
        if (!File.Exists(installerPath))
        {
            return (false, $"Installeur introuvable : {installerPath}");
        }
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = installerPath,
                Arguments = "/S",
                UseShellExecute = true,
                CreateNoWindow = false,
            };
            using var process = Process.Start(psi);
            if (process is null)
            {
                return (false, "Impossible de lancer l'installeur Npcap.");
            }
            if (!process.WaitForExit(timeoutSeconds * 1000))
            {
                return (false, $"L'installation de Npcap n'a pas terminé en {timeoutSeconds} s.");
            }
            return IsInstalled()
                ? (true, "Npcap a été installé.")
                : (false, "L'installeur s'est terminé mais Npcap ne semble pas installé.");
        }
        catch (Exception ex)
        {
            return (false, $"Échec de l'installation de Npcap : {ex.Message}");
        }
    }
}
