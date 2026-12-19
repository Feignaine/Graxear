"""Sleep timer: the music fades out and pauses after a while, or at the end of the current song.
It lives on the application, so it also works while the window is closed to the tray."""

import time

from gi.repository import Gdk, GLib, Gtk

from .texts import t, tf

CHOICES = (5, 15, 30, 45, 60, 90, 120)
FADE = 15.0


class SleepTimer:
    def __init__(self, app):
        self.app = app
        self.at = None          # time.monotonic() when the music pauses
        self.after = None       # or: pause when this song is over
        self.timer = 0
        self.fading = False
        app.player.connect("track-changed", self._track_changed)

    @property
    def active(self):
        return self.at is not None or self.after is not None

    def left(self):
        return max(0.0, self.at - time.monotonic()) if self.at is not None else None

    def start(self, minutes):
        self.stop()
        self.at = time.monotonic() + minutes * 60
        self.timer = GLib.timeout_add(250, self._tick)
        self._changed(tf("sleepSet", minutes))

    def start_at_end(self):
        if self.app.player.current is None:
            return
        self.stop()
        self.after = self.app.player.current
        self._changed(t("sleepEndOfSongOn"))

    def stop(self, message=None):
        if self.timer:
            GLib.source_remove(self.timer)
            self.timer = 0
        self.at = None
        self.after = None
        if self.fading:
            self.fading = False
            self.app.player.playbin.set_property("volume", float(self.app.settings["volume"]) ** 3)
        self._changed(message)

    def _changed(self, message):
        window = self.app.window
        if window is not None:
            window.update_sleep_button()
            if message:
                window.toast(message)

    def _tick(self):
        left = self.left()
        if left is None:
            self.timer = 0
            return False
        if left <= 0:
            self.timer = 0
            self._sleep()
            return False
        if left <= FADE:
            self.fading = True
            self.app.player.playbin.set_property("volume", float(self.app.settings["volume"]) ** 3 * max(0.05, left / FADE))
        if self.app.window is not None:
            self.app.window.update_sleep_button()
        return True

    def _track_changed(self, player):
        # The next song has just started, or the queue ran out: that was the end of the song.
        if self.after is not None and player.current is not self.after:
            if player.current is not None:
                player.seek_direct(0)
            self._sleep()

    def _sleep(self):
        """Only this player pauses, also in a Jam: the others keep listening."""
        player = self.app.player
        was = player.playing
        if player.current is not None and player.playing:
            player._pause_now()
        self.stop(t("sleepDone") if was else None)


class SleepButton:
    """Mixed into the main window: the moon button next to EQ, with the time left."""

    def make_sleep_button(self):
        self.sleep_button = Gtk.Button()
        self.sleep_button.set_relief(Gtk.ReliefStyle.NONE)
        self.sleep_button.set_focus_on_click(False)
        self.sleep_button.get_style_context().add_class("gx-eq-button")
        self.sleep_button.set_tooltip_text(t("sleepTimer"))
        self.sleep_button.connect("clicked", self._sleep_menu)
        self.update_sleep_button()
        return self.sleep_button

    def update_sleep_button(self):
        button = getattr(self, "sleep_button", None)
        if button is None:
            return
        sleep = self.app.sleep
        text = "☾"
        left = sleep.left()
        if left is not None:
            seconds = int(left + 0.999)
            text += " %d:%02d:%02d" % (seconds // 3600, seconds // 60 % 60, seconds % 60) if seconds >= 3600 \
                else " %d:%02d" % (seconds // 60, seconds % 60)
        elif sleep.after is not None:
            text += " ♪"
        if button.get_label() != text:
            button.set_label(text)
        context = button.get_style_context()
        if sleep.active:
            context.add_class("gx-on")
        else:
            context.remove_class("gx-on")

    def _sleep_menu(self, button):
        sleep = self.app.sleep
        menu = Gtk.Menu()
        heading = Gtk.MenuItem(label=t("sleepTimer"))
        heading.set_sensitive(False)
        menu.append(heading)
        for minutes in CHOICES:
            item = Gtk.MenuItem(label=tf("sleepMinutes", minutes))
            item.connect("activate", lambda _i, m=minutes: sleep.start(m))
            menu.append(item)
        end = Gtk.MenuItem(label=t("sleepEndOfSong"))
        end.set_sensitive(self.app.player.current is not None)
        end.connect("activate", lambda _i: sleep.start_at_end())
        menu.append(end)
        if sleep.active:
            menu.append(Gtk.SeparatorMenuItem())
            off = Gtk.MenuItem(label=t("sleepTurnOff"))
            off.connect("activate", lambda _i: sleep.stop(t("sleepOff")))
            menu.append(off)
        menu.show_all()
        menu.attach_to_widget(button, None)
        menu.popup_at_widget(button, Gdk.Gravity.NORTH, Gdk.Gravity.SOUTH, None)  # above the button
