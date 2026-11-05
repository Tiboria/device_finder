using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DeviceFinder.App;

/// <summary>
/// Fenêtre d'aide dédiée à la durée de bail DHCP, ouverte par le bouton « ⓘ »
/// à côté de la liste de durée. Le concept de persistance du bail est un point
/// de sécurité (l'équipement garde son IP après coupure du serveur) : il mérite
/// un panneau lisible — titre, puces, texte à taille normale — pas une infobulle
/// éphémère. Fermeture par Échap, la croix, ou le bouton.
/// </summary>
public sealed class LeaseHelpWindow : Window
{
    public LeaseHelpWindow()
    {
        Title = "Durée de bail DHCP — ce que ça change vraiment";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        MaxWidth = 580;

        var root = new StackPanel { Margin = new Thickness(20) };

        root.Children.Add(new TextBlock
        {
            Text = "Pourquoi la durée de bail compte",
            FontSize = 15,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 10),
        });

        AddBullet(root, "Le bail survit à la fermeture du serveur : l'équipement garde son IP jusqu'à expiration ou libération manuelle.");
        AddBullet(root, "Court (5-10 min) : le banc redevient propre tout seul après chaque session.");
        AddBullet(root, "Long (12-24 h) : convivial pour une démo prolongée, mais l'équipement gardera son IP même app fermée.");

        root.Children.Add(new TextBlock
        {
            Text = "La durée est transmise aux équipements dans l'option DHCP 51 (OFFER et ACK). " +
                   "Elle est modifiable dans la liste « Durée de bail » ; cliquez sur « Appliquer » si le serveur tourne déjà.",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 0),
        });

        var closeButton = new Button
        {
            Content = "Fermer (Échap)",
            Padding = new Thickness(14, 4, 14, 4),
            Margin = new Thickness(0, 14, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        closeButton.Click += (_, _) => Close();
        root.Children.Add(closeButton);

        Content = root;

        // Échap ferme la fenêtre, mécanisme principal avec la croix.
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Close();
            }
        };
    }

    /// <summary>Une puce : tiret, texte lisible (13 px), retour à la ligne automatique.</summary>
    private static void AddBullet(StackPanel parent, string text)
    {
        var bullet = new TextBlock
        {
            Text = "•  " + text,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8),
        };
        parent.Children.Add(bullet);
    }
}
