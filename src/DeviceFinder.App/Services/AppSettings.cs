using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeviceFinder.App.Services;

/// <summary>IP alias posée sur une carte par l'application (pour tracer et nettoyer).</summary>
public sealed class AliasRecord
{
    public string? AdapterId { get; set; }
    public string? AdapterName { get; set; }
    public string? Ip { get; set; }
    public DateTime? AddedUtc { get; set; }
    public string? DeviceMac { get; set; }
}

/// <summary>
/// Paramètres d'application persistés dans %APPDATA%\DeviceFinder\settings.json.
/// </summary>
public sealed class AppSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    public string? SelectedAdapterId { get; set; }

    /// <summary>Étape 3 : navigateur intégré WebView2. À cette étape : navigateur externe.</summary>
    public bool UseInternalBrowser { get; set; }

    /// <summary>IP alias posées par l'application (identifiables, nettoyables).</summary>
    public List<AliasRecord> Aliases { get; set; } = new();

    [JsonIgnore] public static string DirectoryPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeviceFinder");

    [JsonIgnore] public static string FilePath => Path.Combine(DirectoryPath, "settings.json");

    public static AppSettings LoadOrDefault()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Settings: échec du chargement : {ex.Message}");
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Settings: échec de la sauvegarde : {ex.Message}");
        }
    }
}
