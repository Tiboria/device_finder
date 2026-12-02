#!/usr/bin/env bash
# Device Finder — génère le livrable Linux (zip portable) dans publish\.
# Prérequis : .NET 8 SDK, zip, et libpcap0.8 sur la machine cible (capture ARP).
set -euo pipefail
cd "$(dirname "$0")/.."

RID="${RID:-linux-x64}"
OUT="publish/DeviceFinder-$RID"
ZIP="publish/DeviceFinder-portable-$RID.zip"

echo "==> dotnet publish ($RID, self-contained, sans .pdb)"
dotnet publish src/DeviceFinder.Avalonia/DeviceFinder.Avalonia.csproj \
    -c Release -r "$RID" --self-contained true -p:DebugType=none -o "$OUT"

echo "==> ajout du lanceur, du .desktop et de l'icône"
cp packaging/linux/devicefinder.sh "$OUT/"
cp packaging/linux/DeviceFinder.desktop "$OUT/"
cp src/DeviceFinder.Avalonia/Resources/icone.png "$OUT/"
chmod +x "$OUT/devicefinder.sh"

echo "==> zip portable"
rm -f "$ZIP"
( cd publish && zip -qr "$(basename "$ZIP")" "$(basename "$OUT")" )

echo
echo "Livrable : $ZIP  (dézipper sur la machine cible, puis lancer ./devicefinder.sh)"
echo
echo "Prérequis machine cible :"
echo "  - libpcap pour la capture ARP :  sudo apt install libpcap0.8   (ou dnf/pacman/apk : libpcap)"
echo "    (l'application le détecte au lancement et propose l'installation en un clic)"
echo "  - privilèges réseau, une fois le zip décompressé :"
echo "      sudo setcap cap_net_raw,cap_net_admin,cap_net_bind_service+eip \"$OUT/DeviceFinder\""
echo "    ou lancement en root : sudo ./devicefinder.sh"
