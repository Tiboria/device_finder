# Device Finder — détection des équipements RJ45

Application de bureau Windows (C# / .NET 8, WPF) destinée aux techniciens qui
configurent un équipement réseau neuf ou remis à zéro branché **directement sur la
carte Ethernet du PC** : elle détecte l'équipement par son **adresse MAC** quel que
soit son état IP (fixe hors sous-réseau, DHCP sans serveur, APIPA) et ouvre sa page
web d'administration en un clic.

## Environnement de développement hybride

- Le code est écrit et compilé depuis Linux : `EnableWindowsTargeting=true` dans le
  fichier projet permet à `dotnet build` de produire les binaires WPF.
- L'exécution et les tests se font sur Windows (VM ou PC physique) uniquement.

## Build et publication

```bash
# Compilation (contrôle sous Linux)
dotnet build DeviceFinder.sln

# Livrable de test : publication self-contained, aucun .NET à préinstaller sur la cible
dotnet publish src/DeviceFinder.App/DeviceFinder.App.csproj -c Release -r win-x64 \
    --self-contained true -o publish/DeviceFinder-win-x64
```

La sortie à copier sur le PC Windows est `publish/DeviceFinder-win-x64/`
(`DeviceFinder.exe` + le runtime .NET 8 embarqué). L'application exige l'élévation
UAC (manifest `requireAdministrator`) car elle modifie la configuration réseau.

## Npcap (capture ARP)

La capture des trames ARP nécessite Npcap. Sans Npcap, l'application fonctionne en
mode dégradé (écoute passive des broadcasts) et affiche un bandeau
« Capture ARP indisponible » avec un bouton d'installation guidée.

Pour l'installation guidée, placez l'installeur `npcap-x.x.exe` :
- à côté de `DeviceFinder.exe`, ou
- dans le sous-dossier `redist/`.

L'installation est silencieuse (`/S`), l'option « install for Nmap-compatible mode »
n'est pas passée (donc désactivée), et la capture démarre ensuite sans redémarrer
l'application. L'installeur sera embarqué dans le packaging final (Étape 5).

## État d'avancement

- **Étape 1 (MVP) — réalisée** : sélection de carte Ethernet, écoute passive des
  broadcasts (SSDP, WS-Discovery/ONVIF, mDNS, NBNS), capture ARP via Npcap avec
  installation guidée, liste des devices (MAC, constructeur via base OUI IEEE
  embarquée, IP, mode déduit, pastille joignable, dernière vue), copie MAC/IP,
  ouverture de la page web dans le navigateur externe avec ajout automatique d'IP
  alias (première libre en .100 du /24) et avertissement en cas de conflit de
  sous-réseau.
- Étape 2 : scan APIPA + nettoyage des alias + bandeaux + restauration config.
- Étape 3 : navigateur intégré WebView2 + ports/protocole par device + détail/historique.
- Étape 4 : mini-serveur DHCP optionnel.
- Étape 5 : packaging final (installeur Inno Setup hors-ligne + portable zip).

## Architecture

```
DeviceFinder.sln
└── src/DeviceFinder.App/
    ├── App.xaml(.cs), MainWindow.xaml(.cs), app.manifest, AssemblyInfo.cs
    ├── Models/
    │   ├── Device.cs          # device identifié par MAC, INPC pour l'UI
    │   └── DeviceStore.cs     # registre thread-safe des devices détectés
    └── Services/
        ├── AppSettings.cs          # paramètres + trace des IP alias (%APPDATA%/DeviceFinder)
        ├── OuiLookup.cs            # base OUI IEEE embarquée (Resources/oui*.csv)
        ├── SendArpResolver.cs      # SendARP (iphlpapi) en P/Invoke
        ├── NetworkAdapterService.cs# énumération des cartes, conflits de sous-réseau
        ├── BroadcastListenerService.cs # SSDP, WS-Discovery, mDNS, NBNS
        ├── ArpCaptureService.cs    # capture ARP Npcap/SharpPcap (mode promiscuous)
        ├── NpcapService.cs          # détection + installation guidée de Npcap
        ├── AliasIpService.cs        # IP alias via netsh (store=active, jamais persistant)
        ├── ReachabilityMonitor.cs   # ping ICMP toutes les 5 s par device
        └── DeviceOpenerService.cs   # ouverture navigateur + logique d'alias
```
