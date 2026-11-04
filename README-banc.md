# README-banc — banc de test du serveur DHCP intégré

Mode d'emploi à lire d'une traite avant de brancher le câble.

## Mode d'emploi (10 lignes)

1. Branche l'équipement **directement sur la carte Ethernet** du PC (pas de switch, pas de WiFi).
2. Lance `DeviceFinder.exe` (élévation administrateur demandée : c'est normal, l'app touche à la config réseau).
3. Vérifie que la bonne carte est sélectionnée en haut de la fenêtre.
4. Dans le groupe « Serveur DHCP — attribuer une IP aux équipements en attente DHCP », coche **« Serveur DHCP actif sur la carte sélectionnée »**.
5. Au besoin, ajuste le pool (défaut `192.168.99.10 – 192.168.99.20 /24`), l'IP du PC sur ce /24 (défaut `192.168.99.1`) et la **durée de bail** (défaut 10 min), puis clique sur **« Appliquer »**.
6. Branche/mets sous tension l'équipement : il reçoit une IP du pool en quelques secondes et apparaît dans la liste des devices (badge « DHCP »).
7. Lis la ligne de statut en bas : **« DHCP : ACTIF · N baux · dernière activité il y a Xs »** — bouton **▾** à droite pour déplier les compteurs détaillés.
8. Double-clic sur le device → sa page web s'ouvre (navigateur intégré ou externe).
9. Le bandeau orange « Serveur DHCP actif… » reste affiché tant que le serveur tourne.
10. **Avant de rebrancher le PC à un réseau : désactive le serveur** (bouton « Désactiver le serveur DHCP » du bandeau). Fermer la fenêtre sans le faire range aussi tout, tout seule.

## Sous le capot

**Le ballet DORA.** Un équipement en attente DHCP émet un DHCPDISCOVER en broadcast
(UDP 68 → 67). Le serveur répond par une DHCPOFFER (IP proposée, masque, passerelle,
serveur = IP du PC, durée du bail), le client confirme par un DHCPREQUEST, le serveur
valide par un DHCPACK : l'IP est attribuée. Chaque échange révèle la MAC du client et
l'IP attribuée, qui remontent directement dans la liste des devices.

**Pourquoi l'IP « tombe » du bon côté du câble : le scoping des réponses.** Le socket
écoute sur `0.0.0.0:67` (sur Windows, un bind sur une IP unicast ne voit jamais les
broadcasts limités `255.255.255.255`), en `recvfrom` sans `SO_REUSEADDR` : le port 67
est **exclusif** — si le service DHCP Windows ou un partage de connexion l'accapare,
le démarrage échoue explicitement plutôt que de répondre en concurrence. Les réponses
ne partent pas en broadcast général : elles sont dirigées vers le broadcast **du /24
du pool** (ex. `192.168.99.255`), un sous-réseau qui n'existe que sur la carte
sélectionnée puisqu'il est porté par l'alias que l'app a posé. Un DISCOVER venu d'une
autre carte (WiFi, VPN) peut être reçu, mais l'OFFER ne quitte jamais le lien direct :
le client ne la voit pas, la transaction ne se conclut pas — c'est mesurable dans le
compteur « OFFER non confirmées ».

**Les détails protocolaires que tu peux vérifier au `tcpdump`/Wireshark :**

- Cookie DHCP `63 82 53 63` à l'offset 236, lu et écrit par le serveur.
- Option 53 = type de message, option 54 = server identifier (IP du PC),
  option 1 = masque `/24`, option 3 = passerelle (IP du PC),
  option 51 = durée du bail choisie, options 58/59 = T1/T2 (renouvellement).
- La durée de bail est configurable : 5 min / 10 min / 1 h / 12 h / 24 h (option « Durée de bail », défaut 10 min, plancher 5 min).

**Le bail survit à l'arrêt du serveur.** Un bail est une promesse côté équipement :
stopper le serveur DHCP ne reprend pas l'IP. Court (5-10 min) = banc propre, l'IP
retombe vite dans le pool ; long (12-24 h) = démo conviviale sans interruption.
Après arrêt du serveur, la table des baux reste visible, marquée « serveur arrêté ».

**Les 13 compteurs** (ligne dépliée) suivent la chaîne complète réception → parse →
tri → OFFER : datagrammes reçus, DISCOVER vus, OFFER émises, OFFER non confirmées,
REQUEST vus, ACK, NAK, autre serveur ignoré, non-DHCP rejetés, types non traités,
MAC locale rejetée, relais rejetés, RELEASE/DECLINE — plus baux attribués et erreurs.
Aucun chemin n'est muet : si rien ne bouge, le compteur coincé dit lequel.

**Nettoyage.** Le bouton « Restaurer la config réseau » et la fermeture de la fenêtre
empruntent **la même routine** : serveur DHCP coupé, socket fermée (le port 67 est
re-bindable immédiatement), tous les alias retirés. Si l'app est tuée violemment, le
bandeau rouge « résidus d'une session précédente » au prochain lancement propose la
suppression des alias restants.

## Mini-table de dépannage

| Symptôme | Cause probable | Remède |
|---|---|---|
| La ligne DHCP reste « aucune activité reçue » | Pare-feu : les DISCOVER entrants sont jetés (profil « public » du lien direct) | L'app crée la règle UDP 67 elle-même ; si elle échoue, suivre la commande `netsh` affichée dans la barre de statut (invite admin) |
| « port 67 déjà occupé » au démarrage | Service DHCP Windows ou partage de connexion (ICS) actif | Désactiver le serveur DHCP Windows / l'ICS ; l'app refuse volontairement le bind partagé |
| DISCOVER reçus, OFFER émises, jamais d'ACK, « OFFER non confirmées » grimpe | Le client est arrivé par une autre carte (WiFi) : l'OFFER ne quitte pas le lien direct | Débrancher le WiFi/VPN ou vérifier le câble Ethernet |
| Device détecté mais ping rouge | L'équipement applique son masque/passerelle ou bloque l'ICMP | Attendre quelques secondes après l'ACK ; la pastille passe verte au prochain cycle de ping |
| « datagrammes non-DHCP ignorés » | Bruit sur le port 67 (autre protocole) | Sans conséquence ; le diagnostic hex est dans la ligne détaillée |
| Après fermeture sauvage, IP résiduelles sur la carte | Crash/kill pendant une session | Bandeau rouge au lancement → « Supprimer ces alias » |
| Le pool ne change rien après édition | Le serveur tourne avec l'ancienne config | Cliquer sur « Appliquer » (relance le serveur avec pool et durée de bail à jour) |
