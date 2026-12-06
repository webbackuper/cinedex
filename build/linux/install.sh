#!/usr/bin/env bash
# Intègre Cinedex au bureau Linux (GNOME, KDE, Xfce…) : lanceur .desktop + icônes hicolor.
# L'application reste là où elle est (le dossier de ce script, par exemple /opt/cinedex) : rien n'est copié
# ailleurs que le lanceur et les icônes.
#
#   bash install.sh               # pour l'utilisateur courant (~/.local/share), sans sudo
#   sudo bash install.sh          # pour tous les utilisateurs (/usr/local/share)
#   bash install.sh --uninstall   # retire le lanceur et les icônes (même portée que l'installation)
#
# Le dock (GNOME/Ubuntu) associe la fenêtre au lanceur grâce à StartupWMClass=Cinedex, qui doit
# correspondre au WM_CLASS X11 (ou à l'app_id Wayland) posé par l'application : voir Program.cs.
set -euo pipefail

app_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
exe="$app_dir/Cinedex"
if [ "$(id -u)" -eq 0 ]; then
    share="/usr/local/share"
else
    share="${XDG_DATA_HOME:-$HOME/.local/share}"
fi
desktop_file="$share/applications/cinedex.desktop"
sizes="16 24 32 48 64 128 256 512"

refresh() {
    if command -v gtk-update-icon-cache >/dev/null 2>&1; then
        gtk-update-icon-cache -q -t -f "$share/icons/hicolor" 2>/dev/null || true
    fi
    if command -v update-desktop-database >/dev/null 2>&1; then
        update-desktop-database -q "$share/applications" 2>/dev/null || true
    fi
}

if [ "${1:-}" = "--uninstall" ]; then
    rm -f "$desktop_file"
    for s in $sizes; do rm -f "$share/icons/hicolor/${s}x${s}/apps/cinedex.png"; done
    refresh
    echo "Lanceur et icônes de Cinedex retirés de $share."
    exit 0
fi

if [ ! -f "$exe" ]; then
    echo "Cinedex introuvable dans $app_dir : lancez ce script depuis le dossier de l'application." >&2
    exit 1
fi
# Les archives .zip ne conservent pas toujours le droit d'exécution.
# Sans droit d'écriture sur le dossier (/opt/cinedex installé par root), on prévient sans s'arrêter.
[ -x "$exe" ] || chmod +x "$exe" 2>/dev/null || echo "Attention : $exe n'est pas exécutable (sudo chmod +x \"$exe\")." >&2
if [ -d "$app_dir/tools/MediaInfo" ]; then
    find "$app_dir/tools/MediaInfo" -type f \( -iname mediainfo -o -name '*.so*' \) ! -perm -u+x \
        -exec chmod +x {} + 2>/dev/null || true
fi

for s in $sizes; do
    src="$app_dir/icons/cinedex-$s.png"
    [ -f "$src" ] || continue
    install -D -m 644 "$src" "$share/icons/hicolor/${s}x${s}/apps/cinedex.png"
done

mkdir -p "$share/applications"
cat > "$desktop_file" <<EOF
[Desktop Entry]
Type=Application
Version=1.0
Name=Cinedex
GenericName=Movie catalog
GenericName[fr]=Catalogue de films
Comment=Catalog your movie and TV series files
Comment[fr]=Cataloguez vos fichiers de films et de séries
Exec="$exe"
TryExec=$exe
Path=$app_dir
Icon=cinedex
Terminal=false
Categories=AudioVideo;Video;
Keywords=movies;films;catalog;catalogue;tmdb;
StartupWMClass=Cinedex
StartupNotify=true
EOF
chmod 644 "$desktop_file"
refresh
echo "Cinedex intégré au bureau : $desktop_file"
echo "Lancez-le depuis « Afficher les applications » ; clic droit > Épingler au dock pour le garder."
