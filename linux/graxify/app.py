"""The Graxify application and its main window."""

import os
import sys
import threading
import time
import types


def main(argv):
    from gi.repository import GLib, Gst
    GLib.set_prgname("graxify")
    GLib.set_application_name("Graxify")
    Gst.init(None)
    app = GraxifyApplication()
    return app.run(argv)


import gi  # noqa: E402

gi.require_version("Gtk", "3.0")
gi.require_version("Gst", "1.0")
from gi.repository import Gdk, GdkPixbuf, Gio, GLib, Gtk  # noqa: E402

from . import APP_ID, DISCORD_APP_ID  # noqa: E402
from . import texts  # noqa: E402
from .covers import CoverCache  # noqa: E402
from .dialogs import EqualizerPanel, SettingsWindow, ask_text, confirm, open_location  # noqa: E402
from .discord import CONNECTED, CoverUploader, DiscordPresence, find_online_cover, fit  # noqa: E402
from .library import (VARIOUS, Library, cover_bytes, format_time, in_folder, load_cache, read_track,  # noqa: E402
                      save_cache, scan, AUDIO_EXTENSIONS)
from .jam_ui import JamPage, JamSession  # noqa: E402
from .friends_ui import FriendsPage  # noqa: E402
from .profile_ui import ProfilePage  # noqa: E402
from .sleep import SleepButton, SleepTimer  # noqa: E402
from .offline_ui import OfflinePage  # noqa: E402
from .account import Account, Backup  # noqa: E402
from .foryou import HomePage, Listening, PlayLog, quality_badge  # noqa: E402
from .social import Social, is_collab  # noqa: E402
from .mpris import Mpris  # noqa: E402
from .online import RECENT_LIMIT, YouTubeApp, YouTubePage, describe_error  # noqa: E402
from . import history, imports, offline, youtube  # noqa: E402
from .player import Player  # noqa: E402
from .store import Paths, Settings  # noqa: E402
from .tray import Tray, release_memory  # noqa: E402
from .texts import t, tf  # noqa: E402
from .views import (CoverGrid, SongTable, album_label, artist_label, collection_detail,  # noqa: E402
                    empty_state, icon_button, label, menu_item, page_header, placeholder, popup, text_button)

PACKAGE_DIR = os.path.dirname(os.path.abspath(__file__))
ROOTS = ("home", "albums", "artists", "songs", "favorites", "downloads", "youtube", "jam", "friends", "queue")


def asset_icon(size):
    """The program icon as a file: next to the program (tarball / source) or installed in the icon theme."""
    name = "%dx%d/apps/%s.png" % (size, size, APP_ID)
    candidates = [os.path.join(os.path.dirname(PACKAGE_DIR), "data", "icons", "hicolor", name)]
    for base in [os.path.expanduser("~/.local/share")] + os.environ.get("XDG_DATA_DIRS", "/usr/local/share:/usr/share").split(":"):
        candidates.append(os.path.join(base, "icons", "hicolor", name))
    for path in candidates:
        if os.path.exists(path):
            return path
    return None


def load_css():
    path = os.path.join(PACKAGE_DIR, "style.css")
    provider = Gtk.CssProvider()
    try:
        provider.load_from_path(path)
    except GLib.Error as error:
        sys.stderr.write("Graxify: style sheet not loaded: %s\n" % error)
        return
    Gtk.StyleContext.add_provider_for_screen(Gdk.Screen.get_default(), provider, Gtk.STYLE_PROVIDER_PRIORITY_APPLICATION)


# ───────────────────────────── Application ─────────────────────────────

class GraxifyApplication(YouTubeApp, Gtk.Application):
    def __init__(self):
        super().__init__(application_id=APP_ID, flags=Gio.ApplicationFlags.HANDLES_OPEN)
        self.window = None
        self.settings_window = None
        self.scanning = False
        self.scan_again = False
        self.started = False
        self.library = Library([])
        self.discord = None
        self.discord_covers = {}
        self.discord_pending = set()
        self.discord_last = None
        self.discord_wait = None
        self.tray = None
        self.held = False

    # ── Life cycle ──

    def do_startup(self):
        Gtk.Application.do_startup(self)
        self.paths = Paths()
        self.settings = Settings(self.paths)
        self.account = Account(self.paths.data)
        try:
            offline.init(self.paths.data)
        except OSError:
            pass
        texts.set_language(self.settings["language"])
        self.start_youtube()
        self.backup = Backup(self)
        self.plays = PlayLog(self.paths.data)
        self.social = Social(self)
        save_youtube = self.settings.before_save

        def before_save():
            save_youtube()
            self.backup.soon()
            if not self.backup.restoring:
                self.social.push_all()
        self.settings.before_save = before_save
        if self.account.signed_in:
            GLib.timeout_add_seconds(10, lambda: self.backup.send(False) and False)
        Gtk.Settings.get_default().set_property("gtk-application-prefer-dark-theme", True)
        load_css()
        icon = asset_icon(256)
        if icon:
            Gtk.Window.set_default_icon_from_file(icon)
        else:
            Gtk.Window.set_default_icon_name(APP_ID)
        self.covers = CoverCache(self.paths.covers)
        self.player = Player(self.settings)
        self.player.connect("track-changed", self._track_changed)
        self.player.connect("state-changed", self._state_changed)
        self.player.connect("seeked", lambda *_: self.update_discord())
        self.player.connect("error", self._player_error)
        self.jam = JamSession(self)
        self.sleep = SleepTimer(self)
        self.listening = Listening(self)
        self.apply_tray()
        folders = self.settings["folders"]
        cached = [track for track in load_cache(self.paths.library).values()
                  if any(in_folder(track.path, folder) for folder in folders)]
        self.library = Library(cached)
        try:
            self.mpris = Mpris(self, self.player, self.covers, APP_ID)
        except Exception:
            self.mpris = None
        self.uploader = CoverUploader(self.paths.cover_links)
        self.discord = DiscordPresence(on_status=lambda _status: GLib.idle_add(self._discord_status),
                                       on_join=lambda secret: GLib.idle_add(self.join_jam_from_discord, secret))
        self.apply_discord()

    def do_activate(self):
        if self.window is None:
            self.window = MainWindow(self)
        self.window.present()
        if not self.started:
            self.started = True
            if self.settings["folders"]:
                self.rescan()
            selftest = os.environ.get("GRAXIFY_SELFTEST")
            if selftest:
                from .selftest import SelfTest
                SelfTest(self, selftest).start()

    def do_open(self, files, _count, _hint):
        self.do_activate()
        paths = [f.get_path() for f in files if f.get_path()]
        folders = [p for p in paths if os.path.isdir(p)]
        if folders:
            self.add_folders(folders)
        songs = [p for p in paths if os.path.isfile(p) and os.path.splitext(p)[1].lower() in AUDIO_EXTENSIONS]
        if songs:
            self.play_files(songs)

    def open_uri(self, uri):
        try:
            path, _host = GLib.filename_from_uri(uri)
        except GLib.Error:
            return
        if os.path.isfile(path):
            self.play_files([path])

    def play_files(self, paths):
        tracks = [self.library.by_path.get(p) or read_track(p) for p in paths]
        self.player.play_list(tracks, 0, shuffle=False)

    def present(self):
        # From the tray there may be no window: activating makes one.
        self.activate()

    def do_shutdown(self):
        if self.window is not None:
            self.window.remember_size()
        self.jam.shutdown()
        self.listening.flush()
        if self.tray is not None:
            self.tray.close()
        self.settings.save_now()
        if self.discord is not None:
            self.discord.close()
        if self.mpris is not None:
            self.mpris.close()
        self.player.shutdown()
        self.covers.shutdown()
        Gtk.Application.do_shutdown(self)

    def change_language(self):
        texts.set_language(self.settings["language"])
        reopen = self.settings_window is not None
        if reopen:
            self.settings_window.destroy()
        if self.tray is not None:
            self.tray.relabel()
        old = self.window
        if old is None:
            return False
        old.remember_size()
        self.window = MainWindow(self)
        self.window.present()
        old.destroy()
        self.update_discord(force=True)
        if reopen:
            self.window.show_settings()
        return False

    # ── Library ──

    def add_folders(self, folders):
        current = list(self.settings["folders"])
        added = 0
        for folder in folders:
            folder = os.path.normpath(os.path.abspath(folder))
            if any(folder == f or in_folder(folder, f) for f in current):
                continue
            current = [f for f in current if not in_folder(f, folder)] + [folder]
            added += 1
        if not added:
            if self.window is not None:
                self.window.toast(t("folderAlreadyAdded"))
            return
        self.settings["folders"] = current
        self.rescan()
        self.refresh_settings()

    def remove_folder(self, folder):
        folders = [f for f in self.settings["folders"] if f != folder]
        self.settings["folders"] = folders
        keep = [track for track in self.library.tracks if any(in_folder(track.path, f) for f in folders)]
        kept = {track.path for track in keep}
        self.player.forget([track.path for track in self.library.tracks if track.path not in kept])
        self.set_library(keep)
        threading.Thread(target=save_cache, args=(self.paths.library, keep), daemon=True).start()
        if self.window is not None:
            self.window.toast(t("folderRemoved"))
        self.refresh_settings()

    def rescan(self):
        if self.scanning:
            self.scan_again = True
            return
        folders = list(self.settings["folders"])
        if not folders:
            self.set_library([])
            return
        self.scanning = True
        if self.window is not None:
            self.window.set_status(t("scanning"))
            self.window.refresh_empty()
        self.refresh_settings()
        known = dict(self.library.by_path)
        library_file = self.paths.library

        def work():
            try:
                tracks = scan(folders, known, progress=lambda n: GLib.idle_add(self._scan_progress, n))
            except Exception as error:  # a broken folder must never stop the program
                sys.stderr.write("Graxify: scan failed: %s\n" % error)
                tracks = list(known.values())
            save_cache(library_file, tracks)
            GLib.idle_add(self._scanned, tracks)

        threading.Thread(target=work, name="scan", daemon=True).start()

    def _scan_progress(self, count):
        if self.window is not None and self.scanning:
            self.window.set_status(tf("scanningCount", count))
        return False

    def _scanned(self, tracks):
        self.scanning = False
        before = {(t_.path, t_.mtime, t_.size) for t_ in self.library.tracks}
        after = {(t_.path, t_.mtime, t_.size) for t_ in tracks}
        if self.window is not None:
            self.window.set_status("")
        if before != after:
            self.set_library(tracks)
        elif self.window is not None:
            self.window.refresh_empty()
        if self.scan_again:
            self.scan_again = False
            self.rescan()
        self.refresh_settings()
        return False

    def set_library(self, tracks):
        self.library = Library(tracks)
        if self.window is not None:
            self.window.library_changed()

    # ── Tray ──

    def apply_tray(self):
        """Shows or hides the tray icon as the setting says. While it shows, Graxify runs without a window."""
        wanted = bool(self.settings["close_to_tray"])
        if wanted and self.tray is None:
            try:
                self.tray = Tray(self, asset_icon(64))
            except Exception as error:  # no tray on this desktop: closing quits, as before
                sys.stderr.write("Graxify: no tray icon: %s\n" % error)
                self.tray = None
            if self.tray is not None and not self.held:
                self.hold()
                self.held = True
        elif not wanted and self.tray is not None:
            self.tray.close()
            self.tray = None
            if self.held:
                self.held = False
                self.release()

    def window_closed(self, window):
        """The main window was closed. With the tray icon the music goes on and the window's memory is freed."""
        if self.window is window:
            self.window = None
            if self.tray is not None:
                GLib.timeout_add(500, lambda: release_memory() and False)

    def refresh_settings(self):
        if self.settings_window is not None:
            self.settings_window.refresh()

    # ── Player events ──

    def set_volume(self, value):
        self.player.set_volume(value)
        if self.window is not None:
            self.window.show_volume(value)
        if self.mpris is not None:
            self.mpris.changed()

    def _track_changed(self, _player):
        if self.window is not None:
            self.window.update_playerbar()
        if self.tray is not None:
            self.tray.update()
        self.update_discord()
        track = self.player.current
        if track is not None:
            self.youtube_started(track)
            if not self.jam.active:
                self.check_autoplay()

    def _state_changed(self, _player):
        if self.window is not None:
            self.window.update_playerbar()
        if self.tray is not None:
            self.tray.update()
        self.update_discord()

    def _player_error(self, _player, message):
        if self.window is not None:
            track = self.player.current
            name = track.name if track else ""
            if "not a bot" in message.lower() or "web page instead" in message.lower():
                message = t("ytBlocked")
            self.window.toast(tf("playError", name, message) if name else message)

    # ── Discord ──

    def apply_discord(self):
        app_id = self.settings["discord_app_id"] or DISCORD_APP_ID
        self.discord.configure(bool(self.settings["discord_enabled"]), app_id)
        if self.settings["discord_enabled"]:
            register_discord_launch(app_id)
        self.discord_last = None
        self.update_discord(force=True)
        self.refresh_settings()

    def _discord_status(self):
        self.refresh_settings()
        if self.discord.status == CONNECTED:
            self.update_discord(force=True)
        return False

    def discord_status_text(self):
        if self.discord is None:
            return ""
        return t("discord_" + self.discord.status)

    def _cover_key(self, track):
        album = self.library.album_of(track)
        return album.key if album is not None else track.path

    def _discord_cover(self, track):
        """The cover link, "" when there is none, or None while it is being looked up."""
        if not self.settings["discord_covers"]:
            return ""
        if youtube.is_kept(track):
            return track.cover_url
        key = self._cover_key(track)
        if key in self.discord_covers:
            return self.discord_covers[key]
        if key not in self.discord_pending:
            self.discord_pending.add(key)
            album = self.library.album_of(track)
            album_artist = track.album_artist or (album.artist if album is not None and album.artist != VARIOUS else "") or track.artist

            def work():
                url = None
                try:
                    url = self.uploader.link(cover_bytes(track.path))
                except Exception:
                    url = None
                if not url:
                    url = find_online_cover(album_artist or "", track.album or "", track.artist or "", track.name)
                GLib.idle_add(self._discord_cover_found, key, url or "")

            threading.Thread(target=work, name="discord cover", daemon=True).start()
        return None

    def _discord_cover_found(self, key, url):
        self.discord_pending.discard(key)
        self.discord_covers[key] = url
        self.update_discord()
        return False

    def update_discord(self, force=False):
        if self.discord is None:
            return False
        player = self.player
        track = player.current
        if track is None or player.stopped or not self.settings["discord_enabled"]:
            if self.discord_last is not None or force:
                self.discord.set_activity(None)
                self.discord_last = None
            return False
        playing = player.playing
        position = player.position()
        now = int(time.time() * 1000)
        start = now - int(position * 1000)
        cover = self._discord_cover(track)
        last = self.discord_last
        jam_key = self.discord_jam_key()
        if not force and last is not None and last[0] is track and last[1] == playing and last[2] == cover \
                and last[4] == texts.language() and last[5] == jam_key and (not playing or abs(last[3] - start) < 2500):
            return False
        # Give the cover search a moment, so a new song goes out once, with its picture.
        if cover is None and (last is None or last[0] is not track):
            if self.discord_wait is None:
                self.discord_wait = GLib.timeout_add(6000, self._discord_waited)
            return False
        if self.discord_wait is not None:
            GLib.source_remove(self.discord_wait)
            self.discord_wait = None
        self.discord_last = (track, playing, cover, start, texts.language(), jam_key)
        artist = track.artist or ""
        invite = self.settings["discord_jam_invite"] if self.jam.active and self.jam.code else "off"
        # In a Jam the code is in the status too, so anyone can join from Graxify on any device.
        state = (artist[:100] + "  ·  Jam " + self.jam.code) if invite != "off" else artist
        activity = {
            "type": 2,
            "details": fit(track.name),
            "state": fit(state if playing else "⏸  " + state),
        }
        if invite == "join":
            # Discord's own Join button; it can't be sent together with link buttons.
            activity["party"] = {"id": "jam-" + self.jam.code, "size": [max(1, len((self.jam.state or {}).get("members") or [])), 21]}
            activity["secrets"] = {"join": self.jam.code}
        if playing:
            timestamps = {"start": start}
            duration = player.duration()
            if duration > 0:
                timestamps["end"] = start + int(duration * 1000)
            activity["timestamps"] = timestamps
        if cover:
            assets = {"large_image": cover}
            if track.album:
                assets["large_text"] = fit(track.album)
            activity["assets"] = assets
        query = " ".join(p for p in (artist, track.name) if p).strip()
        if invite == "link":
            buttons = [{"label": t("jamDiscordJoin"), "url": "https://graxify.my.id/jam/?c=" + self.jam.code}]
            if self.settings["discord_buttons"] and query:
                from urllib.parse import quote
                while len(quote(query)) > 400:
                    query = query[:-8].rstrip()
                buttons.append({"label": t("discordSpotify"), "url": "https://open.spotify.com/search/" + quote(query)})
            activity["buttons"] = buttons
        elif self.settings["discord_buttons"] and query and invite != "join":
            from urllib.parse import quote
            while len(quote(query)) > 400:
                query = query[:-8].rstrip()
            encoded = quote(query)
            activity["buttons"] = [
                {"label": t("discordSpotify"), "url": "https://open.spotify.com/search/" + encoded},
                {"label": t("discordYouTube"), "url": "https://www.youtube.com/results?search_query=" + encoded},
            ]
        self.discord.set_activity(activity)
        return False

    def discord_jam_key(self):
        """What of the Jam shows on Discord; the status is sent again when it changes."""
        if not self.jam.active or self.settings["discord_jam_invite"] == "off":
            return ""
        return "%s/%d/%s" % (self.jam.code, len((self.jam.state or {}).get("members") or []), self.settings["discord_jam_invite"])

    def join_jam_from_discord(self, secret):
        """Someone pressed Join on a friend's Discord status."""
        from . import jam as jam_api
        code = jam_api.code_from(secret)
        if code is None:
            return False
        self.activate()
        window = self.window
        if window is not None:
            window.show_root("jam")
        if self.jam.active:
            if self.jam.code != code and window is not None:
                window.toast(t("jamAlreadyIn"))
            return False
        if not self.jam.name():
            self.settings["jam_name"] = self.account.name or os.environ.get("USER", "") or "Graxify"
        if window is not None:
            window.toast(t("jamFromDiscord") % code)
        self.jam.join(code)
        return False

    def _discord_waited(self):
        self.discord_wait = None
        track = self.player.current
        if track is not None:
            key = self._cover_key(track)
            if key not in self.discord_covers:
                self.discord_covers[key] = ""  # still searching: go without a picture for now
                self.discord_pending.discard(key)
        self.update_discord()
        return False


def register_discord_launch(app_id):
    """So Discord can start Graxify when a friend presses Join and it is not running (as games register themselves)."""
    import shutil
    import subprocess
    command = shutil.which("graxify")
    if not command or not app_id.isdigit():
        return
    folder = os.path.join(os.environ.get("XDG_DATA_HOME") or os.path.expanduser("~/.local/share"), "applications")
    name = "discord-%s.desktop" % app_id
    entry = ("[Desktop Entry]\nName=Graxify\nExec=%s %%u\nType=Application\nNoDisplay=true\n"
             "MimeType=x-scheme-handler/discord-%s;\n" % (command, app_id))
    path = os.path.join(folder, name)
    try:
        with open(path, encoding="utf-8") as handle:
            if handle.read() == entry:
                return
    except OSError:
        pass
    try:
        os.makedirs(folder, exist_ok=True)
        with open(path, "w", encoding="utf-8") as handle:
            handle.write(entry)
        subprocess.Popen(["xdg-mime", "default", name, "x-scheme-handler/discord-" + app_id],
                         stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    except OSError:
        pass


# ───────────────────────────── Main window ─────────────────────────────

class MainWindow(HomePage, SleepButton, OfflinePage, ProfilePage, FriendsPage, JamPage, YouTubePage, Gtk.ApplicationWindow):
    def __init__(self, app):
        super().__init__(application=app, title="Graxify")
        self.app = app
        self.init_youtube()
        self.init_jam()
        self.init_friends()
        self.init_profile()
        self.init_offline()
        self.init_home()
        self.settings = app.settings
        self.player = app.player
        self.covers = app.covers
        self.menus = []
        self.history = []
        self.importing = False
        self.eq_panel = None
        self.dragging_seek = False
        self.updating = False
        self.toast_timer = 0
        self.get_style_context().add_class("gx-window")
        width, height, maximized = (list(self.settings["window"]) + [1280, 800, False])[:3]
        self.set_default_size(max(760, int(width)), max(520, int(height)))
        if maximized:
            self.maximize()

        header = Gtk.HeaderBar(show_close_button=True)
        header.get_style_context().add_class("gx-headerbar")
        self.back_button = icon_button("go-previous-symbolic", t("back"), self.go_back)
        header.pack_start(self.back_button)
        self.search = Gtk.SearchEntry()
        self.search.set_placeholder_text(t("searchHint"))
        self.search.set_width_chars(38)
        self.search.connect("search-changed", self._search_changed)
        header.set_custom_title(self.search)
        header.pack_end(icon_button("emblem-system-symbolic", t("settingsTip"), self.show_settings))
        header.pack_end(icon_button("folder-new-symbolic", t("addFolderTip"), self.choose_folder))
        self.set_titlebar(header)

        root = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        middle = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL)
        middle.pack_start(self._build_sidebar(), False, False, 0)
        overlay = Gtk.Overlay()
        self.stack = Gtk.Stack()
        self.stack.set_transition_type(Gtk.StackTransitionType.CROSSFADE)
        self.stack.set_transition_duration(120)
        self.stack.get_style_context().add_class("gx-content")
        overlay.add(self.stack)
        self.toast_revealer = Gtk.Revealer()
        self.toast_revealer.set_halign(Gtk.Align.CENTER)
        self.toast_revealer.set_valign(Gtk.Align.END)
        self.toast_revealer.set_margin_bottom(18)
        self.toast_label = label("", "gx-toast", ellipsize=False)
        self.toast_revealer.add(self.toast_label)
        overlay.add_overlay(self.toast_revealer)
        overlay.set_overlay_pass_through(self.toast_revealer, True)
        middle.pack_start(overlay, True, True, 0)
        root.pack_start(middle, True, True, 0)
        root.pack_start(self._build_playerbar(), False, False, 0)
        self.add(root)

        self.connect("key-press-event", self._key)
        self.connect("delete-event", lambda *_: self.remember_size() or False)
        self.connect("destroy", self._destroyed)
        self.tick_id = GLib.timeout_add(250, self._tick)
        self.show_all()
        self.toast_revealer.set_reveal_child(False)
        self.show_root("home")
        self.update_playerbar()
        self.show_volume(self.settings["volume"])
        self.update_eq_button()

    def _destroyed(self, *_):
        if self.tick_id:
            GLib.source_remove(self.tick_id)
            self.tick_id = 0
        self.app.window_closed(self)

    def remember_size(self):
        if self.get_window() is None:
            return
        maximized = self.is_maximized()
        width, height = self.get_size()
        if maximized:
            old = self.settings["window"]
            width, height = old[0], old[1]
        self.settings["window"] = [width, height, maximized]

    def keep_menu(self, menu):
        """Menus must stay referenced while they are open."""
        self.menus = [m for m in self.menus if m.get_visible()] + [menu]

    # ── Sidebar ──

    def _build_sidebar(self):
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        box.get_style_context().add_class("gx-sidebar")
        box.set_size_request(224, -1)
        logo = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=10)
        logo.get_style_context().add_class("gx-logo-row")
        icon = asset_icon(64)
        if icon:
            pixbuf = GdkPixbuf.Pixbuf.new_from_file_at_scale(icon, 34, 34, True)
            logo.pack_start(Gtk.Image.new_from_pixbuf(pixbuf), False, False, 0)
        logo.pack_start(label("Graxify", "gx-logo"), False, False, 0)
        box.pack_start(logo, False, False, 0)

        self.nav = Gtk.ListBox()
        self.nav.get_style_context().add_class("gx-nav")
        self.nav.set_selection_mode(Gtk.SelectionMode.SINGLE)
        for key, icon_name, text in (
            ("home", "go-home-symbolic", t("fyHome")),
            ("albums", "media-optical-symbolic", t("albums")),
            ("artists", "system-users-symbolic", t("artists")),
            ("songs", "audio-x-generic-symbolic", t("songs")),
            ("favorites", "emblem-favorite-symbolic", t("favorites")),
            ("downloads", "folder-download-symbolic", t("offPage")),
            ("youtube", "web-browser-symbolic", "YouTube Music"),
            ("jam", "network-workgroup-symbolic", "Jam"),
            ("friends", "avatar-default-symbolic", t("accPage")),
            ("queue", "view-list-symbolic", t("nowPlaying")),
        ):
            self.nav.add(self._nav_row(key, icon_name, text))
        self.nav.connect("row-activated", lambda _list, row: self.show_root(row.key))
        box.pack_start(self.nav, False, False, 0)

        heading = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=2)
        heading.get_style_context().add_class("gx-playlists-heading")
        heading.pack_start(label(t("playlists"), "gx-sidebar-heading"), True, True, 0)
        import_button = icon_button("document-open-symbolic", t("importPlaylist"), None)
        import_button.connect("clicked", lambda button: popup(self, self.import_menu(), widget=button))
        heading.pack_start(import_button, False, False, 0)
        heading.pack_start(icon_button("list-add-symbolic", t("newPlaylistTip"), lambda: self.new_playlist()), False, False, 0)
        box.pack_start(heading, False, False, 0)
        self.playlist_list = Gtk.ListBox()
        self.playlist_list.get_style_context().add_class("gx-nav")
        self.playlist_list.connect("row-activated", lambda _list, row: self.open_playlist(row.key[len("playlist:"):]))
        self.playlist_list.connect("button-press-event", self._playlist_pressed)
        scroller = Gtk.ScrolledWindow()
        scroller.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        scroller.add(self.playlist_list)
        box.pack_start(scroller, True, True, 0)
        self.status = label("", "gx-status", wrap=True)
        box.pack_start(self.status, False, False, 0)
        self.refresh_playlists()
        return box

    def _nav_row(self, key, icon_name, text):
        row = Gtk.ListBoxRow()
        row.key = key
        inner = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=12)
        inner.pack_start(Gtk.Image.new_from_icon_name(icon_name, Gtk.IconSize.MENU), False, False, 0)
        inner.pack_start(label(text), True, True, 0)
        row.add(inner)
        return row

    def refresh_playlists(self):
        for child in self.playlist_list.get_children():
            child.destroy()
        playlists = self.settings.playlists
        for playlist in playlists:
            self.playlist_list.add(self._nav_row("playlist:" + playlist["id"],
                                                 "system-users-symbolic" if is_collab(playlist) else "view-list-bullet-symbolic",
                                                 playlist["name"]))
        if not playlists:
            row = Gtk.ListBoxRow()
            row.key = "none"
            row.set_activatable(False)
            row.set_selectable(False)
            row.add(label(t("noPlaylists"), "gx-muted gx-small", wrap=True))
            self.playlist_list.add(row)
        self.playlist_list.show_all()
        self._select_sidebar()

    def _select_sidebar(self):
        key = self.history[0][0] if self.history else None
        if isinstance(key, tuple):
            key = key[0] + ":" + key[1] if key[0] == "playlist" else None
        for list_box in (self.nav, self.playlist_list):
            match = None
            for row in list_box.get_children():
                if getattr(row, "key", None) == key:
                    match = row
            if match is not None:
                list_box.select_row(match)
            else:
                list_box.unselect_all()

    def _playlist_pressed(self, list_box, event):
        if event.type != Gdk.EventType.BUTTON_PRESS or event.button != 3:
            return False
        row = list_box.get_row_at_y(int(event.y))
        if row is None or not row.key.startswith("playlist:"):
            return True
        playlist_id = row.key[len("playlist:"):]
        popup(self, self.playlist_menu(playlist_id), event)
        return True

    def playlist_menu(self, playlist_id):
        playlist = self.settings.playlist(playlist_id)
        tracks = self.playlist_tracks(playlist)
        menu = Gtk.Menu()
        menu.append(menu_item(t("play"), lambda: self.play_tracks(tracks, 0, False), sensitive=bool(tracks)))
        menu.append(menu_item(t("shuffle"), lambda: self.play_tracks(tracks, 0, True), sensitive=bool(tracks)))
        menu.append(menu_item(t("addToQueue"), lambda: self.add_to_queue(tracks), sensitive=bool(tracks)))
        menu.append(Gtk.SeparatorMenuItem())
        menu.append(menu_item(t("rename"), lambda: self.rename_playlist(playlist_id)))
        menu.append(menu_item(t("exportPlaylist"), lambda: self.export_playlist(playlist_id)))
        menu.append(menu_item(t("delete"), lambda: self.delete_playlist(playlist_id)))
        return menu

    def set_status(self, text):
        self.status.set_text(text)
        self.status.set_visible(bool(text))

    def refresh_empty(self):
        """Switches an empty library page between "scanning" and "no music"."""
        top = self.history[-1] if self.history else None
        if top is not None and top[0] in ("albums", "artists", "songs") and not self.app.library.tracks:
            self._rebuild_top()

    # ── Navigation ──

    def _push(self, key, factory):
        widget = factory()
        if widget is None:
            return
        self.history.append([key, factory, widget])
        self._show(widget)

    def _show(self, widget):
        if widget.get_parent() is None:
            self.stack.add(widget)
        widget.show_all()
        self.stack.set_visible_child(widget)
        self.back_button.set_sensitive(len(self.history) > 1)
        self.search.set_placeholder_text(t("ytSearch") if self.is_youtube_root() else t("searchHint"))
        self._select_sidebar()

    def show_root(self, key):
        if key in ("albums", "artists", "songs"):
            self.settings["view"] = key
        if self.search.get_text():
            self.updating = True
            self.search.set_text("")
            self.updating = False
        for entry in self.history:
            if entry[2] is not None:
                entry[2].destroy()
        self.history = []
        self._push(key, lambda: self._root_page(key))

    def go_back(self):
        if len(self.history) <= 1:
            return
        key, _factory, widget = self.history.pop()
        if key == "search" and self.search.get_text():
            self.updating = True
            self.search.set_text("")
            self.updating = False
        entry = self.history[-1]
        if entry[2] is None:
            entry[2] = entry[1]()
        if entry[2] is None:
            self.history.pop()
            if not self.history:
                self.show_root("albums")
                return
            self.go_back()
            return
        self._show(entry[2])
        if widget is not None:
            GLib.timeout_add(200, lambda: widget.destroy() or False)

    def _rebuild_top(self):
        entry = self.history[-1]
        old = entry[2]
        entry[2] = entry[1]()
        if entry[2] is None:
            self.history.pop()
            if old is not None:
                old.destroy()
            if self.history:
                self._rebuild_top()
            else:
                self.show_root("albums")
            return
        self._show(entry[2])
        if old is not None:
            old.destroy()

    def library_changed(self):
        """Rebuilds the open page (and, lazily, the pages behind it) after a scan."""
        for entry in self.history[:-1]:
            if entry[2] is not None:
                entry[2].destroy()
                entry[2] = None
        if self.history:
            self._rebuild_top()
        if self.search.get_text():
            self._search_changed(self.search)

    def open_album(self, album):
        key = album.key
        self._push(("album", key), lambda: self._album_page(key))

    def open_album_of(self, track):
        album = self.app.library.album_of(track)
        if album is not None:
            self.open_album(album)

    def open_artist(self, artist):
        name = artist.name
        self._push(("artist", name), lambda: self._artist_page(name))

    def open_artist_named(self, name):
        artist = self.app.library.artist(name)
        if artist is not None:
            self.open_artist(artist)
        else:
            self.toast(t("artistNotFound"))

    def open_playlist(self, playlist_id):
        for entry in self.history:
            if entry[2] is not None:
                entry[2].destroy()
        self.history = []
        self._push(("playlist", playlist_id), lambda: self._playlist_page(playlist_id))

    def _search_changed(self, entry):
        if self.updating:
            return
        text = entry.get_text().strip()
        top = self.history[-1] if self.history else None
        if self.is_youtube_root():
            if len(self.history) > 1:
                for old in self.history[1:]:
                    if old[2] is not None:
                        old[2].destroy()
                del self.history[1:]
                self.history[0][2] = None
                self._rebuild_top()
            self.youtube_search_changed()
            return
        if not text:
            if top is not None and top[0] == "search":
                self.go_back()
            return
        if top is not None and top[0] == "search":
            self._rebuild_top()
        else:
            self._push("search", self._search_page)

    # ── Pages ──

    def _page(self, header, body):
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        if header is not None:
            box.pack_start(header, False, False, 0)
        box.pack_start(body, True, True, 0)
        return box

    def _root_heading(self, title, detail, buttons=()):
        row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=10)
        row.get_style_context().add_class("gx-root-heading")
        row.pack_start(label(title, "gx-root-title"), False, False, 0)
        if detail:
            count = label(detail, "gx-muted")
            count.set_valign(Gtk.Align.BASELINE)
            row.pack_start(count, False, False, 0)
        row.pack_start(Gtk.Box(), True, True, 0)
        for button in buttons:
            row.pack_start(button, False, False, 0)
        return row

    def _play_buttons(self, tracks):
        return [
            text_button(t("play"), lambda: self.play_tracks(tracks, 0, False), "gx-accent-button", "media-playback-start-symbolic"),
            text_button(t("shuffle"), lambda: self.play_tracks(tracks, 0, True), None, "media-playlist-shuffle-symbolic"),
        ]

    def _empty_library(self):
        if self.app.scanning:
            box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=12)
            box.set_valign(Gtk.Align.CENTER)
            spinner = Gtk.Spinner()
            spinner.set_size_request(36, 36)
            spinner.start()
            box.pack_start(spinner, False, False, 0)
            box.pack_start(label(t("scanning"), "gx-muted", xalign=0.5), False, False, 0)
            return box
        if not self.settings["folders"]:
            return empty_state("folder-music-symbolic", t("emptyTitle"), t("emptyMessage"),
                               [text_button(t("addFolder"), self.choose_folder, "gx-accent-button", "folder-new-symbolic")])
        return empty_state("folder-music-symbolic", t("noMusicTitle"), t("noMusicMessage"),
                           [text_button(t("rescan"), self.app.rescan, None, "view-refresh-symbolic"),
                            text_button(t("addFolder"), self.choose_folder, None, "folder-new-symbolic")])

    def _root_page(self, key):
        library = self.app.library
        if key == "home":
            return self._home_page()
        if key == "queue" and not self.app.jam.active:
            return self._queue_page()
        if key == "youtube":
            return self._youtube_page()
        if key == "jam" or (key == "queue" and self.app.jam.active):
            return self._jam_page()
        if key == "friends":
            return self._friends_page()
        if key == "favorites":
            return self._favorites_page()
        if key == "downloads":
            return self._downloads_page()
        if not library.tracks:
            return self._page(None, self._empty_library())
        if key == "albums":
            heading = self._root_heading(t("albums"), tf("albumCount", len(library.albums)),
                                         [text_button(t("shuffleAll"), lambda: self.play_tracks(library.tracks, 0, True), None,
                                                      "media-playlist-shuffle-symbolic")])
            return self._page(heading, CoverGrid(self, library.albums, "album"))
        if key == "artists":
            heading = self._root_heading(t("artists"), tf("artistCount", len(library.artists)))
            return self._page(heading, CoverGrid(self, library.artists, "artist"))
        songs = library.songs_by_title()
        heading = self._root_heading(t("songs"), tf("songCount", len(songs)), self._play_buttons(songs))
        return self._page(heading, SongTable(self, songs))

    def _album_page(self, key):
        album = self.app.library.album_by_key.get(key)
        if album is None:
            return None
        tracks = album.tracks
        more = icon_button("view-more-symbolic", t("more"), None)
        more.connect("clicked", lambda button: popup(self, self.collection_menu(tracks, play_items=False), widget=button))
        linked = album.artist not in ("", VARIOUS)
        header = page_header(
            self, album.cover_track, t("albumKicker"), album_label(album.title), artist_label(album.artist),
            (lambda: self.open_artist_named(album.artist)) if linked else None,
            collection_detail(tracks, album.year), self._play_buttons(tracks) + [more])
        artists = {track.artist for track in tracks}
        columns = ("num", "title", "time", "format") if len(artists) <= 1 else ("num", "title", "artist", "time", "format")
        return self._page(header, SongTable(self, tracks, columns, sortable=False))

    def _artist_page(self, name):
        artist = self.app.library.artist(name)
        if artist is None:
            return None
        tracks = artist.tracks
        first = artist.albums[0].cover_track if artist.albums else None
        header = page_header(self, first, t("artistKicker"), artist_label(artist.name), None, None,
                             tf("albumCount", len(artist.albums)) + " · " + tf("songCount", len(tracks)),
                             self._play_buttons(tracks), round_cover=True)
        return self._page(header, CoverGrid(self, artist.albums, "album"))

    def favorite_tracks(self):
        tracks = [self.app.track_by_path(p) for p in self.settings.favorites]
        tracks = [track for track in tracks if track is not None]
        tracks.sort(key=lambda t_: (t_.artist.casefold(), t_.album.casefold(), t_.disc, t_.track))
        return tracks

    def _favorites_page(self):
        tracks = self.favorite_tracks()
        header = page_header(self, False, t("playlistKicker"), t("favorites"), None, None,
                             collection_detail(tracks) if tracks else "", self._play_buttons(tracks) if tracks else [])
        if not tracks:
            return self._page(header, empty_state("emblem-favorite-symbolic", t("noFavoritesTitle"), t("noFavorites")))

        def remove(indexes):
            self.settings.favorites.difference_update(table.tracks[i].path for i in indexes)
            self.settings.save_soon()
            self._rebuild_top()
            self.update_playerbar()
            self.toast(t("removedFromFavorites"))

        owner = types.SimpleNamespace(delete=remove)
        table = SongTable(self, tracks, owner=owner)
        return self._page(header, table)

    def playlist_tracks(self, playlist):
        if playlist is None:
            return []
        tracks = [self.app.track_by_path(p) for p in playlist["paths"]]
        return [track for track in tracks if track is not None]

    def _playlist_page(self, playlist_id):
        playlist = self.settings.playlist(playlist_id)
        if playlist is None:
            return None
        tracks = self.playlist_tracks(playlist)
        social = self.app.social
        collab = is_collab(playlist)
        buttons = (self._play_buttons(tracks) if tracks else [])
        if collab:
            invite = text_button(t("soInvite"), lambda: None, None, "contact-new-symbolic")
            invite.connect("clicked", lambda button: self.invite_menu(playlist_id, button))
            buttons.append(invite)
        elif self.app.account.signed_in:
            buttons.append(text_button(t("soMake"), lambda: self.make_collaborative(playlist_id), None, "system-users-symbolic"))
        if social.owns(playlist_id):
            buttons.append(text_button(t("rename"), lambda: self.rename_playlist(playlist_id), None, "document-edit-symbolic"))
        buttons += [
            icon_button("document-save-symbolic", t("exportPlaylist"), lambda: self.export_playlist(playlist_id)),
            icon_button("user-trash-symbolic", t("deletePlaylist") if social.owns(playlist_id) else t("soLeave"),
                        lambda: self.delete_playlist(playlist_id)),
        ]
        missing = len(playlist["paths"]) - len(tracks)
        detail = collection_detail(tracks) if tracks else tf("songCount", 0)
        if missing > 0:
            detail += " · " + tf("missingSongs", missing)
        view = social.view(playlist_id) if collab else None
        if view is not None:
            names = [t("prYou") if m.get("handle") == self.app.account.handle else (m.get("name") or "@" + m.get("handle", ""))
                     for m in view.get("members") or []]
            detail += "\n" + tf("soWith", ", ".join(names)) + "  ·  " + tf("soBy", view.get("owner") or "")
        header = page_header(self, tracks[0] if tracks else None, t("playlistKicker"), playlist["name"], None, None, detail, buttons)
        if not tracks:
            return self._page(header, empty_state("view-list-bullet-symbolic", t("emptyPlaylistTitle"), t("emptyPlaylist")))

        def remove(indexes):
            paths = list(playlist["paths"])
            for i in sorted(indexes, reverse=True):
                path = table.tracks[i].path
                if path in paths:
                    paths.remove(path)
            self.settings.set_playlist_paths(playlist_id, paths)
            self._rebuild_top()
            self.toast(t("removedFromPlaylist"))

        def move(indexes, offset):
            paths = list(playlist["paths"])
            visible = [p for p in paths if self.app.track_by_path(p) is not None]
            chosen = sorted(set(indexes), reverse=offset > 0)
            moved = []
            for i in chosen:
                target = i + offset
                if not 0 <= target < len(visible) or (target in chosen and target not in moved):
                    continue
                a, b = paths.index(visible[i]), paths.index(visible[target])
                paths[a], paths[b] = paths[b], paths[a]
                visible[i], visible[target] = visible[target], visible[i]
                moved.append(target)
            self.settings.set_playlist_paths(playlist_id, paths)
            table.set_tracks(self.playlist_tracks(playlist))
            table.select_indexes(moved)

        owner = types.SimpleNamespace(
            delete=remove,
            move=move,
            menu_extra=lambda indexes: [(t("removeFromPlaylist"), lambda: remove(indexes))],
        )
        table = SongTable(self, tracks, ("num", "title", "artist", "album", "time", "format"), sortable=False, owner=owner)
        for row in table.store:
            row[2] = str(row.path.get_indices()[0] + 1)
        return self._page(header, table)

    def _queue_page(self):
        player = self.player
        header = self._root_heading(t("nowPlaying"), tf("songCount", len(player.items)) if player.items else "",
                                    [text_button(t("clearUpcoming"), player.clear_upcoming, None, "edit-clear-all-symbolic")]
                                    if player.index + 1 < len(player.items) else [])
        if not player.items:
            return self._page(header, empty_state("view-list-symbolic", t("queueEmptyTitle"), t("queueEmpty")))

        owner = types.SimpleNamespace(
            activate=lambda _tracks, index: player.jump(index),
            delete=lambda indexes: player.remove(indexes),
            move=lambda indexes, offset: self._move_queue(table, indexes, offset),
            playing_index=lambda: player.index,
            menu_extra=lambda indexes: [(t("removeFromQueue"), lambda: player.remove(indexes))],
        )
        table = SongTable(self, player.items, ("title", "artist", "album", "time", "format"), sortable=False, owner=owner)
        handler = player.connect("queue-changed", lambda *_: self._queue_changed(table))
        table.connect("destroy", lambda *_: player.disconnect(handler))
        GLib.idle_add(lambda: table.scroll_to_playing() or False)
        return self._page(header, table)

    def _queue_changed(self, table):
        if len(self.player.items) == 0 or (len(table.tracks) == 0) != (len(self.player.items) == 0):
            self._rebuild_top()
            return
        selected = [table.tracks[i] for i in table.selected()]
        table.set_tracks(self.player.items)
        table.select_indexes([i for i, t_ in enumerate(self.player.items) if t_ in selected])

    def _move_queue(self, table, indexes, offset):
        player = self.player
        chosen = sorted(set(indexes), reverse=offset > 0)
        moved = []
        for i in chosen:
            if 0 <= i + offset < len(player.items):
                player.move(i, offset)
                moved.append(i + offset)
        table.select_indexes(moved)

    def _search_page(self):
        text = self.search.get_text().strip()
        results = self.app.library.search(text)
        heading = self._root_heading(tf("resultsFor", text), tf("songCount", len(results)),
                                     self._play_buttons(results) if results else [])
        if not results:
            return self._page(heading, empty_state("edit-find-symbolic", t("noResults"), t("noResultsHint")))
        return self._page(heading, SongTable(self, results))

    # ── Menus ──

    def song_menu(self, tracks, extra=(), play=None):
        menu = Gtk.Menu()
        menu.append(menu_item(t("play"), play or (lambda: self.play_tracks(tracks, 0))))
        menu.append(menu_item(t("playNext"), lambda: self.play_next(tracks)))
        menu.append(menu_item(t("addToQueue"), lambda: self.add_to_queue(tracks)))
        menu.append(menu_item(t("addToPlaylist"), submenu=self.playlist_submenu(tracks)))
        paths = [track.path for track in tracks]
        favorite = all(self.settings.is_favorite(p) for p in paths)
        menu.append(menu_item(t("removeFavorite") if favorite else t("addFavorite"), lambda: self.toggle_favorite(tracks)))
        menu.append(Gtk.SeparatorMenuItem())
        if len(tracks) == 1:
            menu.append(menu_item(t("songRadio"), lambda: self.app.song_radio(tracks[0])))
        if len(tracks) == 1 and not youtube.is_kept(tracks[0]):
            track = tracks[0]
            album = self.app.library.album_of(track)
            menu.append(menu_item(t("goToAlbum"), lambda: self.open_album_of(track), sensitive=album is not None))
            artist_name = album.artist if album is not None and album.artist not in ("", VARIOUS) else track.artist
            menu.append(menu_item(t("goToArtist"), lambda: self.open_artist_named(artist_name),
                                  sensitive=bool(artist_name) and self.app.library.artist(artist_name) is not None))
            menu.append(menu_item(t("openFolder"), lambda: open_location(track.folder)))
        download = self.offline_menu_item(tracks)
        if download is not None:
            menu.append(menu_item(*download))
        for text, callback in extra:
            menu.append(menu_item(text, callback))
        return menu

    def collection_menu(self, tracks, extra=(), play_items=True):
        menu = Gtk.Menu()
        if play_items:
            menu.append(menu_item(t("play"), lambda: self.play_tracks(tracks, 0, False)))
            menu.append(menu_item(t("shuffle"), lambda: self.play_tracks(tracks, 0, True)))
        menu.append(menu_item(t("playNext"), lambda: self.play_next(tracks)))
        menu.append(menu_item(t("addToQueue"), lambda: self.add_to_queue(tracks)))
        menu.append(menu_item(t("addToPlaylist"), submenu=self.playlist_submenu(tracks)))
        if tracks and not youtube.is_kept(tracks[0]):
            menu.append(menu_item(t("openFolder"), lambda: open_location(tracks[0].folder)))
        if any(offline.can_save(track) for track in tracks):
            menu.append(menu_item(t("offSaveAll"), lambda: self.save_offline(tracks)))
        for text, callback in extra:
            menu.append(menu_item(text, callback))
        return menu

    def playlist_submenu(self, tracks):
        submenu = Gtk.Menu()
        for playlist in self.settings.playlists:
            playlist_id = playlist["id"]
            submenu.append(menu_item(playlist["name"], lambda pid=playlist_id: self.add_to_playlist(pid, tracks)))
        if self.settings.playlists:
            submenu.append(Gtk.SeparatorMenuItem())
        submenu.append(menu_item(t("newPlaylistMenu"), lambda: self.new_playlist(tracks)))
        return submenu

    # ── Actions ──

    def play_tracks(self, tracks, start=0, shuffle=None):
        if tracks:
            self.player.play_list(tracks, start, shuffle=shuffle if shuffle is not None else self.player.shuffle)

    def play_next(self, tracks):
        self.player.play_next(tracks)
        self.toast(tf("willPlayNext", len(tracks)) if len(tracks) > 1 else t("willPlayNextOne"))

    def add_to_queue(self, tracks):
        self.player.add_to_queue(tracks)
        self.toast(tf("addedToQueue", len(tracks)) if len(tracks) > 1 else t("addedToQueueOne"))

    def toggle_favorite(self, tracks):
        added = self.settings.toggle_favorite([track.path for track in tracks])
        self.toast(t("addedToFavorites") if added else t("removedFromFavorites"))
        self.update_playerbar()
        top = self.history[-1] if self.history else None
        if top is not None and top[0] == "favorites":
            self._rebuild_top()

    def add_to_playlist(self, playlist_id, tracks):
        added = self.settings.add_to_playlist(playlist_id, [track.path for track in tracks])
        playlist = self.settings.playlist(playlist_id)
        self.toast(tf("addedToPlaylist", added, playlist["name"]) if added else tf("alreadyInPlaylist", playlist["name"]))
        top = self.history[-1] if self.history else None
        if top is not None and top[0] == ("playlist", playlist_id):
            self._rebuild_top()

    def new_playlist(self, tracks=()):
        number = len(self.settings.playlists) + 1
        name = ask_text(self, t("newPlaylist"), None, tf("playlistDefault", number), t("create"))
        if name is None:
            return
        playlist = self.settings.create_playlist(name, [track.path for track in tracks])
        self.refresh_playlists()
        if tracks:
            self.toast(tf("addedToPlaylist", len(playlist["paths"]), name))
        else:
            self.open_playlist(playlist["id"])

    def rename_playlist(self, playlist_id):
        playlist = self.settings.playlist(playlist_id)
        if playlist is None:
            return
        name = ask_text(self, t("renamePlaylist"), None, playlist["name"], t("save"))
        if name is None:
            return
        self.settings.rename_playlist(playlist_id, name)
        if is_collab(playlist):
            self.app.social.rename(playlist_id, name, lambda error: self.toast(self._account_error(error)))
        self.refresh_playlists()
        top = self.history[-1] if self.history else None
        if top is not None and top[0] == ("playlist", playlist_id):
            self._rebuild_top()

    def delete_playlist(self, playlist_id):
        playlist = self.settings.playlist(playlist_id)
        if playlist is None:
            return
        if not confirm(self, t("deletePlaylistTitle"), tf("deletePlaylistMessage", playlist["name"]), t("delete")):
            return
        if is_collab(playlist):
            self.app.social.remove(playlist_id)
        self.settings.delete_playlist(playlist_id)
        self.refresh_playlists()
        if self.history and self.history[0][0] == ("playlist", playlist_id):
            self.show_root("home")

    def make_collaborative(self, playlist_id):
        def done(new_id):
            self.refresh_playlists()
            self.open_playlist(new_id)
            playlist = self.settings.playlist(new_id)
            self.toast(tf("soMade", playlist["name"] if playlist else ""))
        self.app.social.make_collaborative(playlist_id, done, lambda error: self.toast(self._account_error(error)))

    def invite_menu(self, playlist_id, button):
        """Mutuals to invite, as a menu under the button."""
        view = self.app.social.view(playlist_id) or {}
        inside = {m.get("handle") for m in view.get("members") or []}

        def show():
            menu = Gtk.Menu()
            mutuals = [f for f in (self.friends or {}).get("following") or [] if f.get("mutual") and f.get("handle") not in inside]
            for friend in mutuals:
                handle = friend.get("handle", "")
                menu.append(menu_item("%s  @%s" % (friend.get("name", ""), handle),
                                      lambda h=handle: self.app.social.invite(
                                          playlist_id, h, lambda: (self.toast(tf("soInvited", h, (self.settings.playlist(playlist_id) or {}).get("name", ""))),
                                                                   self._rebuild_top()),
                                          lambda error: self.toast(self._account_error(error)))))
            if not mutuals:
                menu.append(menu_item(t("soInviteNone"), sensitive=False))
            popup(self, menu, widget=button)
        if self.friends is None:
            def loaded(reply):
                self.friends = reply
                show()
            self._account_call("GET", "/friends", None, loaded)
        else:
            show()

    def import_menu(self):
        menu = Gtk.Menu()
        menu.append(menu_item(t("importLink"), self.import_link))
        menu.append(menu_item(t("importFile"), self.import_playlist))
        menu.append(menu_item(t("importHistory"), self.import_history))
        return menu

    def import_history(self, paths=None):
        """Listening history from Spotify, YouTube Music or Apple Music: the most played songs become a playlist,
        the latest ones go to recently played."""
        if self.importing:
            self.toast(t("importBusy"))
            return
        if paths is None:
            chooser = Gtk.FileChooserNative.new(t("importHistory"), self, Gtk.FileChooserAction.OPEN, t("open"), t("cancel"))
            chooser.set_select_multiple(True)
            file_filter = Gtk.FileFilter()
            file_filter.set_name(t("historyFilter"))
            for pattern in ("*.json", "*.html", "*.csv", "*.zip"):
                file_filter.add_pattern(pattern)
                file_filter.add_pattern(pattern.upper())
            chooser.add_filter(file_filter)
            if chooser.run() != Gtk.ResponseType.ACCEPT:
                return
            paths = chooser.get_filenames()
        self.importing = True
        self.toast(t("historyReading"))
        self.app.in_background(lambda: history.read(paths), self._match_history, self._history_failed)

    def _history_failed(self, error):
        self.importing = False
        self.toast(str(error))

    def _match_history(self, songs):
        if not songs:
            self.importing = False
            self.toast(t("historyNothing"))
            return
        top, recent = history.choose(songs)
        heard = top + [song for song in recent if song not in top]
        name = t("historyPlaylist")
        self.toast(tf("importProgress", name, 0, len(heard)))

        def progress(done, total):
            GLib.idle_add(lambda: self.toast(tf("importProgress", name, done, total)) and False)
        library_tracks = list(self.app.library.tracks)
        wanted = [history.wanted(song) for song in heard]
        self.app.in_background(lambda: imports.match(wanted, library_tracks, progress),
                               lambda results: self._finish_history(name, heard, results, len(top), recent),
                               self._import_failed)

    def _finish_history(self, name, heard, results, top_count, recent):
        self.importing = False
        found = {}
        for song, track in zip(heard, results):
            if track is not None:
                found[song] = self.app.remember_youtube(track) if youtube.is_youtube(track) else track
        if not found:
            self.toast(t("importNothing"))
            return
        # Recently played keeps what was played here; the imported songs come after it, newest first.
        added = 0
        for song in recent:
            track = found.get(song)
            if track is None or not youtube.is_youtube(track) or track in self.app.youtube_recent:
                continue
            if len(self.app.youtube_recent) >= RECENT_LIMIT:
                break
            self.app.youtube_recent.append(track)
            added += 1
        paths = list(dict.fromkeys(found[song].path for song in heard[:top_count] if song in found))
        playlist = None
        if paths:
            playlist = next((p for p in self.settings.playlists if p["name"] == name), None)
            if playlist is None:
                playlist = self.settings.create_playlist(name, paths)
            else:
                self.settings.set_playlist_paths(playlist["id"], paths)
        self.settings.save_soon()
        self.refresh_playlists()
        if playlist is not None:
            self.open_playlist(playlist["id"])
        self.toast(tf("historyDone", len(paths), added))
        # Blends follow the new history right away.
        self.app.account.taste_shared = 0.0
        self.share_taste(False)

    def import_link(self, link=None):
        """A playlist from Spotify, YouTube / YouTube Music or Apple Music: each song found here or on YouTube Music."""
        if link is None:
            link = ask_text(self, t("importLinkTitle"), t("importLinkMessage"), "", t("importConfirm"))
        if not link:
            return
        if not imports.understands(link):
            self.toast(t("importNotPlaylist"))
            return
        if self.importing:
            self.toast(t("importBusy"))
            return
        self.importing = True
        self.toast(t("importReading"))
        self.app.in_background(lambda: imports.read(link), lambda result: self._match_and_create(*result), self._import_failed)

    def _import_failed(self, error):
        self.importing = False
        if isinstance(error, imports.PrivatePlaylist):
            self.toast(t("importPrivate"))
        elif isinstance(error, imports.NotAPlaylist) or str(error) == "not-a-playlist":
            self.toast(t("importNotPlaylist"))
        else:
            self.toast(describe_error(error))

    def _match_and_create(self, name, songs):
        if not songs:
            self.importing = False
            self.toast(t("importNotPlaylist"))
            return
        name = name.strip() or t("importDefaultName")
        self.importing = True
        self.toast(tf("importProgress", name, 0, len(songs)))

        def progress(done, total):
            GLib.idle_add(lambda: self.toast(tf("importProgress", name, done, total)) and False)
        library_tracks = list(self.app.library.tracks)
        self.app.in_background(lambda: imports.match(songs, library_tracks, progress),
                               lambda results: self._finish_import(name, results), self._import_failed)

    def _finish_import(self, name, results):
        self.importing = False
        paths = []
        for track in results:
            if track is None:
                continue
            if youtube.is_youtube(track):
                track = self.app.remember_youtube(track)
            if track.path not in paths:
                paths.append(track.path)
        if not paths:
            self.toast(t("importNothing"))
            return
        playlist = self.settings.create_playlist(name, paths)
        self.refresh_playlists()
        self.open_playlist(playlist["id"])
        missing = sum(1 for track in results if track is None)
        message = tf("importDone", playlist["name"], len(results) - missing, len(results))
        self.toast(message + (tf("importNotFound", missing) if missing else ""))

    def import_playlist(self):
        chooser = Gtk.FileChooserNative.new(t("importFile"), self, Gtk.FileChooserAction.OPEN, t("open"), t("cancel"))
        file_filter = Gtk.FileFilter()
        file_filter.set_name(t("importFileFilter"))
        for pattern in ("*.m3u", "*.m3u8", "*.csv", "*.txt"):
            file_filter.add_pattern(pattern)
            file_filter.add_pattern(pattern.upper())
        chooser.add_filter(file_filter)
        if chooser.run() != Gtk.ResponseType.ACCEPT:
            return
        self.import_file(chooser.get_filename())

    def import_file(self, path):
        paths = []
        try:
            with open(path, "rb") as handle:
                raw = handle.read()
            text = raw.decode("utf-8-sig") if path.lower().endswith(".m3u8") else raw.decode("utf-8", "replace")
        except OSError as error:
            self.toast(str(error))
            return
        if path.lower().endswith((".csv", ".txt")):
            if self.importing:
                self.toast(t("importBusy"))
                return
            self._match_and_create(os.path.splitext(os.path.basename(path))[0], imports.from_text(text.lstrip("\ufeff")))
            return
        base = os.path.dirname(path)
        for line in text.splitlines():
            line = line.strip()
            if not line or line.startswith("#"):
                continue
            if line.startswith("file://"):
                try:
                    line = GLib.filename_from_uri(line)[0]
                except GLib.Error:
                    continue
            elif "://" in line:
                continue
            line = line.replace("\\", "/") if not os.path.exists(line) else line
            paths.append(os.path.normpath(os.path.join(base, line)))
        name = os.path.splitext(os.path.basename(path))[0]
        playlist = self.settings.create_playlist(name, paths)
        self.refresh_playlists()
        self.open_playlist(playlist["id"])
        found = len(self.playlist_tracks(playlist))
        self.toast(tf("imported", found, len(playlist["paths"])))

    def export_playlist(self, playlist_id):
        playlist = self.settings.playlist(playlist_id)
        if playlist is None:
            return
        chooser = Gtk.FileChooserNative.new(t("exportPlaylist"), self, Gtk.FileChooserAction.SAVE, t("save"), t("cancel"))
        chooser.set_do_overwrite_confirmation(True)
        chooser.set_current_name(playlist["name"].replace("/", "-") + ".m3u8")
        if chooser.run() != Gtk.ResponseType.ACCEPT:
            return
        path = chooser.get_filename()
        by_path = self.app.library.by_path
        lines = ["#EXTM3U"]
        for song_path in playlist["paths"]:
            track = by_path.get(song_path)
            if track is not None:
                lines.append("#EXTINF:%d,%s" % (int(track.duration), " - ".join(p for p in (track.artist, track.name) if p)))
            lines.append(song_path)
        try:
            with open(path, "w", encoding="utf-8") as handle:
                handle.write("\n".join(lines) + "\n")
            self.toast(t("exported"))
        except OSError as error:
            self.toast(str(error))

    def choose_folder(self, parent=None):
        chooser = Gtk.FileChooserNative.new(t("chooseFolder"), parent or self, Gtk.FileChooserAction.SELECT_FOLDER, t("add"), t("cancel"))
        chooser.set_select_multiple(True)
        music = GLib.get_user_special_dir(GLib.UserDirectory.DIRECTORY_MUSIC)
        if music and os.path.isdir(music):
            chooser.set_current_folder(music)
        if chooser.run() == Gtk.ResponseType.ACCEPT:
            folders = chooser.get_filenames()
            if folders:
                self.app.add_folders(folders)

    def confirm_remove_folder(self, folder, parent=None):
        if confirm(parent or self, t("removeFolderTitle"), tf("removeFolderMessage", folder), t("remove")):
            self.app.remove_folder(folder)

    def show_settings(self):
        app = self.app
        if app.settings_window is not None:
            app.settings_window.present()
            return
        window = SettingsWindow(self)
        app.settings_window = window
        window.connect("destroy", lambda *_: setattr(app, "settings_window", None))
        window.show_all()
        window.present()

    def toggle_settings(self):
        if self.app.settings_window is not None:
            self.app.settings_window.destroy()
        else:
            self.show_settings()

    def show_equalizer(self):
        if self.eq_panel is None:
            self.eq_panel = EqualizerPanel(self, self.eq_button)
            self.eq_panel.connect("closed", lambda *_: self.eq_button.set_active(False))
        self.eq_panel.load()
        self.eq_panel.show_all()
        self.eq_panel.popup()
        self.eq_button.set_active(True)

    def toggle_equalizer(self):
        if self.eq_panel is not None and self.eq_panel.get_visible():
            self.eq_panel.popdown()
        else:
            self.show_equalizer()

    def update_eq_button(self):
        context = self.eq_button.get_style_context()
        if self.settings["eq_enabled"]:
            context.add_class("gx-on")
        else:
            context.remove_class("gx-on")

    def toast(self, text):
        self.toast_label.set_text(text)
        self.toast_revealer.set_reveal_child(True)
        if self.toast_timer:
            GLib.source_remove(self.toast_timer)
        self.toast_timer = GLib.timeout_add(2800, self._hide_toast)

    def _hide_toast(self):
        self.toast_timer = 0
        self.toast_revealer.set_reveal_child(False)
        return False

    # ── Player bar ──

    def _build_playerbar(self):
        bar = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=18)
        bar.get_style_context().add_class("gx-playerbar")

        left = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=12)
        left.set_size_request(320, -1)
        self.np_cover = Gtk.Image.new_from_pixbuf(placeholder(60, 6))
        cover_button = Gtk.Button()
        cover_button.set_relief(Gtk.ReliefStyle.NONE)
        cover_button.get_style_context().add_class("gx-flat")
        cover_button.add(self.np_cover)
        cover_button.set_tooltip_text(t("goToAlbum"))
        cover_button.connect("clicked", lambda *_: self.player.current and self.open_album_of(self.player.current))
        left.pack_start(cover_button, False, False, 0)
        texts_box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=1)
        texts_box.set_valign(Gtk.Align.CENTER)
        self.np_title = label("", "gx-np-title")
        self.np_artist = Gtk.Button(label="")
        self.np_artist.set_relief(Gtk.ReliefStyle.NONE)
        self.np_artist.get_style_context().add_class("gx-np-artist")
        self.np_artist.set_halign(Gtk.Align.START)
        self.np_artist.connect("clicked", self._artist_clicked)
        self.np_format = label("", "gx-np-format")
        texts_box.pack_start(self.np_title, False, False, 0)
        texts_box.pack_start(self.np_artist, False, False, 0)
        texts_box.pack_start(self.np_format, False, False, 0)
        left.pack_start(texts_box, True, True, 0)
        bar.pack_start(left, False, False, 0)

        center = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=2)
        center.set_valign(Gtk.Align.CENTER)
        controls = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=10)
        controls.set_halign(Gtk.Align.CENTER)
        self.shuffle_button = icon_button("media-playlist-shuffle-symbolic", t("shuffle"), lambda: self.player.set_shuffle(not self.player.shuffle), css="gx-toggle")
        self.repeat_button = icon_button("media-playlist-repeat-symbolic", t("repeat"), self.player.cycle_repeat, css="gx-toggle")
        self.play_button = icon_button("media-playback-start-symbolic", t("playPause"), self._play_clicked, Gtk.IconSize.LARGE_TOOLBAR, "gx-play")
        controls.pack_start(self.shuffle_button, False, False, 0)
        controls.pack_start(icon_button("media-skip-backward-symbolic", t("previous"), self.player.previous, Gtk.IconSize.LARGE_TOOLBAR), False, False, 0)
        controls.pack_start(self.play_button, False, False, 0)
        controls.pack_start(icon_button("media-skip-forward-symbolic", t("next"), self.player.next, Gtk.IconSize.LARGE_TOOLBAR), False, False, 0)
        controls.pack_start(self.repeat_button, False, False, 0)
        center.pack_start(controls, False, False, 0)
        seek_row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        self.time_label = label("0:00", "gx-time", xalign=1.0, ellipsize=False)
        self.time_label.set_width_chars(6)
        self.seek = Gtk.Scale.new_with_range(Gtk.Orientation.HORIZONTAL, 0, 1, 1)
        self.seek.set_draw_value(False)
        self.seek.get_style_context().add_class("gx-seek")
        self.seek.connect("button-press-event", lambda *_: setattr(self, "dragging_seek", True) or False)
        self.seek.connect("button-release-event", self._seek_released)
        self.seek.connect("change-value", self._seek_changed)
        self.duration_label = label("0:00", "gx-time", ellipsize=False)
        self.duration_label.set_width_chars(6)
        seek_row.pack_start(self.time_label, False, False, 0)
        seek_row.pack_start(self.seek, True, True, 0)
        seek_row.pack_start(self.duration_label, False, False, 0)
        center.pack_start(seek_row, False, False, 0)
        bar.pack_start(center, True, True, 0)

        right = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=6)
        right.set_valign(Gtk.Align.CENTER)
        self.favorite_button = icon_button("emblem-favorite-symbolic", t("addFavorite"), self._favorite_clicked, css="gx-toggle")
        right.pack_start(self.favorite_button, False, False, 0)
        right.pack_start(icon_button("emblem-shared-symbolic", t("fyShareTip"), self.share_now_playing), False, False, 0)
        self.eq_button = Gtk.ToggleButton(label="EQ")
        self.eq_button.set_relief(Gtk.ReliefStyle.NONE)
        self.eq_button.get_style_context().add_class("gx-eq-button")
        self.eq_button.set_tooltip_text(t("equalizerTip"))
        self.eq_button.set_focus_on_click(False)
        self.eq_button.connect("clicked", self._eq_clicked)
        right.pack_start(self.make_sleep_button(), False, False, 0)
        right.pack_start(self.eq_button, False, False, 0)
        right.pack_start(Gtk.Image.new_from_icon_name("audio-volume-high-symbolic", Gtk.IconSize.BUTTON), False, False, 4)
        self.volume = Gtk.Scale.new_with_range(Gtk.Orientation.HORIZONTAL, 0, 1, 0.02)
        self.volume.set_draw_value(False)
        self.volume.set_size_request(118, -1)
        self.volume.get_style_context().add_class("gx-volume")
        self.volume.connect("value-changed", self._volume_changed)
        right.pack_start(self.volume, False, False, 0)
        bar.pack_start(right, False, False, 0)
        return bar

    def _eq_clicked(self, button):
        if self.updating:
            return
        if button.get_active():
            if self.eq_panel is None or not self.eq_panel.get_visible():
                self.show_equalizer()
        elif self.eq_panel is not None and self.eq_panel.get_visible():
            self.eq_panel.popdown()

    def _play_clicked(self):
        if self.player.current is None:
            tracks = self.app.library.songs_by_title()
            if tracks:
                self.play_tracks(tracks, 0, True)
            return
        self.player.toggle()

    def _artist_clicked(self, *_):
        track = self.player.current
        if track is None:
            return
        album = self.app.library.album_of(track)
        name = album.artist if album is not None and album.artist not in ("", VARIOUS) else track.artist
        if name:
            self.open_artist_named(name)

    def _favorite_clicked(self):
        track = self.player.current
        if track is not None:
            self.toggle_favorite([track])

    def _volume_changed(self, scale):
        if not self.updating:
            self.app.set_volume(scale.get_value())

    def show_volume(self, value):
        if abs(self.volume.get_value() - value) > 0.001:
            self.updating = True
            self.volume.set_value(value)
            self.updating = False

    def _seek_changed(self, _scale, _scroll, value):
        if not self.dragging_seek:
            self.player.seek(max(0.0, value))
        self.time_label.set_text(format_time(value))
        return False

    def _seek_released(self, scale, _event):
        self.dragging_seek = False
        self.player.seek(max(0.0, scale.get_value()))
        return False

    def _tick(self):
        player = self.player
        if player.current is None:
            return True
        duration = player.duration()
        adjustment = self.seek.get_adjustment()
        if duration > 0 and abs(adjustment.get_upper() - duration) > 0.5:
            adjustment.set_upper(duration)
            self.duration_label.set_text(format_time(duration))
        if not self.dragging_seek:
            position = player.position()
            self.seek.set_value(position)
            self.time_label.set_text(format_time(position))
        return True

    def update_playerbar(self):
        player = self.player
        track = player.current
        playing = player.playing
        self.play_button.set_image(Gtk.Image.new_from_icon_name(
            "media-playback-pause-symbolic" if playing else "media-playback-start-symbolic", Gtk.IconSize.LARGE_TOOLBAR))
        self.play_button.set_tooltip_text(t("pause") if playing else t("play"))
        # In a Jam the shared queue decides what comes next.
        self.shuffle_button.set_visible(not self.app.jam.active)
        self.repeat_button.set_visible(not self.app.jam.active)
        self._set_toggle(self.shuffle_button, player.shuffle)
        self._set_toggle(self.repeat_button, player.repeat != "off")
        self.repeat_button.set_image(Gtk.Image.new_from_icon_name(
            "media-playlist-repeat-song-symbolic" if player.repeat == "one" else "media-playlist-repeat-symbolic", Gtk.IconSize.BUTTON))
        self.repeat_button.set_tooltip_text(t("repeat_" + player.repeat))
        if track is None:
            self.np_title.set_text(t("nothingPlaying"))
            self.np_artist.set_label("")
            self.np_format.set_text("")
            self.np_cover.set_from_pixbuf(placeholder(60, 6))
            self.favorite_button.set_sensitive(False)
            self.seek.set_sensitive(False)
            self.set_title("Graxify")
            return
        self.seek.set_sensitive(True)
        self.np_title.set_text(track.name)
        self.np_title.set_tooltip_text(track.name)
        self.np_artist.set_label(artist_label(track.artist) if track.artist else t("unknownArtist"))
        badge = quality_badge(track)
        self.np_format.set_text((badge + "  ·  " if badge else "") + track.format_line())
        self.favorite_button.set_sensitive(True)
        favorite = self.settings.is_favorite(track.path)
        self._set_toggle(self.favorite_button, favorite)
        self.favorite_button.set_tooltip_text(t("removeFavorite") if favorite else t("addFavorite"))
        self.set_title("%s — %s" % (track.name, track.artist) if track.artist else track.name)
        if getattr(self, "_cover_path", None) != track.path:
            self._cover_path = track.path
            self.np_cover.set_from_pixbuf(placeholder(60, 6))

            def loaded(pixbuf, path=track.path):
                if pixbuf is not None and self._cover_path == path:
                    self.np_cover.set_from_pixbuf(pixbuf)
            self.covers.request(track, 60, loaded, 6)
            duration = player.duration() or track.duration
            self.seek.get_adjustment().set_upper(max(1.0, duration))
            self.duration_label.set_text(format_time(duration))

    @staticmethod
    def _set_toggle(button, active):
        context = button.get_style_context()
        if active:
            context.add_class("gx-on")
        else:
            context.remove_class("gx-on")

    # ── Keyboard ──

    def _key(self, _widget, event):
        state = event.state & Gtk.accelerator_get_default_mod_mask()
        ctrl = state == Gdk.ModifierType.CONTROL_MASK
        key = Gdk.keyval_to_lower(event.keyval)
        typing = isinstance(self.get_focus(), Gtk.Entry)
        if ctrl:
            if key == Gdk.KEY_f:
                self.search.grab_focus()
                return True
            if key == Gdk.KEY_o:
                self.choose_folder()
                return True
            if key == Gdk.KEY_comma:
                self.toggle_settings()
                return True
            if key == Gdk.KEY_e:
                self.toggle_equalizer()
                return True
            if key == Gdk.KEY_n:
                self.new_playlist()
                return True
            if key == Gdk.KEY_Right and not typing:
                self.player.next()
                return True
            if key == Gdk.KEY_Left and not typing:
                self.player.previous()
                return True
            if key == Gdk.KEY_q or key == Gdk.KEY_w:
                self.app.quit() if key == Gdk.KEY_q else self.close()
                return True
        if key == Gdk.KEY_Escape and state == 0:
            if self.search.get_text():
                self.search.set_text("")
            else:
                self.go_back()
            return True
        if typing:
            return False
        if key == Gdk.KEY_space and state == 0:
            self._play_clicked()
            return True
        if key == Gdk.KEY_BackSpace and state == 0:
            self.go_back()
            return True
        if key in (Gdk.KEY_AudioPlay, Gdk.KEY_AudioPause):
            self.player.toggle()
            return True
        if key == Gdk.KEY_AudioNext:
            self.player.next()
            return True
        if key == Gdk.KEY_AudioPrev:
            self.player.previous()
            return True
        return False
