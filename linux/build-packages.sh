#!/bin/bash
# Builds the Linux downloads into ../dist-linux:
#   Graxear-<version>-linux.deb     Debian, Ubuntu, Mint, Pop!_OS…   (needs dpkg-deb)
#   Graxear-<version>-linux.rpm     Fedora                            (needs rpmbuild)
#   Graxear-<version>-linux.tar.gz  any distribution: run ./graxear.sh or ./install.sh
set -euo pipefail
cd "$(dirname "$(readlink -f "$0")")"
VERSION="$(python3 -c 'import re; print(re.search(r"VERSION = \"([^\"]+)\"", open("graxear/__init__.py").read()).group(1))')"
OUT="$(readlink -f ..)/dist-linux"
BUILD="$(mktemp -d)"
trap 'rm -rf "$BUILD"' EXIT
rm -rf "$OUT"
mkdir -p "$OUT"
APP_ID=io.github.feignaine.Graxear
SOURCES=(graxear/*.py graxear/style.css)

# ── Installed layout (shared by .deb and .rpm) ──
ROOT="$BUILD/root"
install -d "$ROOT/usr/share/graxear/graxear" "$ROOT/usr/bin" "$ROOT/usr/share/applications" "$ROOT/usr/share/metainfo" "$ROOT/usr/share/doc/graxear"
install -m 644 "${SOURCES[@]}" "$ROOT/usr/share/graxear/graxear/"
install -m 755 packaging/graxear-system.sh "$ROOT/usr/bin/graxear"
install -m 644 "data/$APP_ID.desktop" "$ROOT/usr/share/applications/"
install -m 644 "data/$APP_ID.metainfo.xml" "$ROOT/usr/share/metainfo/"
for icon in data/icons/hicolor/*/apps/$APP_ID.png; do
    install -D -m 644 "$icon" "$ROOT/usr/share/${icon#data/}"
done
install -m 644 ../LICENSE "$ROOT/usr/share/doc/graxear/copyright"
install -m 644 packaging/README-linux.txt "$ROOT/usr/share/doc/graxear/README"
SIZE_KB="$(du -sk "$ROOT/usr" | cut -f1)"

# ── .deb ──
if command -v dpkg-deb >/dev/null; then
    DEB="$BUILD/deb"
    cp -a "$ROOT" "$DEB"
    install -d "$DEB/DEBIAN"
    cat > "$DEB/DEBIAN/control" <<CONTROL
Package: graxear
Version: $VERSION
Section: sound
Priority: optional
Architecture: all
Installed-Size: $SIZE_KB
Depends: python3 (>= 3.8), python3-gi, python3-gi-cairo, python3-mutagen, gir1.2-gtk-3.0, gir1.2-gstreamer-1.0, gir1.2-gst-plugins-base-1.0, gstreamer1.0-plugins-base, gstreamer1.0-plugins-good
Recommends: gstreamer1.0-libav, gstreamer1.0-pulseaudio | gstreamer1.0-pipewire
Maintainer: Graxear contributors <198637237+Feignaine@users.noreply.github.com>
Homepage: https://github.com/Feignaine/Graxear
Description: hi-fi music player for your own music library
 Graxear plays FLAC, MP3, M4A, OGG, Opus and WAV files with an album grid,
 artist pages, playlists (M3U), favorites, gapless playback, ReplayGain,
 a 10-band equalizer, media keys (MPRIS) and a Discord "Listening to" card.
 The interface is in English or Bahasa Indonesia.
CONTROL
    dpkg-deb --root-owner-group -Zxz --build "$DEB" "$OUT/Graxear-$VERSION-linux.deb" >/dev/null
    echo "built Graxear-$VERSION-linux.deb"
fi

# ── .rpm ──
if command -v rpmbuild >/dev/null; then
    TOP="$BUILD/rpm"
    mkdir -p "$TOP/SPECS"
    cat > "$TOP/SPECS/graxear.spec" <<SPEC
Name:           graxear
Version:        $VERSION
Release:        1
Summary:        Hi-fi music player for your own music library
License:        MIT
URL:            https://github.com/Feignaine/Graxear
BuildArch:      noarch
Requires:       python3 >= 3.8
Requires:       python3-gobject
Requires:       python3-mutagen
Requires:       gtk3
Requires:       gstreamer1-plugins-base
Requires:       gstreamer1-plugins-good
Recommends:     gstreamer1-plugin-libav

%description
Graxear plays FLAC, MP3, M4A, OGG, Opus and WAV files with an album grid,
artist pages, playlists (M3U), favorites, gapless playback, ReplayGain,
a 10-band equalizer, media keys (MPRIS) and a Discord "Listening to" card.

%install
cp -a $ROOT/. %{buildroot}/

%files
/usr/bin/graxear
/usr/share/graxear
/usr/share/applications/$APP_ID.desktop
/usr/share/metainfo/$APP_ID.metainfo.xml
/usr/share/icons/hicolor/*/apps/$APP_ID.png
%doc /usr/share/doc/graxear
SPEC
    rpmbuild --quiet --define "_topdir $TOP" --define "_build_id_links none" -bb "$TOP/SPECS/graxear.spec"
    cp "$TOP"/RPMS/noarch/graxear-*.rpm "$OUT/Graxear-$VERSION-linux.rpm"
    echo "built Graxear-$VERSION-linux.rpm"
fi

# ── .tar.gz (no installation needed) ──
NAME="Graxear-$VERSION-linux"
TAR="$BUILD/tar/$NAME"
install -d "$TAR/graxear" "$TAR/data"
install -m 644 "${SOURCES[@]}" "$TAR/graxear/"
cp -r data/icons "$TAR/data/"
install -m 644 "data/$APP_ID.desktop" "data/$APP_ID.metainfo.xml" "$TAR/data/"
install -m 755 packaging/graxear-local.sh "$TAR/graxear.sh"
install -m 755 packaging/install.sh packaging/uninstall.sh "$TAR/"
install -m 644 packaging/README-linux.txt "$TAR/README.txt"
install -m 644 ../LICENSE "$TAR/LICENSE.txt"
tar -C "$BUILD/tar" --owner=0 --group=0 -czf "$OUT/$NAME.tar.gz" "$NAME"
echo "built $NAME.tar.gz"

( cd "$OUT" && sha256sum Graxear-* > SHA256SUMS-linux.txt )
ls -l "$OUT"
