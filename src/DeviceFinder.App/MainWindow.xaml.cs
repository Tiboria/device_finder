using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using DeviceFinder.App.Models;
using DeviceFinder.App.Services;
using Microsoft.Win32;

namespace DeviceFinder.App;

public partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private readonly DeviceStore _store;
    private readonly BroadcastListenerService _passiveListener = new();
    private readonly ArpCaptureService _arpCapture = new();
    private readonly ReachabilityMonitor _monitor;
    private readonly AliasIpService _aliasService;
    private readonly DeviceOpenerService _opener;
    private readonly ObservableCollection<Device> _devices = new();
    private readonly DispatcherTimer _statusClock;

    private AdapterInfo? _selectedAdapter;
    private bool _suppressAdapterEvents;
    private bool _openingDevice;
    private bool _closing;

    public MainWindow()
    {
        InitializeComponent();

        _settings = AppSettings.LoadOrDefault();
        _store = new DeviceStore(new OuiLookup(Path.Combine(AppContext.BaseDirectory, "Resources")));
        _monitor = new ReachabilityMonitor(_store);
        _aliasService = new AliasIpService(_settings);
        _opener = new DeviceOpenerService(_aliasService);

        DeviceListView.ItemsSource = _devices;

        _store.DeviceAdded += d => Dispatcher.BeginInvoke(() =>
        {
            if (!_devices.Contains(d))
            {
                _devices.Add(d);
                StatusBar.Text = $"Device détecté : {d.Mac} ({d.Vendor})";
            }
        });

        _passiveListener.DeviceObservation += OnObservation;
        _arpCapture.DeviceObservation += OnObservation;
        _aliasService.StatusMessage += msg => Dispatcher.BeginInvoke(() => StatusBar.Text = msg);

        // Rafraîchit l'affichage « Dernière vue » chaque seconde.
        _statusClock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _statusClock.Tick += (_, _) =>
        {
            foreach (var device in _devices)
            {
                device.OnPropertyChangedExternal(nameof(Device.LastSeenText));
            }
        };
        _statusClock.Start();
    }

    private void OnObservation(string mac, string ip)
    {
        // Appelé depuis les threads d'écoute : le store est thread-safe,
        // les Device notifient l'UI via INotifyPropertyChanged.
        _store.Report(mac, ip);
    }

    // ---------------------------------------------------------------- UI

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        _monitor.Start();
        LoadAdapters();
        UpdateNpcapBanner();

        var wanted = _settings.SelectedAdapterId;
        var item = string.IsNullOrEmpty(wanted)
            ? AdapterCombo.Items.OfType<AdapterInfo>().FirstOrDefault()
            : AdapterCombo.Items.OfType<AdapterInfo>().FirstOrDefault(a => a.Id == wanted)
              ?? AdapterCombo.Items.OfType<AdapterInfo>().FirstOrDefault();
        if (item is not null)
        {
            AdapterCombo.SelectedItem = item;
        }
        else
        {
            StatusBar.Text = "Aucune carte Ethernet détectée.";
        }
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_closing)
        {
            return;
        }
        _closing = true;
        _statusClock.Stop();
        _passiveListener.Dispose();
        _arpCapture.Dispose();
        _monitor.Dispose();
        try
        {
            _aliasService.RemoveAllAliases();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Nettoyage des IP alias échoué : {ex.Message}",
                "Device Finder", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        _settings.Save();
    }

    // ---------------------------------------------------------------- Cartes

    private void LoadAdapters()
    {
        _suppressAdapterEvents = true;
        try
        {
            var previous = (AdapterCombo.SelectedItem as AdapterInfo)?.Id;
            var adapters = NetworkAdapterService.GetEthernetAdapters();
            AdapterCombo.ItemsSource = adapters;
            AdapterCombo.DisplayMemberPath = "";
            var toSelect = adapters.FirstOrDefault(a => a.Id == previous)
                           ?? adapters.FirstOrDefault();
            AdapterCombo.SelectedItem = toSelect;
        }
        finally
        {
            _suppressAdapterEvents = false;
        }
    }

    private void RefreshAdaptersButton_Click(object sender, RoutedEventArgs e)
    {
        LoadAdapters();
        UpdateNpcapBanner();
        StatusBar.Text = "Liste des cartes rafraîchie.";
    }

    private void AdapterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressAdapterEvents)
        {
            return;
        }
        RestartDetection();
    }

    private void RestartDetection()
    {
        _selectedAdapter = AdapterCombo.SelectedItem as AdapterInfo;
        if (_selectedAdapter is null)
        {
            StatusBar.Text = "Sélectionnez une carte Ethernet à surveiller.";
            return;
        }
        _settings.SelectedAdapterId = _selectedAdapter.Id;

        _passiveListener.Start(_selectedAdapter);

        if (NpcapService.IsInstalled())
        {
            if (_arpCapture.Start(_selectedAdapter))
            {
                StatusBar.Text = $"Détection active sur « {_selectedAdapter.Name} » : écoute des broadcasts + capture ARP.";
            }
            else
            {
                StatusBar.Text = $"Écoute des broadcasts active ; capture ARP en échec : {_arpCapture.LastError}";
            }
        }
        else
        {
            StatusBar.Text = $"Écoute des broadcasts active sur « {_selectedAdapter.Name} » ; capture ARP indisponible (Npcap absent).";
        }
    }

    // ---------------------------------------------------------------- Npcap

    private void UpdateNpcapBanner()
    {
        if (NpcapService.IsInstalled())
        {
            NpcapStatusBorder.Visibility = Visibility.Collapsed;
            return;
        }
        NpcapStatusBorder.Visibility = Visibility.Visible;
        var installer = NpcapService.FindInstaller();
        InstallNpcapButton.IsEnabled = true;
        InstallNpcapButton.Content = installer is null ? "Installer Npcap…" : $"Installer Npcap ({Path.GetFileName(installer)})";
        NpcapStatusText.Text = "Capture ARP indisponible — Npcap n'est pas installé. " +
            (installer is null
                ? "Placez l'installeur Npcap (npcap-x.x.exe) à côté de l'exécutable puis cliquez sur « Installer Npcap »."
                : "Cliquez sur « Installer Npcap » : installation silencieuse, puis la capture démarre sans redémarrage.");
    }

    private async void InstallNpcapButton_Click(object sender, RoutedEventArgs e)
    {
        var installer = NpcapService.FindInstaller();
        if (installer is null)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Sélectionner l'installeur Npcap",
                Filter = "Installeur Npcap (npcap*.exe)|npcap*.exe|Exécutable (*.exe)|*.exe",
            };
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }
            installer = dialog.FileName;
        }

        InstallNpcapButton.IsEnabled = false;
        InstallNpcapButton.Content = "Installation en cours…";
        StatusBar.Text = $"Installation silencieuse de Npcap ({Path.GetFileName(installer)})…";

        var result = await Task.Run(() => NpcapService.InstallSilently(installer));
        UpdateNpcapBanner();
        if (result.Success)
        {
            StatusBar.Text = $"{result.Message} Redémarrage de la capture ARP…";
            RestartDetection();
        }
        else
        {
            MessageBox.Show(this, result.Message, "Installation Npcap",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            StatusBar.Text = result.Message;
        }
    }

    // ---------------------------------------------------------------- Liste

    private void DeviceListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        bool selected = DeviceListView.SelectedItem is Device;
        OpenWebButton.IsEnabled = selected;
        CopyMacButton.IsEnabled = selected;
        CopyIpButton.IsEnabled = selected;
    }

    private void DeviceListView_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            OpenSelectedDevice();
        }
        else if (e.Key == Key.F5)
        {
            e.Handled = true;
            LoadAdapters();
        }
    }

    private void DeviceListView_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source
            && FindAncestor<ListViewItem>(source) is not null)
        {
            OpenSelectedDevice();
        }
    }

    private void OpenWebButton_Click(object sender, RoutedEventArgs e) => OpenSelectedDevice();

    private void CopyMacButton_Click(object sender, RoutedEventArgs e)
    {
        if (DeviceListView.SelectedItem is Device device)
        {
            Clipboard.SetText(device.Mac);
            StatusBar.Text = $"MAC copiée : {device.Mac}";
        }
    }

    private void CopyIpButton_Click(object sender, RoutedEventArgs e)
    {
        if (DeviceListView.SelectedItem is Device device)
        {
            Clipboard.SetText(device.CurrentIp ?? "");
            StatusBar.Text = $"IP copiée : {device.CurrentIp ?? "—"}";
        }
    }

    private async void OpenSelectedDevice()
    {
        if (_openingDevice || _closing)
        {
            return;
        }
        if (DeviceListView.SelectedItem is not Device device)
        {
            return;
        }
        if (_selectedAdapter is null)
        {
            MessageBox.Show(this, "Sélectionnez d'abord une carte Ethernet.", "Device Finder",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (device.CurrentIp is null)
        {
            StatusBar.Text = "Ce device n'a encore annoncé aucune IP.";
            return;
        }

        _openingDevice = true;
        OpenWebButton.IsEnabled = false;
        try
        {
            var result = await _opener.OpenDeviceAsync(
                _selectedAdapter,
                device,
                message => MessageBox.Show(this, message, "Conflit de sous-réseau",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes,
                message => Dispatcher.BeginInvoke(() => StatusBar.Text = message));
            StatusBar.Text = result.Outcome switch
            {
                OpenOutcome.OpenedDirect => $"Page ouverte : {result.Url}",
                OpenOutcome.OpenedAfterAlias => result.Message ?? $"Page ouverte : {result.Url}",
                OpenOutcome.Cancelled => "Ouverture annulée (conflit de sous-réseau).",
                _ => result.Message ?? "Échec de l'ouverture.",
            };
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Erreur pendant l'ouverture : {ex.Message}", "Device Finder",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _openingDevice = false;
            OpenWebButton.IsEnabled = DeviceListView.SelectedItem is Device;
        }
    }

    private static T? FindAncestor<T>(DependencyObject node) where T : DependencyObject
    {
        while (node is not null)
        {
            if (node is T match)
            {
                return match;
            }
            node = System.Windows.Media.VisualTreeHelper.GetParent(node);
        }
        return null;
    }
}
