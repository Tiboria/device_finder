using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using DeviceFinder.App.Models;
using DeviceFinder.App.Services;

namespace DeviceFinder.App;

public partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private readonly OuiLookup _oui;
    private readonly DeviceStore _store;
    private readonly BroadcastListenerService _passiveListener = new();
    private readonly ArpCaptureService _arpCapture = new();
    private readonly ApipaScanService _apipaScan = new();
    private readonly ReachabilityMonitor _monitor;
    private readonly AliasIpService _aliasService;
    private readonly DeviceOpenerService _opener;
    private readonly ObservableCollection<Device> _devices = new();
    private readonly DispatcherTimer _statusClock;

    private AdapterInfo? _selectedAdapter;
    private bool _suppressAdapterEvents;
    private bool _openingDevice;
    private bool _probingManual;
    private bool _closing;

    public MainWindow()
    {
        InitializeComponent();

        _settings = AppSettings.LoadOrDefault();
        _oui = new OuiLookup(Path.Combine(AppContext.BaseDirectory, "Resources"));
        _store = new DeviceStore(_oui);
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
        _apipaScan.DeviceObservation += OnObservation;
        _aliasService.StatusMessage += msg => Dispatcher.BeginInvoke(() => StatusBar.Text = msg);

        // Rafraîchit l'affichage « Dernière vue » chaque seconde + progression du scan APIPA.
        _statusClock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _statusClock.Tick += (_, _) =>
        {
            foreach (var device in _devices)
            {
                device.OnPropertyChangedExternal(nameof(Device.LastSeenText));
            }
            ApipaStatusText.Text = _apipaScan.IsRunning
                ? $"Scan APIPA : {_apipaScan.ProgressPercent} %"
                : "";
        };
        _statusClock.Start();
    }

    private void OnObservation(string mac, string ip)
    {
        // Appelé depuis les threads d'écoute : le store est thread-safe,
        // les Device notifient l'UI via INotifyPropertyChanged.
        // Exclusion de la machine locale (ses trames ARP remontent dans la capture).
        if (LocalHostFilter.IsLocal(mac, ip))
        {
            return;
        }
        _store.Report(mac, ip);
    }

    // ---------------------------------------------------------------- UI

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        LocalHostFilter.Refresh();
        _monitor.Start();
        LoadAdapters();
        UpdateNpcapBanner();
        UpdateResidualBanner();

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
        _apipaScan.Dispose();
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
        _apipaScan.Start(_selectedAdapter);

        if (NpcapService.IsInstalled())
        {
            if (_arpCapture.Start(_selectedAdapter))
            {
                StatusBar.Text = $"Détection active sur « {_selectedAdapter.Name} » : broadcasts + capture ARP + scan APIPA.";
            }
            else
            {
                StatusBar.Text = $"Écoute des broadcasts + scan APIPA actifs ; capture ARP en échec : {_arpCapture.LastError}";
            }
        }
        else
        {
            StatusBar.Text = $"Broadcasts + scan APIPA actifs sur « {_selectedAdapter.Name} » ; capture ARP indisponible (Npcap absent) — le mode IP manuelle reste pleinement utilisable.";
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
        InstallNpcapButton.IsEnabled = true;
        InstallNpcapButton.Content = "Installer Npcap (npcap-1.88.exe)";
        NpcapStatusText.Text = "Capture ARP indisponible — Npcap n'est pas installé. " +
            "Cliquez sur « Installer Npcap » : l'installeur intégré (embarqué dans l'application) est extrait et lancé ; " +
            "la capture démarre ensuite sans redémarrer. En attendant, broadcasts, scan APIPA et mode IP manuelle fonctionnent.";
    }

    private async void InstallNpcapButton_Click(object sender, RoutedEventArgs e)
    {
        var installer = await Task.Run(() => NpcapService.FindInstaller());
        if (installer is null)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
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
        StatusBar.Text = $"Installation de Npcap ({Path.GetFileName(installer)}) — suivez l'assistant…";

        var result = await Task.Run(() => NpcapService.Install(installer, silent: false));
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

    // ---------------------------------------------------------------- Alias résiduels et restauration

    /// <summary>Bandeau « alias résiduels d'une session précédente » (crash, kill).</summary>
    private void UpdateResidualBanner()
    {
        var aliases = _aliasService.GetAliases();
        if (aliases.Count == 0)
        {
            ResidualAliasesBorder.Visibility = Visibility.Collapsed;
            return;
        }
        ResidualAliasesBorder.Visibility = Visibility.Visible;
        ResidualAliasesText.Text =
            $"Résidus d'une session précédente : {aliases.Count} IP alias posée(s) par l'application " +
            $"({string.Join(", ", aliases.Select(a => $"{a.Ip} sur « {a.AdapterName} »"))}). " +
            "Pensez à les supprimer si la session s'est mal terminée.";
    }

    private void CleanResidualButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _aliasService.RemoveAllAliases();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Suppression des alias résiduels échouée : {ex.Message}",
                "Device Finder", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        UpdateResidualBanner();
        StatusBar.Text = "Alias résiduels supprimés : aucun alias posé par l'application.";
    }

    private void RestoreNetworkButton_Click(object sender, RoutedEventArgs e)
    {
        var aliases = _aliasService.GetAliases();
        string detail = aliases.Count == 0
            ? "Aucune IP alias posée par l'application."
            : string.Join("\n", aliases.Select(a => $"• {a.Ip} sur « {a.AdapterName} »"));
        var answer = MessageBox.Show(this,
            $"Supprimer toutes les IP alias posées par l'application ?\n\n{detail}",
            "Restaurer la config réseau", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            _aliasService.RemoveAllAliases();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Restauration échouée : {ex.Message}",
                "Device Finder", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        UpdateResidualBanner();
        StatusBar.Text = "Config réseau restaurée : aucun alias posé par l'application.";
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

    // ---------------------------------------------------------------- IP manuelle

    private async void ManualProbeButton_Click(object sender, RoutedEventArgs e) => await ProbeManualAsync();

    private async void ManualIpBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await ProbeManualAsync();
        }
    }

    private async Task ProbeManualAsync()
    {
        if (_probingManual || _closing)
        {
            return;
        }
        if (_selectedAdapter is null)
        {
            MessageBox.Show(this, "Sélectionnez d'abord une carte Ethernet.", "Device Finder",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var ips = ManualProbeService.ParseRange(ManualIpBox.Text, out var error);
        if (ips is null)
        {
            StatusBar.Text = error ?? "Adresse invalide.";
            return;
        }

        _probingManual = true;
        ManualProbeButton.IsEnabled = false;
        try
        {
            var adapter = _selectedAdapter;
            StatusBar.Text = $"Préparation du sous-réseau de {ips[0]} : pose de l'alias si nécessaire…";
            var ensure = await Task.Run(() => _aliasService.EnsureAliasForSubnet(
                adapter, ips[0], null,
                message => MessageBox.Show(this, message, "Conflit de sous-réseau",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes,
                message => Dispatcher.BeginInvoke(() => StatusBar.Text = message)));
            if (ensure.Cancelled)
            {
                StatusBar.Text = "Sonde annulée (conflit de sous-réseau).";
                return;
            }
            if (!ensure.Ok)
            {
                StatusBar.Text = ensure.Message ?? "Échec de l'ajout d'IP alias.";
                return;
            }

            StatusBar.Text = $"Sonde en cours : {ips.Count} adresse(s)…";
            var results = await ManualProbeService.ProbeAsync(ips);
            var items = new List<ManualProbeItem>(results.Count);
            foreach (var r in results)
            {
                string status = r.PingOk
                    ? "Joignable"
                    : r.Mac is not null ? "Présente (ARP, pas de ping)" : "Aucune réponse";
                items.Add(new ManualProbeItem
                {
                    Ip = r.Ip,
                    Mac = r.Mac ?? "—",
                    Vendor = r.Mac is not null ? _oui.LookupVendor(r.Mac) : "—",
                    Status = status,
                });
                if (r.Mac is not null)
                {
                    // Nourrit la liste principale des devices.
                    OnObservation(r.Mac, r.Ip);
                }
            }
            ManualResultsView.ItemsSource = items;

            int alive = results.Count(r => r.PingOk || r.Mac is not null);
            StatusBar.Text = $"Sonde terminée : {alive}/{results.Count} adresse(s) répondente(s)" +
                (ensure.AliasIp is not null ? $" (alias {ensure.AliasIp})." : ".");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Erreur pendant la sonde : {ex.Message}", "Device Finder",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _probingManual = false;
            ManualProbeButton.IsEnabled = true;
        }
    }

    private void ManualResultsView_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source || FindAncestor<ListViewItem>(source) is null)
        {
            return;
        }
        if (ManualResultsView.SelectedItem is not ManualProbeItem item)
        {
            return;
        }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = $"http://{item.Ip}/",
                UseShellExecute = true,
            });
            StatusBar.Text = $"Page ouverte : http://{item.Ip}/";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Impossible d'ouvrir le navigateur : {ex.Message}", "Device Finder",
                MessageBoxButton.OK, MessageBoxImage.Error);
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
