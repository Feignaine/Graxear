#!/bin/sh
# Removes Graxear installed with ./install.sh. Settings and playlists are kept unless you add --purge.
data="${XDG_DATA_HOME:-$HOME/.local/share}"
rm -rf "$data/graxear"
rm -f "$HOME/.local/bin/graxear" "$data/applications/io.github.feignaine.Graxear.desktop" "$data/metainfo/io.github.feignaine.Graxear.metainfo.xml"
rm -f "$data"/icons/hicolor/*/apps/io.github.feignaine.Graxear.png
command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database -q "$data/applications" || true
command -v gtk-update-icon-cache >/dev/null 2>&1 && gtk-update-icon-cache -q -t "$data/icons/hicolor" || true
if [ "$1" = "--purge" ]; then
    rm -rf "${XDG_CONFIG_HOME:-$HOME/.config}/graxear" "${XDG_CACHE_HOME:-$HOME/.cache}/graxear"
    echo "Graxear and its settings were removed."
else
    echo "Graxear was removed. Your settings and playlists are still in ${XDG_CONFIG_HOME:-$HOME/.config}/graxear (run with --purge to delete them)."
fi
