using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace DeviceFinder.Avalonia.Localization;

/// <summary>Dictionnaire de langue en-US (compilé, instancié directement par AvaloniaLoc).</summary>
public partial class StringsEn : ResourceDictionary
{
    public StringsEn()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
