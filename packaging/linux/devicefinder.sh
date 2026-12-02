#!/usr/bin/env bash
# Lance Device Finder depuis son propre dossier (version portable zip).
# Droits nécessaires : root, ou capabilities sur le binaire (voir README) :
#   sudo setcap cap_net_raw,cap_net_admin,cap_net_bind_service+eip ./DeviceFinder
set -u
DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
BIN="$DIR/DeviceFinder"

if [ ! -x "$BIN" ]; then
    echo "Binaire introuvable : $BIN" >&2
    exit 1
fi

# Avertissement (non bloquant) si ni root ni capabilities réseau détectés.
if [ "$(id -u)" -ne 0 ] && command -v getcap >/dev/null 2>&1; then
    CAPS="$(getcap "$BIN" 2>/dev/null || true)"
    if ! grep -q "cap_net_raw" <<<"$CAPS"; then
        echo "Privilèges insuffisants (capture ARP, alias IP, port UDP 67)." >&2
        echo "  Appliquez les capabilities une fois le zip décompressé :" >&2
        echo "    sudo setcap cap_net_raw,cap_net_admin,cap_net_bind_service+eip \"$BIN\"" >&2
        echo "  ou lancez en root : sudo \"$DIR/devicefinder.sh\"" >&2
    fi
fi

exec "$BIN" "$@"
