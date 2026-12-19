"""Where Graxify keeps its files, and the settings / favorites / playlists saved between runs."""

import json
import locale
import os
import shutil
import uuid

from gi.repository import GLib


def _xdg(variable, fallback):
    value = os.environ.get(variable, "")
    return value if os.path.isabs(value) else os.path.expanduser(fallback)


def _writable(directory):
    try:
        os.makedirs(directory, exist_ok=True)
        probe = os.path.join(directory, ".write-test")
        with open(probe, "w") as handle:
            handle.write("ok")
        os.remove(probe)
        return True
    except OSError:
        return False


def _copy_old(old, new):
    """Graxify was called Graxear before 1.3.0: copies settings saved under the old name once (the old folder stays)."""
    if os.path.exists(new) or not os.path.isdir(old):
        return
    temporary = new + ".copying"
    try:
        shutil.rmtree(temporary, ignore_errors=True)
        shutil.copytree(old, temporary)
        os.rename(temporary, new)
    except OSError:
        shutil.rmtree(temporary, ignore_errors=True)


class Paths:
    """Normal install: ~/.config/graxify and ~/.cache/graxify. Portable (a portable.txt file or a
    Graxify-data folder next to the program): everything in Graxify-data."""

    def __init__(self):
        program = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
        override = os.environ.get("GRAXIFY_DATA_DIR")
        portable_dir = os.path.join(program, "Graxify-data")
        _copy_old(os.path.join(program, "Graxear-data"), portable_dir)
        self.portable = False
        if override:
            self.data = override
            self.cache = os.path.join(override, "cache")
        elif (os.path.exists(os.path.join(program, "portable.txt")) or os.path.isdir(portable_dir)) and _writable(portable_dir):
            self.portable = True
            self.data = portable_dir
            self.cache = os.path.join(portable_dir, "cache")
        else:
            self.data = os.path.join(_xdg("XDG_CONFIG_HOME", "~/.config"), "graxify")
            self.cache = os.path.join(_xdg("XDG_CACHE_HOME", "~/.cache"), "graxify")
            _copy_old(os.path.join(_xdg("XDG_CONFIG_HOME", "~/.config"), "graxear"), self.data)
            _copy_old(os.path.join(_xdg("XDG_CACHE_HOME", "~/.cache"), "graxear"), self.cache)
        os.makedirs(self.data, exist_ok=True)
        os.makedirs(self.cache, exist_ok=True)
        self.settings = os.path.join(self.data, "settings.json")
        self.library = os.path.join(self.cache, "library.json")
        self.covers = os.path.join(self.cache, "covers")
        self.cover_links = os.path.join(self.data, "cover-links.json")
        os.makedirs(self.covers, exist_ok=True)


def write_json(path, value):
    """Writes through a temporary file, so a crash never leaves half a file behind."""
    temporary = path + ".tmp"
    with open(temporary, "w", encoding="utf-8") as handle:
        json.dump(value, handle, ensure_ascii=False, indent=1)
    os.replace(temporary, path)


def read_json(path, fallback):
    try:
        with open(path, encoding="utf-8") as handle:
            return json.load(handle)
    except (OSError, ValueError):
        return fallback


def default_language():
    for variable in ("LANGUAGE", "LC_ALL", "LC_MESSAGES", "LANG"):
        value = os.environ.get(variable, "")
        if value:
            return "id" if value.startswith(("id", "in")) else "en"
    try:
        value = locale.getlocale()[0] or ""
    except ValueError:
        value = ""
    return "id" if value.startswith(("id", "in")) else "en"


DEFAULTS = {
    "language": None,
    "folders": [],
    "favorites": [],
    "playlists": [],
    "view": "albums",
    "volume": 0.8,
    "shuffle": False,
    "repeat": "off",
    "replaygain": "album",
    "gapless": True,
    "eq_enabled": False,
    "eq_preset": "flat",
    "eq_bands": [0.0] * 10,
    "eq_preamp": 0.0,
    "discord_enabled": True,
    "discord_covers": True,
    "discord_buttons": True,
    "discord_jam_invite": "join",  # "off", "link" (a Join Jam link button) or "join" (Discord's own Join button)
    "discord_app_id": "",
    "window": [1280, 800, False],
    "autoplay": True,
    "online_source": "youtube",
    "youtube_songs": [],
    "youtube_recent": [],
    "jam_member": "",
    "jam_name": "",
    "close_to_tray": True,
}


class Settings:
    def __init__(self, paths):
        self.paths = paths
        loaded = read_json(paths.settings, {})
        self.values = dict(DEFAULTS)
        if isinstance(loaded, dict):
            for key, value in loaded.items():
                if key in DEFAULTS:
                    self.values[key] = value
        if self.values["language"] not in ("en", "id"):
            self.values["language"] = default_language()
        bands = self.values["eq_bands"]
        if not isinstance(bands, list) or len(bands) != 10:
            self.values["eq_bands"] = [0.0] * 10
        self.favorites = set(self.values["favorites"])
        self._save_id = 0
        self.before_save = None

    def __getitem__(self, key):
        return self.values[key]

    def __setitem__(self, key, value):
        self.values[key] = value
        self.save_soon()

    def save_soon(self):
        if self._save_id == 0:
            self._save_id = GLib.timeout_add(700, self._save_timer)

    def _save_timer(self):
        self._save_id = 0
        self.save_now()
        return False

    def save_now(self):
        if self._save_id:
            GLib.source_remove(self._save_id)
            self._save_id = 0
        self.values["favorites"] = sorted(self.favorites)
        if self.before_save is not None:
            try:
                self.before_save()
            except Exception:
                pass
        try:
            write_json(self.paths.settings, self.values)
        except OSError:
            pass

    # ── Favorites ──

    def is_favorite(self, path):
        return path in self.favorites

    def toggle_favorite(self, paths):
        """Adds the songs to favorites, or removes them when they all are favorites already."""
        if all(p in self.favorites for p in paths):
            self.favorites.difference_update(paths)
            added = False
        else:
            self.favorites.update(paths)
            added = True
        self.save_soon()
        return added

    # ── Playlists (songs are stored by file path) ──

    @property
    def playlists(self):
        return self.values["playlists"]

    def playlist(self, playlist_id):
        for playlist in self.playlists:
            if playlist["id"] == playlist_id:
                return playlist
        return None

    def create_playlist(self, name, paths=()):
        playlist = {"id": uuid.uuid4().hex, "name": name, "paths": list(dict.fromkeys(paths))}
        self.playlists.append(playlist)
        self.save_soon()
        return playlist

    def add_to_playlist(self, playlist_id, paths):
        playlist = self.playlist(playlist_id)
        if playlist is None:
            return 0
        known = set(playlist["paths"])
        fresh = [p for p in dict.fromkeys(paths) if p not in known]
        playlist["paths"].extend(fresh)
        self.save_soon()
        return len(fresh)

    def set_playlist_paths(self, playlist_id, paths):
        playlist = self.playlist(playlist_id)
        if playlist is not None:
            playlist["paths"] = list(paths)
            self.save_soon()

    def rename_playlist(self, playlist_id, name):
        playlist = self.playlist(playlist_id)
        if playlist is not None:
            playlist["name"] = name
            self.save_soon()

    def delete_playlist(self, playlist_id):
        self.values["playlists"] = [p for p in self.playlists if p["id"] != playlist_id]
        self.save_soon()
