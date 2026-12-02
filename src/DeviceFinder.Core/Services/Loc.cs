using System.Globalization;

namespace DeviceFinder.Core.Services;

/// <summary>
/// Localisation de l'application (fr-FR, en-US). Mécanisme zéro dépendance,
/// cross-platform : la table active est fournie par l'UI (chaque shell — WPF,
/// Avalonia — pousse son dictionnaire de ressources XAML via <see cref="SetTable"/>),
/// ce qui permet la bascule À CHAUD dans les deux UI :
/// - les textes de l'UI portent des {DynamicResource} pointant dans le dictionnaire
///   de la langue active, échangé par le shell de l'UI ;
/// - les chaînes construites en code (barre de statut, messages de services,
///   boîtes de dialogue) passent par <see cref="Get"/>/<see cref="Fmt"/>, servis
///   par la table poussée par l'UI — une seule source de vérité par langue et par clé.
/// Langue par défaut : celle de l'OS (premier lancement) ; le choix est ensuite
/// persisté dans les paramètres (« auto » tant que l'utilisateur n'a pas choisi).
/// La table est immuable après chargement : les threads de fond (capture ARP,
/// serveur DHCP) la lisent sans verrou.
/// </summary>
public static class Loc
{
    public const string French = "fr-FR";
    public const string English = "en-US";

    /// <summary>Clé de réglage « suit la langue de l'OS ».</summary>
    public const string Auto = "auto";

    /// <summary>Table de la langue active (remplacée atomiquement au changement).</summary>
    private static volatile IReadOnlyDictionary<string, string> _table = new Dictionary<string, string>();

    /// <summary>Langue d'interface affichée (« fr-FR » ou « en-US »).</summary>
    public static string Current { get; private set; } = French;

    /// <summary>Levé après un changement effectif de langue (table déjà à jour).</summary>
    public static event Action? LanguageChanged;

    public static bool IsLanguageCode(string? code) => code is French or English;

    /// <summary>Langue d'interface de l'OS : français → fr-FR, toute autre → en-US.</summary>
    public static string DetectSystemLanguage() =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fr" ? French : English;

    /// <summary>
    /// Résout le réglage persisté vers un code de langue : « auto » (défaut) suit
    /// la langue de l'OS, sinon le choix explicite (toute valeur inconnue retombe
    /// sur la langue de l'OS — jamais de langue inexistante).
    /// </summary>
    public static string Resolve(string? setting) =>
        IsLanguageCode(setting) ? setting! : DetectSystemLanguage();

    /// <summary>
    /// Installe la table de la langue active. Appelé par le shell de l'UI au démarrage
    /// et à chaque bascule (après avoir échangé son propre dictionnaire de ressources).
    /// </summary>
    public static void SetTable(string code, IReadOnlyDictionary<string, string> table)
    {
        _table = table;
        bool changed = Current != code;
        Current = code;
        if (changed)
        {
            LanguageChanged?.Invoke();
        }
    }

    /// <summary>
    /// Texte de la langue active pour cette clé. Repli sur la clé elle-même : une
    /// clé manquante reste visible en UI (repérable à la relecture) au lieu
    /// d'afficher une chaîne vide.
    /// </summary>
    public static string Get(string key)
    {
        var table = _table;
        return table.TryGetValue(key, out var value) && !string.IsNullOrEmpty(value) ? value : key;
    }

    /// <summary>Texte mis en forme : {0}, {1}… remplacés par les arguments fournis.</summary>
    public static string Fmt(string key, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, Get(key), args);
}
