using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace DeviceFinder.Avalonia;

/// <summary>
/// Boîtes de dialogue minimales (Avalonia n'a pas de MessageBox) : confirmation
/// Oui/Non et information OK, rendues modales sur la fenêtre propriétaire.
/// </summary>
public static class Dialogs
{
    /// <summary>Boîte Oui/Non ; résout true si l'utilisateur choisit « Oui ».</summary>
    public static Task<bool> Confirm(Window owner, string title, string message) =>
        Show(owner, title, message, yesNo: true);

    /// <summary>Boîte d'information OK.</summary>
    public static Task Info(Window owner, string title, string message) =>
        Show(owner, title, message, yesNo: false);

    private static Task<bool> Show(Window owner, string title, string message, bool yesNo)
    {
        var tcs = new TaskCompletionSource<bool>();
        var window = new Window
        {
            Title = title,
            Width = 560,
            MaxWidth = 640,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            CanResize = false,
        };
        var text = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(16, 16, 16, 8),
        };
        var yes = new Button { Content = "✔", Padding = new Thickness(18, 6), Margin = new Thickness(0, 8, 8, 16), HorizontalAlignment = HorizontalAlignment.Right };
        var no = new Button { Content = "✖", Padding = new Thickness(18, 6), Margin = new Thickness(0, 8, 16, 16), HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = "OK", Padding = new Thickness(24, 6), Margin = new Thickness(0, 8, 16, 16), HorizontalAlignment = HorizontalAlignment.Right };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        if (yesNo)
        {
            buttons.Children.Add(yes);
            buttons.Children.Add(no);
        }
        else
        {
            buttons.Children.Add(ok);
        }

        var panel = new StackPanel();
        panel.Children.Add(text);
        panel.Children.Add(buttons);
        window.Content = panel;

        void Close(bool result)
        {
            tcs.TrySetResult(result);
            window.Close();
        }
        if (yesNo)
        {
            yes.Click += (_, _) => Close(true);
            no.Click += (_, _) => Close(false);
            window.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) { e.Handled = true; Close(false); }
                else if (e.Key == Key.Enter) { e.Handled = true; Close(true); }
            };
        }
        else
        {
            ok.Click += (_, _) => Close(true);
            window.KeyDown += (_, e) =>
            {
                if (e.Key is Key.Escape or Key.Enter) { e.Handled = true; Close(true); }
            };
        }
        window.Closed += (_, _) => tcs.TrySetResult(false);
        window.ShowDialog(owner);
        return tcs.Task;
    }
}
