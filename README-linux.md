# Device Finder — version Linux (doc de suivi et d'évolution)

> Doc de travail pour la version Linux (Avalonia), susceptible d'évoluer avec les
> retours utilisateurs. Voir `README.md` / `README.fr.md` pour la doc fonctionnelle.

## Objectif

Porter l'application Windows (WPF) sur Linux avec **parité fonctionnelle complète** :
détection des équipements RJ45 branchés en direct (broadcasts SSDP/WS-Discovery/mDNS/NBNS,
capture ARP, scan APIPA, mini-serveur DHCP intégré), alias IP automatiques, ouverture de
la page d'admin dans le navigateur externe, i18n fr/en à chaud.

## Architecture

```
DeviceFinder.sln
├── src/DeviceFinder.Core/       # cœur métier cross-platform (net8.0)
│   ├── Models/                  # Device, DeviceStore, ManualProbeItem
│   ├── Services/                # détection, DHCP, alias, OUI, Loc, AppSettings…
│   ├── Platform/                # IPlatformOs + WindowsPlatformOs + LinuxPlatformOs + LinuxArp
│   └── Resources/oui*.csv
├── src/DeviceFinder.App/        # UI Windows (WPF, net8.0-windows)
└── src/DeviceFinder.Avalonia/   # UI Linux (Avalonia 11.3, net8.0)
```

Les différences OS sont isolées dans `Core/Platform/` :

| Fonction | Windows | Linux |
|---|---|---|
| Résolution MAC (ARP) | `SendARP` (iphlpapi) | socket `AF_PACKET` brut (`LinuxArp`) |
| Alias IP | `netsh … store=active` | `ip addr add/del …/24` |
| Index d'interface | `GetAdapterIndex` | `if_nametoindex` |
| IP_PKTINFO | option 19 | option 8 |
| Ciblage socket DHCP | scopage des réponses | + `SO_BINDTODEVICE` |
| Capture paquets | Npcap (installeur embarqué) | **libpcap** système (SharpPcap) |
| Pare-feu UDP 67 | `netsh advfirewall` | détection ufw/nftables/firewalld |
| Config persistée | `%APPDATA%\DeviceFinder` | `~/.config/DeviceFinder` (XDG) |
| Navigateur | externe (`Process.Start`) | externe (`xdg-open`) |
| Élévation | UAC `requireAdministrator` | root **ou** `setcap cap_net_raw,cap_net_admin,cap_net_bind_service+eip` |

Le navigateur embarqué (WebView2) a été **supprimé des deux UI** (problèmes de droits
selon les machines Windows) : navigateur externe partout.

## État livré (branche `linux-port`, mergée dans `main`)

- Parité UI : sélection carte, liste devices (MAC/constructeur/IP/mode/état/dernière vue),
  panneau détail + historique IP + réglages web par MAC, sonde IP manuelle, serveur DHCP
  (pool, bail, baux, 13 compteurs), bandeaux (privilèges, pilote de capture, résidus),
  restauration réseau, aide bail (ⓘ), bascule fr/en à chaud.
- Vérifié en build/test sur la machine de dev Linux : solution 0 warning/0 erreur,
  46 tests fumée du Core (build/parse trames ARP, pool DHCP, plages IP, store, Loc,
  settings XDG, dégradation sans privilèges), audit i18n OK, binaire `linux-x64`
  self-contained lancé avec succès (boucle d'événements).
- **Pas encore testé au banc** : détection live avec un vrai équipement (carte Ethernet
  + privilèges requis sur la machine de dev).

## Limites connues / points d'attention

- Test banc Linux en attente (détection live, serveur DHCP réel, alias, restore).
- Icône de fenêtre : OK sous Avalonia (`Resources/icone.png`) ; le point connu WPF
  (icône runtime) ne s'applique pas ici.
- libpcap absent → bandeau + install en un clic (pkexec + gestionnaire de paquets
  détecté) ; sans pkexec, la commande `sudo …` est affichée.
- Pare-feu Linux : simple détection (ufw/nftables/firewalld) avec message de guidance,
  pas de création de règle automatique.
- Pas de packaging .deb/.rpm/AppImage pour l'instant : zip portable + `.desktop` seulement.
- Pas de CI GitHub Actions.

## Changelog

- 2026-12-02 : port initial (Core cross-platform + UI Avalonia 11.3, parité complète),
  WebView2 supprimé, packaging zip portable Linux, licence MIT ajoutée, FUNDING Ko-fi.
- 2026-12-02 : bug préexistant corrigé dans le Core (aussi bénéfique à Windows) :
  la plage « a.b.c.d-60 » était rejetée car `IPAddress.TryParse("60")` réussit (0.0.0.60).

## Évolutions prévues / idées (à discuter selon retours utilisateurs)

- [ ] Validation au banc Linux (4 mécanismes + DHCP + alias + restore) puis release taggée.
- [ ] Packaging .deb / .rpm / AppImage (setcap appliqué en post-install).
- [ ] CI GitHub Actions : build Windows + Linux + tests fumée Core + audit i18n à chaque PR.
- [ ] Tests automatisés du Core (xUnit) à partir de la batterie fumée actuelle.
- [ ] Option « installer libpcap » par terminal embarqué si pkexec absent.
- [ ] Traductions supplémentaires (i18n déjà prête : ajouter un dictionnaire + une entrée).
- [ ] Mode sombre / thème Fluent déjà en place (suivre le thème système est une option).

## Workflow de mise à jour

```bash
export PATH="$HOME/.dotnet:$PATH"
# travail sur une branche dédiée
git checkout -b feat/<sujet>
dotnet build DeviceFinder.sln                 # 0 erreur attendu
bash packaging/check-strings.sh               # audit i18n
bash packaging/build-release-linux.sh         # zip portable linux-x64
dotnet publish src/DeviceFinder.App/DeviceFinder.App.csproj -c Release -r win-x64 --self-contained true -p:DebugType=none -o publish/DeviceFinder-win-x64  # vérif Windows
# commit, push de la branche, PR vers main
git push github <branche>
# release : tag + livrables dans publish/ (Setup.exe, zip win, zip linux)
```

Rappels machine cible Linux : `sudo apt install libpcap0.8` (ou paquet `libpcap` selon la
distro), puis `sudo setcap cap_net_raw,cap_net_admin,cap_net_bind_service+eip ./DeviceFinder`
après dézip, lancement via `./devicefinder.sh` (le lanceur avertit si les droits manquent).
