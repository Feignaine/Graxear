Graxify for Linux
=================

Run without installing:   ./graxify.sh
Install for your user:    ./install.sh     (adds Graxify to the applications menu)
Uninstall:                ./uninstall.sh   (add --purge to also delete settings and playlists)

Graxify needs Python 3.8+, GTK 3, GStreamer and Mutagen. Most desktops have them already; otherwise:

  Ubuntu / Debian / Mint:  sudo apt install python3-gi python3-gi-cairo gir1.2-gtk-3.0 gir1.2-gstreamer-1.0 \
                             gir1.2-gst-plugins-base-1.0 gstreamer1.0-plugins-good python3-mutagen
  Fedora:                  sudo dnf install python3-gobject gtk3 gstreamer1-plugins-good python3-mutagen
  Arch / Manjaro:          sudo pacman -S python-gobject python-cairo gtk3 gst-plugins-good python-mutagen
  openSUSE:                sudo zypper install python3-gobject-cairo typelib-1_0-Gtk-3_0 gstreamer-plugins-good python3-mutagen

For AAC/ALAC (.m4a) and WMA files also install the GStreamer libav plugin
(gstreamer1.0-libav, gstreamer1-plugin-libav, or gst-libav).

Portable mode: create an empty file named portable.txt next to graxify.sh. Settings and
playlists are then kept in a Graxify-data folder here instead of ~/.config/graxify.

More: https://github.com/Feignaine/Graxify
