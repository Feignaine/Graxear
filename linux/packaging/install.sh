#!/bin/sh
# Installs Graxify for your user only (no root needed): ~/.local/share/graxify, ~/.local/bin/graxify,
# and a menu entry. Run ./uninstall.sh to remove it again.
set -e
here="$(dirname "$(readlink -f "$0")")"
data="${XDG_DATA_HOME:-$HOME/.local/share}"
app="$data/graxify"
bin="$HOME/.local/bin"

if ! python3 -c 'import sys; sys.path.insert(0, sys.argv[1]); from graxify.check import missing; p = missing(); print(p or ""); sys.exit(1 if p else 0)' "$here" >/dev/null 2>&1; then
    python3 -c 'import sys; sys.path.insert(0, sys.argv[1]); from graxify.check import missing, HELP; print("Graxify needs some system packages first:", missing()); print(); print(HELP)' "$here" || true
    echo "Install them, then run ./install.sh again."
    exit 1
fi

rm -rf "$app"
# Graxify was called Graxear before 1.3.0: remove the program installed under the old name (its settings stay and are
# copied to Graxify's folder when it starts).
if [ -d "$data/graxear" ]; then
    rm -rf "$data/graxear"
    rm -f "$bin/graxear" "$data/applications/io.github.feignaine.Graxear.desktop" "$data/metainfo/io.github.feignaine.Graxear.metainfo.xml"
    rm -f "$data"/icons/hicolor/*/apps/io.github.feignaine.Graxear.png
fi
mkdir -p "$app" "$bin" "$data/applications" "$data/metainfo"
cp -r "$here/graxify" "$app/"
cp -r "$here/data" "$app/"
cat > "$bin/graxify" <<LAUNCHER
#!/bin/sh
exec python3 -c 'import runpy, sys; sys.path.insert(0, sys.argv.pop(1)); runpy.run_module("graxify", run_name="__main__", alter_sys=True)' "$app" "\$@"
LAUNCHER
chmod 755 "$bin/graxify"
sed "s|^Exec=graxify|Exec=$bin/graxify|" "$here/data/io.github.feignaine.Graxify.desktop" > "$data/applications/io.github.feignaine.Graxify.desktop"
cp "$here/data/io.github.feignaine.Graxify.metainfo.xml" "$data/metainfo/"
for icon in "$here"/data/icons/hicolor/*/apps/io.github.feignaine.Graxify.png; do
    size="$(basename "$(dirname "$(dirname "$icon")")")"
    mkdir -p "$data/icons/hicolor/$size/apps"
    cp "$icon" "$data/icons/hicolor/$size/apps/"
done
command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database -q "$data/applications" || true
command -v gtk-update-icon-cache >/dev/null 2>&1 && gtk-update-icon-cache -q -t "$data/icons/hicolor" || true

echo "Graxify is installed. Open it from the applications menu, or run: $bin/graxify"
case ":$PATH:" in
    *":$bin:"*) ;;
    *) echo "(Add $bin to your PATH to start it with just 'graxify'.)" ;;
esac
