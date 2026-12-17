"""Checks that the system libraries Graxear needs are installed, and explains how to install them."""

import sys

HELP = """Graxear needs GTK 3, GStreamer and Mutagen. Install them with:

  Ubuntu / Debian / Mint:  sudo apt install python3-gi python3-gi-cairo gir1.2-gtk-3.0 gir1.2-gstreamer-1.0 \\
                             gir1.2-gst-plugins-base-1.0 gstreamer1.0-plugins-good python3-mutagen
  Fedora:                  sudo dnf install python3-gobject gtk3 gstreamer1-plugins-good python3-mutagen
  Arch / Manjaro:          sudo pacman -S python-gobject python-cairo gtk3 gst-plugins-good python-mutagen
  openSUSE:                sudo zypper install python3-gobject-cairo typelib-1_0-Gtk-3_0 gstreamer-plugins-good python3-mutagen
"""


def missing():
    if sys.version_info < (3, 8):
        return "Python 3.8 or newer is needed"
    try:
        import gi
        gi.require_version("Gtk", "3.0")
        gi.require_version("Gst", "1.0")
        gi.require_version("GstPbutils", "1.0")
        from gi.repository import Gst, GstPbutils, Gtk  # noqa: F401
    except (ImportError, ValueError) as error:
        return str(error)
    try:
        import cairo  # noqa: F401
        gi.require_foreign("cairo")
    except ImportError:
        return "the Python cairo bindings (python3-gi-cairo) are missing"
    try:
        import mutagen  # noqa: F401
    except ImportError:
        return "the Python module 'mutagen' (python3-mutagen) is missing"
    return None


def report(problem):
    sys.stderr.write("Graxear cannot start: %s\n\n%s" % (problem, HELP))
    try:
        import gi
        gi.require_version("Gtk", "3.0")
        from gi.repository import Gtk
        dialog = Gtk.MessageDialog(message_type=Gtk.MessageType.ERROR, buttons=Gtk.ButtonsType.CLOSE,
                                   text="Graxear cannot start")
        dialog.format_secondary_text(problem + "\n\n" + HELP)
        dialog.run()
    except Exception:
        pass
    return 1
