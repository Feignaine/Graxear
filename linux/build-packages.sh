#!/bin/bash
# Builds the Linux downloads into ../dist-linux:
#   Graxify-<version>-linux.deb     Debian, Ubuntu, Mint, Pop!_OS…   (needs dpkg-deb)
#   Graxify-<version>-linux.rpm     Fedora                            (needs rpmbuild)
#   Graxify-<version>-linux.tar.gz  any distribution: run ./graxify.sh or ./install.sh
set -euo pipefail
cd "$(dirname "$(readlink -f "$0")")"
VERSION="$(python3 -c 'import re; print(re.search(r"VERSION = \"([^\"]+)\"", open("graxify/__init__.py").read()).group(1))')"
OUT="$(readlink -f ..)/dist-linux"
BUILD="$(mktemp -d)"
trap 'rm -rf "$BUILD"' EXIT
rm -rf "$OUT"
mkdir -p "$OUT"
APP_ID=io.github.feignaine.Graxify
SOURCES=(graxify/*.py graxify/style.css)

# ── Installed layout (shared by .deb and .rpm) ──
ROOT="$BUILD/root"
install -d "$ROOT/usr/share/graxify/graxify" "$ROOT/usr/bin" "$ROOT/usr/share/applications" "$ROOT/usr/share/metainfo" "$ROOT/usr/share/doc/graxify"
install -m 644 "${SOURCES[@]}" "$ROOT/usr/share/graxify/graxify/"
install -m 755 packaging/graxify-system.sh "$ROOT/usr/bin/graxify"
install -m 644 "data/$APP_ID.desktop" "$ROOT/usr/share/applications/"
install -m 644 "data/$APP_ID.metainfo.xml" "$ROOT/usr/share/metainfo/"
for icon in data/icons/hicolor/*/apps/$APP_ID.png; do
    install -D -m 644 "$icon" "$ROOT/usr/share/${icon#data/}"
done
install -m 644 ../LICENSE "$ROOT/usr/share/doc/graxify/copyright"
install -m 644 packaging/README-linux.txt "$ROOT/usr/share/doc/graxify/README"
SIZE_KB="$(du -sk "$ROOT/usr" | cut -f1)"

# ── .deb ──
if command -v dpkg-deb >/dev/null; then
    DEB="$BUILD/deb"
    cp -a "$ROOT" "$DEB"
    install -d "$DEB/DEBIAN"
    cat > "$DEB/DEBIAN/control" <<CONTROL
Package: graxify
Version: $VERSION
Section: sound
Priority: optional
Architecture: all
Installed-Size: $SIZE_KB
Depends: python3 (>= 3.8), python3-gi, python3-gi-cairo, python3-mutagen, gir1.2-gtk-3.0, gir1.2-gstreamer-1.0, gir1.2-gst-plugins-base-1.0, gstreamer1.0-plugins-base, gstreamer1.0-plugins-good
Recommends: gstreamer1.0-libav, gstreamer1.0-pulseaudio | gstreamer1.0-pipewire, gir1.2-ayatanaappindicator3-0.1
Replaces: graxear
Breaks: graxear
Provides: graxear
Maintainer: Graxify contributors <198637237+Feignaine@users.noreply.github.com>
Homepage: https://github.com/Feignaine/Graxify
Description: hi-fi music player for your own music library
 Graxify plays FLAC, MP3, M4A, OGG, Opus and WAV files with an album grid,
 artist pages, playlists (M3U), favorites, gapless playback, ReplayGain,
 a 10-band equalizer, media keys (MPRIS) and a Discord "Listening to" card.
 The interface is in English or Bahasa Indonesia.
CONTROL
    dpkg-deb --root-owner-group -Zxz --build "$DEB" "$OUT/Graxify-$VERSION-linux.deb" >/dev/null
    echo "built Graxify-$VERSION-linux.deb"
fi

# ── .rpm ──
if command -v rpmbuild >/dev/null; then
    TOP="$BUILD/rpm"
    mkdir -p "$TOP/SPECS"
    cat > "$TOP/SPECS/graxify.spec" <<SPEC
Name:           graxify
Version:        $VERSION
Release:        1
Summary:        Hi-fi music player for your own music library
License:        MIT
URL:            https://github.com/Feignaine/Graxify
BuildArch:      noarch
Obsoletes:      graxear < 1.3.0
Provides:       graxear = %{version}-%{release}
Requires:       python3 >= 3.8
Requires:       python3-gobject
Requires:       python3-mutagen
Requires:       gtk3
Requires:       gstreamer1-plugins-base
Requires:       gstreamer1-plugins-good
Recommends:     libayatana-appindicator-gtk3
Recommends:     gstreamer1-plugin-libav

%description
Graxify plays FLAC, MP3, M4A, OGG, Opus and WAV files with an album grid,
artist pages, playlists (M3U), favorites, gapless playback, ReplayGain,
a 10-band equalizer, media keys (MPRIS) and a Discord "Listening to" card.

%install
cp -a $ROOT/. %{buildroot}/

%files
/usr/bin/graxify
/usr/share/graxify
/usr/share/applications/$APP_ID.desktop
/usr/share/metainfo/$APP_ID.metainfo.xml
/usr/share/icons/hicolor/*/apps/$APP_ID.png
%doc /usr/share/doc/graxify
SPEC
    rpmbuild --quiet --define "_topdir $TOP" --define "_build_id_links none" -bb "$TOP/SPECS/graxify.spec"
    cp "$TOP"/RPMS/noarch/graxify-*.rpm "$OUT/Graxify-$VERSION-linux.rpm"
    echo "built Graxify-$VERSION-linux.rpm"
fi

# ── .tar.gz (no installation needed) ──
NAME="Graxify-$VERSION-linux"
TAR="$BUILD/tar/$NAME"
install -d "$TAR/graxify" "$TAR/data"
install -m 644 "${SOURCES[@]}" "$TAR/graxify/"
cp -r data/icons "$TAR/data/"
install -m 644 "data/$APP_ID.desktop" "data/$APP_ID.metainfo.xml" "$TAR/data/"
install -m 755 packaging/graxify-local.sh "$TAR/graxify.sh"
install -m 755 packaging/install.sh packaging/uninstall.sh "$TAR/"
install -m 644 packaging/README-linux.txt "$TAR/README.txt"
install -m 644 ../LICENSE "$TAR/LICENSE.txt"
tar -C "$BUILD/tar" --owner=0 --group=0 -czf "$OUT/$NAME.tar.gz" "$NAME"
echo "built $NAME.tar.gz"

( cd "$OUT" && sha256sum Graxify-* > SHA256SUMS-linux.txt )
ls -l "$OUT"
