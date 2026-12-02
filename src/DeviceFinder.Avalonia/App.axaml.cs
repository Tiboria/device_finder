using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using DeviceFinder.Core.Services;

namespace DeviceFinder.Avalonia;

public partial class App : Application
{
    public override void OnFrameworkInitializationCompleted()
    {
        // La langue doit être résolue AVANT la création de la fenêtre principale :
        // choix persisté s'il existe, sinon langue de l'interface de l'OS.
        AvaloniaLoc.SetLanguage(Loc.Resolve(AppSettings.LoadOrDefault().Language));
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
