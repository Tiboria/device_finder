using Avalonia;
using Avalonia.Controls;
using DeviceFinder.Avalonia.Localization;
using DeviceFinder.Core.Services;

namespace DeviceFinder.Avalonia;

/// <summary>
/// Pont Avalonia ↔ Core pour la localisation : instancie le dictionnaire de ressources
/// compilé de la langue demandée, pousse son contenu dans <see cref="Loc"/> (table
/// utilisée par le code des services du Core) et échange le dictionnaire fusionné de
/// l'application pour que tous les {DynamicResource} de l'UI se réévaluent à chaud.
/// </summary>
public static class AvaloniaLoc
{
    /// <summary>Dictionnaire de langue actuellement fusionné (pour le swap à chaud).</summary>
    private static ResourceDictionary? _languageDict;

    /// <summary>Applique la langue : dictionnaire Avalonia échangé + table Core poussée.</summary>
    public static void SetLanguage(string code)
    {
        code = code == Loc.French ? Loc.French : Loc.English;
        var resources = Application.Current!.Resources;
        ResourceDictionary fresh = code == Loc.French ? new StringsFr() : new StringsEn();

        var table = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in fresh)
        {
            if (entry.Key is string name && entry.Value is string value)
            {
                table[name] = value;
            }
        }

        // Retire le dictionnaire de langue précédent (démarrage ou bascule) puis
        // ajoute le nouveau — le swap notifie tous les DynamicResource de l'application.
        if (_languageDict is not null)
        {
            resources.MergedDictionaries.Remove(_languageDict);
        }
        resources.MergedDictionaries.Add(fresh);
        _languageDict = fresh;

        Loc.SetTable(code, table);
    }
}


