using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace DeviceFinder.Avalonia.Localization;

/// <summary>Dictionnaire de langue fr-FR (compilé, instancié directement par AvaloniaLoc).</summary>
public partial class StringsFr : ResourceDictionary
{
    public StringsFr()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
