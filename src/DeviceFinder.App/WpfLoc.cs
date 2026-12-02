using System.Windows;
using DeviceFinder.Core.Services;

namespace DeviceFinder.App;

/// <summary>
/// Pont WPF ↔ Core pour la localisation : charge le dictionnaire XAML de la langue
/// demandée, pousse son contenu dans <see cref="Loc"/> (table utilisée par le code des
/// services du Core) et échange le dictionnaire fusionné de l'application pour que tous
/// les {DynamicResource} de l'UI se réévaluent à chaud.
/// </summary>
public static class WpfLoc
{
    private const string DictionaryUriPrefix = "pack://application:,,,/Localization/Strings.";

    /// <summary>Applique la langue : dictionnaire WPF échangé + table Core poussée.</summary>
    public static void SetLanguage(string code)
    {
        code = code == Loc.French ? Loc.French : Loc.English;
        var resources = Application.Current.Resources;
        var fresh = new ResourceDictionary
        {
            Source = new Uri(DictionaryUriPrefix + code + ".xaml"),
        };

        var table = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in fresh.Keys)
        {
            if (key is string name && fresh[name] is string value)
            {
                table[name] = value;
            }
        }

        // Retire les dictionnaires de langue déjà présents (démarrage ou bascule
        // précédente) puis ajoute le nouveau — le swap notifie tous les
        // DynamicResource de l'application.
        for (int i = resources.MergedDictionaries.Count - 1; i >= 0; i--)
        {
            if (resources.MergedDictionaries[i].Source?.OriginalString.StartsWith(
                    DictionaryUriPrefix, StringComparison.Ordinal) == true)
            {
                resources.MergedDictionaries.RemoveAt(i);
            }
        }
        resources.MergedDictionaries.Add(fresh);

        Loc.SetTable(code, table);
    }
}
