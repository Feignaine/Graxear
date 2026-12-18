#!/bin/sh
# Removes Graxify installed with ./install.sh. Settings and playlists are kept unless you add --purge.
data="${XDG_DATA_HOME:-$HOME/.local/share}"
rm -rf "$data/graxify"
rm -f "$HOME/.local/bin/graxify" "$data/applications/io.github.feignaine.Graxify.desktop" "$data/metainfo/io.github.feignaine.Graxify.metainfo.xml"
rm -f "$data"/icons/hicolor/*/apps/io.github.feignaine.Graxify.png
command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database -q "$data/applications" || true
command -v gtk-update-icon-cache >/dev/null 2>&1 && gtk-update-icon-cache -q -t "$data/icons/hicolor" || true
if [ "$1" = "--purge" ]; then
    rm -rf "${XDG_CONFIG_HOME:-$HOME/.config}/graxify" "${XDG_CACHE_HOME:-$HOME/.cache}/graxify"
    echo "Graxify and its settings were removed."
else
    echo "Graxify was removed. Your settings and playlists are still in ${XDG_CONFIG_HOME:-$HOME/.config}/graxify (run with --purge to delete them)."
fi
