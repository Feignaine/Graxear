"""The tray icon of the Linux version. Closing the window then only closes the window: the music keeps playing
and the window (with all its memory) is made again from the icon.

Uses Ayatana AppIndicator (or the older AppIndicator) when it is installed, which is what current desktops
show; otherwise GTK's own status icon, which older and lighter desktops show."""

import ctypes
import gc
import warnings

import gi
from gi.repository import Gtk

from .texts import t

Indicator = None
for _name in ("AyatanaAppIndicator3", "AppIndicator3"):
    try:
        gi.require_version(_name, "0.1")
        Indicator = __import__("gi.repository." + _name, fromlist=[_name])
        break
    except (ValueError, ImportError):
        continue


def release_memory():
    """Frees what the closed window used and hands it back to the system."""
    gc.collect()
    try:
        ctypes.CDLL("libc.so.6").malloc_trim(0)
    except (OSError, AttributeError):
        pass


class Tray:
    def __init__(self, app, icon_path):
        self.app = app
        self.menu = Gtk.Menu()
        self.show_item = Gtk.MenuItem(label=t("trayOpen"))
        self.show_item.connect("activate", lambda *_: app.activate())
        self.play_item = Gtk.MenuItem(label=t("trayPlay"))
        self.play_item.connect("activate", lambda *_: app.player.toggle())
        next_item = Gtk.MenuItem(label=t("trayNext"))
        next_item.connect("activate", lambda *_: app.player.next())
        previous_item = Gtk.MenuItem(label=t("trayPrevious"))
        previous_item.connect("activate", lambda *_: app.player.previous())
        quit_item = Gtk.MenuItem(label=t("trayQuit"))
        quit_item.connect("activate", lambda *_: app.quit())
        for item in (self.show_item, Gtk.SeparatorMenuItem(), self.play_item, next_item, previous_item,
                     Gtk.SeparatorMenuItem(), quit_item):
            self.menu.append(item)
        self.menu.show_all()
        self.kind = None
        if Indicator is not None:
            try:
                self.indicator = Indicator.Indicator.new("graxify", "graxify", Indicator.IndicatorCategory.APPLICATION_STATUS)
                if icon_path:
                    self.indicator.set_icon_full(icon_path, "Graxify")
                self.indicator.set_title("Graxify")
                self.indicator.set_menu(self.menu)
                # A middle click on the icon opens the window.
                self.indicator.set_secondary_activate_target(self.show_item)
                self.indicator.set_status(Indicator.IndicatorStatus.ACTIVE)
                self.kind = "indicator"
            except Exception:
                self.indicator = None
        if self.kind is None:
            with warnings.catch_warnings():
                warnings.simplefilter("ignore", DeprecationWarning)
                self.icon = Gtk.StatusIcon()
                if icon_path:
                    self.icon.set_from_file(icon_path)
                else:
                    self.icon.set_from_icon_name("audio-x-generic")
                self.icon.set_title("Graxify")
                self.icon.set_tooltip_text("Graxify")
                self.icon.connect("activate", lambda *_: app.activate())
                self.icon.connect("popup-menu", self._popup)
                self.icon.set_visible(True)
            self.kind = "status-icon"
        self.update()

    def _popup(self, icon, button, time):
        self.update()
        with warnings.catch_warnings():
            warnings.simplefilter("ignore", DeprecationWarning)
            self.menu.popup(None, None, Gtk.StatusIcon.position_menu, icon, button, time)

    def update(self):
        """Follows the player: the play/pause label and the song in the tooltip."""
        player = self.app.player
        self.play_item.set_label(t("trayPause") if player.playing else t("trayPlay"))
        self.play_item.set_sensitive(player.current is not None)
        track = player.current
        text = "Graxify" if track is None else ("%s — %s" % (track.name, track.artist) if track.artist else track.name)
        if self.kind == "status-icon":
            with warnings.catch_warnings():
                warnings.simplefilter("ignore", DeprecationWarning)
                self.icon.set_tooltip_text(text)
        elif self.indicator is not None:
            self.indicator.set_title(text)

    def relabel(self):
        self.show_item.set_label(t("trayOpen"))
        self.menu.get_children()[-1].set_label(t("trayQuit"))
        self.menu.get_children()[3].set_label(t("trayNext"))
        self.menu.get_children()[4].set_label(t("trayPrevious"))
        self.update()

    def close(self):
        if self.kind == "indicator" and self.indicator is not None:
            self.indicator.set_status(Indicator.IndicatorStatus.PASSIVE)
        elif self.kind == "status-icon":
            with warnings.catch_warnings():
                warnings.simplefilter("ignore", DeprecationWarning)
                self.icon.set_visible(False)
