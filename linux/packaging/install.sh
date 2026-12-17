#!/bin/sh
# Installs Graxear for your user only (no root needed): ~/.local/share/graxear, ~/.local/bin/graxear,
# and a menu entry. Run ./uninstall.sh to remove it again.
set -e
here="$(dirname "$(readlink -f "$0")")"
data="${XDG_DATA_HOME:-$HOME/.local/share}"
app="$data/graxear"
bin="$HOME/.local/bin"

if ! python3 -c 'import sys; sys.path.insert(0, sys.argv[1]); from graxear.check import missing; p = missing(); print(p or ""); sys.exit(1 if p else 0)' "$here" >/dev/null 2>&1; then
    python3 -c 'import sys; sys.path.insert(0, sys.argv[1]); from graxear.check import missing, HELP; print("Graxear needs some system packages first:", missing()); print(); print(HELP)' "$here" || true
    echo "Install them, then run ./install.sh again."
    exit 1
fi

rm -rf "$app"
mkdir -p "$app" "$bin" "$data/applications" "$data/metainfo"
cp -r "$here/graxear" "$app/"
cp -r "$here/data" "$app/"
cat > "$bin/graxear" <<LAUNCHER
#!/bin/sh
exec python3 -c 'import runpy, sys; sys.path.insert(0, sys.argv.pop(1)); runpy.run_module("graxear", run_name="__main__", alter_sys=True)' "$app" "\$@"
LAUNCHER
chmod 755 "$bin/graxear"
sed "s|^Exec=graxear|Exec=$bin/graxear|" "$here/data/io.github.feignaine.Graxear.desktop" > "$data/applications/io.github.feignaine.Graxear.desktop"
cp "$here/data/io.github.feignaine.Graxear.metainfo.xml" "$data/metainfo/"
for icon in "$here"/data/icons/hicolor/*/apps/io.github.feignaine.Graxear.png; do
    size="$(basename "$(dirname "$(dirname "$icon")")")"
    mkdir -p "$data/icons/hicolor/$size/apps"
    cp "$icon" "$data/icons/hicolor/$size/apps/"
done
command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database -q "$data/applications" || true
command -v gtk-update-icon-cache >/dev/null 2>&1 && gtk-update-icon-cache -q -t "$data/icons/hicolor" || true

echo "Graxear is installed. Open it from the applications menu, or run: $bin/graxear"
case ":$PATH:" in
    *":$bin:"*) ;;
    *) echo "(Add $bin to your PATH to start it with just 'graxear'.)" ;;
esac
