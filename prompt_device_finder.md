# Prompt pour Vibe Code — « Device Finder RJ45 »

> Copie le bloc ci-dessous dans Vibe Code. La section « Points à valider » à la fin **ne fait pas partie du prompt**.

---

## Le prompt

Développe une application de bureau Windows **« Device Finder »** destinée aux techniciens qui configurent des équipements réseau (caméras IP, routeurs, switchs, bornes, NVR…) un à a fois, branchés **directement sur la carte Ethernet du PC**.

### Contexte et problème à résoudre

Je branche des équipements neufs ou remis à zéro directement sur la carte Ethernet de mon PC pour accéder à leur page web d'administration. Deux situations me bloquent aujourd'hui :

1. L'équipement est en **IP fixe** sur un sous-réseau quelconque (192.168.1.x, 10.x.x.x, 172.x…). Mon PC n'étant pas dans ce sous-réseau, l'équipement est invisible et injoignable.
2. L'équipement est en **DHCP** et je n'ai pas de serveur DHCP sous la main : soit il reste en attente, soit il tombe en APIPA (169.254.x.x), soit il affiche 0.0.0.0.

Je veux une application graphique qui **détecte l'équipement par son adresse MAC** quel que son état IP, et qui me permette en **un clic d'ouvrir sa page web d'administration**.

### Stack technique imposé

- **C# / .NET 8, WPF**, application monoposte, x64.
- Interface graphique moderne, sobre, utilisable au clavier, **en français uniquement**.
- **WebView2** pour le navigateur intégré (runtime natif Windows 10/11).
- Manifest avec `requireAdministrator` (l'app doit modifier la config réseau).
- Publication **self-contained** (runtime .NET 8 embarqué dans le binaire) : aucune dépendance à installer ou télécharger sur le PC cible.
- **Environnement de développement hybride** : le code est écrit et compilé depuis une machine **Linux** ; l'exécution et les tests se font sur Windows (VM ou PC physique). Ajouter donc `<EnableWindowsTargeting>true</EnableWindowsTargeting>` au fichier projet pour que `dotnet build` fonctionne sous Linux. Ne jamais exiger que la machine de développement tourne sous Windows, et ne pas chercher à exécuter l'app sous Linux (WPF ne le permet pas — le contrôle se limite à la compilation).
- Fenêtre unique avec : barre de sélection de carte réseau, liste des devices, zone de détail, onglet navigateur intégré.
- **Npcap (via SharpPcap)** pour la capture des trames ARP : géré proprement par l'app (voir détection).
- Dépendances tierces limitées au strict nécessaire. Pas de base de données : un simple fichier JSON/paramètres d'application suffit.

### Fonctionnalité 1 — Détection des devices (par MAC)

La carte Ethernet à surveiller est choisie dans un sélecteur en haut de la fenêtre. La détection combine quatre mécanismes qui tournent en continu en tâche de fond :

1. **Écoute passive des broadcasts** émis par l'équipement au démarrage : SSDP (UDP 239.255.255.250:1900), WS-Discovery/ONVIF (UDP 239.255.255.250:3702 — typique des caméras IP), mDNS (UDP 224.0.0.251:5353), NBNS (UDP broadcast 137). Chaque paquet reçu donne l'IP source de l'équipement ; on résout ensuite sa MAC via `SendARP` (iphlpapi en P/Invoke).
2. **Capture des trames ARP** sur la carte sélectionnée (Npcap/SharpPcap, mode promiscuous) : toute trame ARP émise par l'équipement — probe de sa passerelle, ARP gratuit, réponse à un scan — révèle directement **sa MAC et son IP source** dans l'en-tête ARP, quel que soit le sous-réseau. C'est le mécanisme de référence pour les équipements en **IP fixe**, même s'ils n'émettent aucun broadcast IP.
   - **Gestion de la dépendance Npcap** : au démarrage, l'app vérifie si Npcap est installé. S'il manque, elle affiche un message clair (« Capture ARP indisponible ») avec un bouton d'installation guidée (l'installeur Npcap est fourni avec l'app, installation silencieuse avec l'option « install for Nmap-compatible mode » désactivée), puis recharge la capture sans redémarrer. Les trois autres mécanismes restent fonctionnels sans Npcap : l'app doit dégrader proprement, jamais bloquer.
   - La capture ARP est désactivée proprement à la fermeture, poignée de capture fermée, aucune fuite de ressource.
3. **Balayage ARP du range APIPA 169.254.0.0/16** via `SendARP`, parallélisé et exécuté périodiquement (l'app doit pouvoir interrompre proprement un scan en cours).
4. **Mini-serveur DHCP intégré, option activable/désactivable** (désactivé par défaut) : répond uniquement aux DHCPDISCOVER arrivant sur la carte Ethernet sélectionnée, attribue une IP dans un pool **configurable dans l'UI**, par défaut **192.168.99.10 – 192.168.99.20 / 24** (sous-réseau volontairement peu utilisé), avec comme passerelle l'IP du PC dans ce même /24. La transaction DHCP révèle directement la MAC et l'IP attribuée.

**Liste des devices** (mise à jour en continu) affichant pour chacun :
- **Adresse MAC en premier, bien visible** (format `AA:BB:CC:DD:EE:FF`) — c'est l'identifiant principal de l'app.
- Constructeur déduit de la MAC (base OUI embarquée dans l'application, pas de téléchargement à l'exécution).
- IP actuellement détectée + mode d'adressage déduit : `Fixe`, `APIPA`, `DHCP`, `Inconnu`.
- **Pastille d'état « joignable »** (vert/rouge) : ping ICMP léger toutes les 5 secondes par device listé — c'est un simple indicateur d'état, pas un module de monitoring.
- Dernière vue (timestamp).
- Boutons : copier la MAC, copier l'IP, rafraîchir.

Un même device (même MAC) n'apparaît qu'une fois ; si son IP change, la ligne se met à jour. Un clic sur un device sélectionne et affiche un panneau de détail (MAC, constructeur, IP, mode, historique des IP vues).

### Fonctionnalité 2 — Accès à la page web en un clic

Le double-clic (ou bouton « Ouvrir la page web ») sur un device :

1. **Si le device est déjà joignable** (ping OK) : ouverture directe.
2. **Sinon** : l'app **ajoute automatiquement, sans demander de confirmation**, une **IP alias** sur la carte Ethernet sélectionnée, dans le sous-réseau du device : première adresse libre du /24 en partant de `.100` (ex. device en `192.168.1.88` → alias `192.168.1.100/24`). Après ajout : ping de contrôle, puis ouverture. La **seule** situation qui demande une confirmation est un conflit de sous-réseau détecté avec une autre carte active (WiFi/VPN).
3. **Ouverture** : URL par défaut `http://<ip>` dans le **navigateur intégré WebView2** (onglet dans l'app), avec possibilité de basculer en un clic vers le navigateur externe (réglage par défaut modifiable dans les options). Un petit champ permet de changer le port (80 par défaut, 443/8080/8000… en dropdown libre) et le protocole (http/https) pour ce device.

### Garde-fous réseau (obligatoires)

- **Toute modification réseau est limitée à la carte Ethernet sélectionnée.** Jamais les autres cartes, jamais les routes par défaut, jamais le DNS.
- Les IP alias ajoutées sont **identifiables** (convention de nommage interne à l'app, liste tenue dans le fichier de config).
- **Nettoyage automatique** : à la fermeture de l'app, suppression de toutes les IP alias et arrêt du serveur DHCP. **Au démarrage**, l'app détecte et supprime les résidus d'une session précédente (crash, kill) et le signale.
- **Avant d'ajouter un alias, détecter les conflits de sous-réseau** avec les autres cartes actives (WiFi, VPN) : si le sous-réseau du device chevauche un réseau déjà actif, afficher un avertissement explicite et demander confirmation.
- Le mini-serveur DHCP, quand il est actif, affiche un **bandeau d'avertissement permanent** en haut de la fenêtre (« Serveur DHCP actif sur [carte] — pense à le désactiver avant de te reconnecter à un réseau ») et est **coupé automatiquement à la fermeture**.
- Bouton **« Restaurer la config réseau »** : supprime en un clic tout ce que l'app a ajouté sur toutes les cartes, et affiche un état réseau clair (quels alias sont posés, DHCP on/off).

### Distribution — installation et utilisation 100 % hors-ligne

Les PC sur lesquels j'installe cette app sont **déconnectés d'internet** pendant les interventions. Exigences :

- Publication **self-contained** : le binaire embarque le runtime .NET 8, aucun .NET à préinstaller sur la machine cible.
- **Deux livrables générés à chaque build de release**, disponibles directement dans le dossier de sortie du projet :
  1. Un **installeur hors-ligne unique** (`Setup.exe`, via Inno Setup) qui embarque l'application **et** l'installeur Npcap, avec une case optionnelle « Installer Npcap » (cochée par défaut).
  2. Une **version portable** (zip) : dossier contenant l'exécutable + l'installeur Npcap, utilisable sans installation préalable.
- **Aucune connexion internet requise, à l'installation comme à l'exécution** : pas de téléchargement au lancement, pas de télémétrie, pas de mise à jour automatique, pas de licence en ligne (OUI embarquée — déjà spécifié).
- **WebView2** : le runtime est natif sur Windows 10/11 à jour, mais s'il est absent sur une machine, l'app **bascule automatiquement vers le navigateur externe** avec un message explicite — jamais de téléchargement tenté. (Embarquer le runtime « Fixed Version » de WebView2 ~150 Mo : non, sauf si je le demande explicitement.)

### Livraison par étapes (important)

Développe et fais-moi valider **étape par étape**, dans cet ordre, sans anticiper la suite :

1. **Étape 1 (MVP)** : squelette WPF + sélection de carte + écoute passive des broadcasts + **capture des trames ARP (Npcap) avec installation guidée** + liste des devices avec MAC/constructeur/IP + ouverture dans le navigateur externe avec ajout automatique d'alias IP.
2. **Étape 2** : scan APIPA + nettoyage des alias + bandeaux d'avertissement + restauration config.
   - **Correctifs et évolutions issus du test réel de l'étape 1 (04/11/2026)** :
     - **Filtre d'auto-détection** : le PC hôte apparaît dans sa propre liste (il émet des ARP pour sa passerelle). Exclure la machine locale de la liste (ses MAC et ses IP, toutes cartes confondues).
     - **Nettoyage des alias** : à la fermeture de l'app, retirer tous les alias posés pendant la session. Au démarrage, détecter les alias résiduels d'une session précédente (crash) et les proposer à la suppression.
     - **Robustesse de l'alias** : vérifier par SendARP que l'IP d'alias est libre avant de la poser (y compris vis-à-vis des IP locales), rendre le double-clic idempotent (ne pas re-poser un alias existant dans le même /24), et gérer proprement un éventuel conflit signalé par Windows (un conflit a été observé une fois lors du premier test) : vérifier après pose que l'adresse est bien active sur la carte, sinon retirer l'alias et essayer le candidat suivant.
     - **Mode « IP manuelle »** : champ pour saisir une IP candidate (ou une petite plage), l'app pose l'alias, sonde (ping/SendARP), affiche l'état, permet d'ouvrir la page web. L'outil doit être pleinement utilisable sans Npcap grâce à ce mode.
     - **Enrobage Npcap** : embarquer l'installateur Npcap (npcap-1.88.exe) en ressource dans l'exe ; si Npcap est absent, l'app extrait et lance l'installateur (mode GUI accepté, pas besoin de silencieux) — objectif : un seul fichier autonome sur clé USB. Npcap reste une option de détection étendue, jamais un prérequis.
     - Le scan APIPA (169.254.0.0/16 via SendARP), les bandeaux d'avertissement et le bouton « Restaurer la config réseau » restent au programme de l'étape 2 comme initialement prévu.
3. **Étape 3** : navigateur intégré WebView2 + gestion des ports/protocole par device + panneau de détail/historique.
4. **Étape 4** : mini-serveur DHCP optionnel.
5. **Étape 5** : packaging final — installeur hors-ligne (Inno Setup avec Npcap embarqué) + version portable zip, testés sur une machine sans internet.

À chaque étape : l'app compile, se lance, et je teste chez moi avec un vrai device avant de continuer.

### Critères d'acceptation

- Un équipement en **IP fixe hors sous-réseau** (ex. 10.0.0.50) branché sur le port Ethernet : détecté par MAC en moins de 60 s, **y compris s'il n'émet aucun broadcast IP** (via la capture ARP), et sa page web s'ouvre en un double-clic après ajout d'alias.
- Un équipement **APIPA** : détecté par le scan du 169.254.0.0/16.
- Un équipement **DHCP sans serveur** : avec l'option activée, il reçoit une IP du pool et apparaît dans la liste.
- Après fermeture de l'app (normale ou tuée) puis relance : **aucun résidu** (alias ou DHCP) sur la carte.
- L'installeur s'exécute et l'app fonctionne sur un Windows 10 fraîchement installé, **sans internet et sans .NET préinstallé** ; la capture ARP est opérationnelle après installation de Npcap depuis l'installeur embarqué.
- Fonctionne sur **Windows 10 et 11**.
- Aucune config réseau modifiée en dehors de la carte Ethernet sélectionnée.


