"""Graxify account in the Linux version: sign in with a code sent by email, follow people, Blend with mutuals.
The session is kept in account.json next to the settings, readable only by you."""

import json
import os
import time
import urllib.error
import urllib.parse
import urllib.request

from . import jam, youtube

# Accounts live on the Jam server; the self-test points this at a local one.
SERVER = os.environ.get("GRAXIFY_ACCOUNT_URL", "").rstrip("/") or jam.SERVER
TASTE_LIMIT = 200
MOST_PLAYED = ("Most played", "Paling sering diputar")


class AccountError(Exception):
    """The server said no; code is its reason ("wrong-code", "not-mutual", "signed-out"…)."""

    def __init__(self, code):
        super().__init__(code)
        self.code = code


def call(method, path, body=None, token=None):
    data = json.dumps(body).encode("utf-8") if body is not None else (b"" if method != "GET" else None)
    request = urllib.request.Request(SERVER + path, data=data, method=method)
    request.add_header("Accept", "application/json")
    request.add_header("User-Agent", "Graxify (Linux)")
    if body is not None:
        request.add_header("Content-Type", "application/json")
    if token:
        request.add_header("Authorization", "Bearer " + token)
    try:
        with urllib.request.urlopen(request, timeout=20) as reply:
            return json.loads(reply.read().decode("utf-8") or "{}")
    except urllib.error.HTTPError as error:
        try:
            code = json.loads(error.read().decode("utf-8")).get("error") or "server"
        except ValueError:
            code = "server"
        raise AccountError(code) from None


class Account:
    """Who is signed in. Network calls are plain functions; run them in the background."""

    def __init__(self, folder):
        self.path = os.path.join(folder, "account.json")
        self.token = None
        self.handle = ""
        self.name = ""
        self.email = ""
        self.pending_email = None
        self.taste_shared = 0.0
        try:
            with open(self.path, encoding="utf-8") as handle:
                saved = json.load(handle)
            self.token = saved.get("token") or None
            self.handle = saved.get("handle", "")
            self.name = saved.get("name", "")
            self.email = saved.get("email", "")
        except (OSError, ValueError, AttributeError):
            pass

    @property
    def signed_in(self):
        return bool(self.token)

    def save(self):
        temporary = self.path + ".tmp"
        # Created readable only by this user: the token is a key to the account.
        descriptor = os.open(temporary, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
        with os.fdopen(descriptor, "w", encoding="utf-8") as handle:
            json.dump({"token": self.token, "handle": self.handle, "name": self.name, "email": self.email}, handle)
        os.replace(temporary, self.path)

    def forget(self):
        self.token = None
        self.taste_shared = 0.0
        self.save()

    def signed(self, reply, email):
        self.token = reply.get("token")
        self.handle = reply.get("handle", "")
        self.name = reply.get("name", "")
        self.email = email
        self.pending_email = None
        self.save()

    def call(self, method, path, body=None):
        return call(method, path, body, self.token)


def taste_songs(app):
    """Most played (from imported history) first, then favorites, then recently played; the order stands in for play counts."""
    tracks = []
    playlist = next((p for p in app.settings.playlists if p["name"] in MOST_PLAYED), None)
    if playlist:
        tracks += [app.track_by_path(path) for path in playlist["paths"]]
    tracks += [app.track_by_path(path) for path in app.settings.favorites]
    tracks += list(app.youtube_recent)
    songs, seen = [], set()
    for track in tracks:
        if track is None or not track.title:
            continue
        key = youtube.simplify(track.artist or "") + "|" + youtube.simplify(track.title)
        if key in seen:
            continue
        seen.add(key)
        song = {"title": track.title, "artist": track.artist or "", "plays": max(1, TASTE_LIMIT - len(songs))}
        if youtube.is_youtube(track):
            song["videoId"] = track.video_id
        songs.append(song)
        if len(songs) >= TASTE_LIMIT:
            break
    return songs


def blend_wanted(reply):
    """The Blend's songs as playlist-import songs: a song with a video id is already found."""
    from .imports import Wanted
    wanted = []
    for song in reply.get("songs") or []:
        video_id = song.get("videoId")
        found = youtube.make(video_id, song.get("title", ""), song.get("artist", ""), "", 0, 0.0,
                             "https://i.ytimg.com/vi/%s/hqdefault.jpg" % video_id) if video_id else None
        wanted.append(Wanted(song.get("title", ""), song.get("artist", ""), 0.0, found))
    return wanted


def quote(handle):
    return urllib.parse.quote(handle, safe="")


# ── Profile photos ──

def photo_url(handle, version):
    return "%s/photo/%s?v=%s" % (SERVER, quote(handle), version)


def fetch_photo(handle, version):
    request = urllib.request.Request(photo_url(handle, version), headers={"User-Agent": "Graxify (Linux)"})
    with urllib.request.urlopen(request, timeout=20) as reply:
        return reply.read()


# ── Library backup: playlists, favorites and listening history, kept with the account ──
# The same shape as the Windows and Android versions, so a library can come back on any of them.

def song_for(track, path=None):
    if track is None:
        # A song whose file is missing right now: its name still lets it be found again.
        return {"title": os.path.splitext(os.path.basename(path or ""))[0], "artist": "", "path": path or ""}
    song = {"title": track.title or track.name, "artist": track.artist or ""}
    if track.album:
        song["album"] = track.album
    if track.duration > 0:
        song["duration"] = int(round(track.duration))
    if youtube.is_youtube(track):
        song["videoId"] = track.video_id
    else:
        song["path"] = track.path
    return song


def build_backup(app):
    playlists = []
    for playlist in app.settings.playlists:
        playlists.append({"id": playlist["id"], "name": playlist["name"], "public": bool(playlist.get("public")),
                          "songs": [song_for(app.track_by_path(path), path) for path in playlist["paths"]]})
    favorites = [song_for(app.track_by_path(path), path) for path in sorted(app.settings.favorites)]
    return {"version": 1, "app": "linux", "playlists": playlists, "favorites": favorites,
            "recent": [song_for(track) for track in app.youtube_recent], "history": taste_songs(app)}


def wanted_from(app, song):
    """A backed-up song as a playlist-import song: found already when it is here or on YouTube."""
    from .imports import Wanted
    if not isinstance(song, dict):
        return Wanted("")
    title, artist = str(song.get("title") or ""), str(song.get("artist") or "")
    seconds = float(song.get("duration") or 0)
    found = app.track_by_path(song["path"]) if song.get("path") else None
    if found is None and str(song.get("path") or "").startswith(("audius:", "jamendo:")):
        from . import audius, jamendo
        found = audius.from_path(song["path"], title, artist, seconds) or \
            jamendo.from_path(song["path"], title, artist, str(song.get("album") or ""), seconds)
    video_id = str(song.get("videoId") or "")
    if found is None and len(video_id) == 11:
        found = youtube.make(video_id, title, artist, str(song.get("album") or ""), 0, seconds,
                             "https://i.ytimg.com/vi/%s/hqdefault.jpg" % video_id)
    return Wanted(title, artist, seconds, found)


def resolve_song(app, song):
    """Without going online: the same file, the YouTube song, or a song here with the same title and artist."""
    wanted = wanted_from(app, song)
    if wanted.found is not None:
        return app.remember_youtube(wanted.found) if youtube.is_kept(wanted.found) else wanted.found
    title, artist = youtube.simplify(wanted.title), youtube.simplify(wanted.artist)
    if not title:
        return None
    for track in app.library.tracks:
        if youtube.simplify(track.title or track.name) == title and (not artist or youtube.simplify(track.artist or "") == artist):
            return track
    return None


def song_key(song):
    """The same key the server uses to tell songs apart."""
    if song.get("videoId"):
        return "v:" + song["videoId"]
    if song.get("path"):
        return "p:" + song["path"]
    return "t:%s|%s" % (str(song.get("artist") or "").lower(), str(song.get("title") or "").lower())


class Backup:
    """Keeps the library in sync with the account: playlists and favorites changed here go up a little after they
    change, and what changed on other devices comes down when Graxify starts and every minute while it runs.
    Lives on the application, so it goes on while the window is closed to the tray.

    sync.json remembers the library as it was after the last sync, so a sync sends only what changed since then
    (and a playlist missing here was deleted here). Each server song of a playlist is kept with the path it has
    here, or none when it is not here (a file on another computer): those stay in the playlist on the account."""

    DELAY = 20
    EVERY = 60

    def __init__(self, app):
        self.app = app
        self.timer = 0
        self.last = None
        self.restoring = False
        self.updated = None
        self.busy = False
        self.again = False
        self.path = os.path.join(app.paths.data, "sync.json")
        self.snapshot = self._load()
        from gi.repository import GLib
        GLib.timeout_add_seconds(self.EVERY, self._tick)

    # ── The snapshot ──

    def _load(self):
        try:
            with open(self.path, encoding="utf-8") as handle:
                data = json.load(handle)
            return data if isinstance(data, dict) and isinstance(data.get("playlists"), dict) else None
        except (OSError, ValueError):
            return None

    def _write(self):
        try:
            if self.snapshot is None:
                if os.path.exists(self.path):
                    os.remove(self.path)
                return
            temporary = self.path + ".tmp"
            with open(temporary, "w", encoding="utf-8") as handle:
                json.dump(self.snapshot, handle)
            os.replace(temporary, self.path)
        except OSError:
            pass

    def forget(self):
        """Signed out: the next account starts from what is here."""
        self.snapshot = None
        self.last = None
        self.updated = None
        self._write()

    @staticmethod
    def _state(playlist):
        return [playlist["name"], bool(playlist.get("public")), list(playlist["paths"])]

    def _mine(self):
        snapshot = self.snapshot
        if snapshot is not None and snapshot.get("account") != self.app.account.handle:
            return None
        return snapshot

    # ── When ──

    def soon(self):
        """Called whenever the settings are saved: notes when a playlist changed here, and syncs a little later."""
        from gi.repository import GLib
        if not self.app.account.signed_in or self.restoring:
            return
        snapshot = self._mine() or {"playlists": {}}
        now = int(time.time() * 1000)
        for playlist in self.app.settings.playlists:
            if str(playlist["id"]).startswith("collab:"):
                continue
            known = snapshot["playlists"].get(playlist["id"])
            if not playlist.get("changed_at") and (known is None or known.get("state") != self._state(playlist)):
                playlist["changed_at"] = now
        if self.timer:
            GLib.source_remove(self.timer)
        self.timer = GLib.timeout_add_seconds(self.DELAY, self._fire)

    def _fire(self):
        self.timer = 0
        self.send(False)
        return False

    def _tick(self):
        if self.app.account.signed_in and not self.restoring and not self.timer:
            self.send(False)
        return True

    # ── Sync ──

    def _request(self):
        app, settings = self.app, self.app.settings
        snapshot = self._mine()
        first = snapshot is None
        snapshot = snapshot or {"playlists": {}, "favorites": {}}
        now = int(time.time() * 1000)
        changed, here = [], set()
        for playlist in settings.playlists:
            if str(playlist["id"]).startswith("collab:"):
                continue      # playlists made together sync on their own (social.py)
            here.add(playlist["id"])
            known = snapshot["playlists"].get(playlist["id"])
            if not first and known is not None and known.get("state") == self._state(playlist):
                continue
            items = known.get("items") if known else []
            by_path = {path: song for path, song in items or [] if path}
            songs = [by_path.get(path) or song_for(app.track_by_path(path), path) for path in playlist["paths"]]
            for index, (path, song) in enumerate(items or []):
                if not path:
                    songs.insert(min(index, len(songs)), song)
            changed.append({"id": playlist["id"], "name": playlist["name"], "public": bool(playlist.get("public")),
                            "at": int(playlist.get("changed_at") or now), "songs": songs})
        deleted = [{"id": pid, "at": now} for pid in snapshot["playlists"] if pid not in here]
        favorites = snapshot.get("favorites") or {}
        added = [song_for(app.track_by_path(path), path) for path in sorted(settings.favorites) if path not in favorites]
        removed = [key for path, key in favorites.items() if path not in settings.favorites]
        body = {"app": "linux", "changed": changed, "deleted": deleted, "favorites": {"added": added, "removed": removed}}
        if first:
            body["first"] = True
        extra = {"recent": [song_for(track) for track in app.youtube_recent], "history": taste_songs(app)}
        return body, extra

    def _fingerprint(self):
        settings = self.app.settings
        return json.dumps([[self._state(p) + [p["id"]] for p in settings.playlists], sorted(settings.favorites)])

    def send(self, now, done=None, failed=None):
        """Syncs now (now=True: also when nothing changed here, to get what changed elsewhere)."""
        from gi.repository import GLib
        if self.timer:
            GLib.source_remove(self.timer)
            self.timer = 0
        session = self.app.account
        if not session.signed_in or self.restoring or getattr(self.app, "scanning", False) and not now:
            return False
        if self.busy:
            self.again = True
            return False
        body, extra = self._request()
        text = json.dumps(extra, sort_keys=True)
        if text != self.last:
            body.update(extra)
        token, handle = session.token, session.handle
        fingerprint = self._fingerprint()
        self.busy = True

        def sent(reply):
            self.busy = False
            if session.token != token:
                return
            self.last = text
            self.updated = reply.get("updated")
            if self._fingerprint() == fingerprint:
                self._apply(reply, handle)
            else:
                self.again = True
            if done is not None:
                done(reply)
            if self.again:
                self.again = False
                self.soon()

        def problem(error):
            self.busy = False
            if failed is not None:
                failed(error)
        self.app.in_background(lambda: call("POST", "/me/sync", body, token), sent, problem)
        return True

    def _resolve(self, song, here):
        path = str(song.get("path") or "")
        if path and path in here:
            return path
        track = resolve_song(self.app, song)
        return track.path if track is not None else None

    def _apply(self, reply, handle):
        """The account's library becomes the library here."""
        app, settings = self.app, self.app.settings
        before = self._fingerprint()
        here = set(settings.favorites)
        for playlist in settings.playlists:
            here.update(playlist["paths"])
        mine = {p["id"]: p for p in settings.playlists}
        playlists, snapshot = [], {"account": handle, "version": reply.get("version"), "playlists": {}, "favorites": {}}
        for server in reply.get("playlists") or []:
            if not isinstance(server, dict) or not server.get("id"):
                continue
            items, paths = [], []
            for song in server.get("songs") or []:
                path = self._resolve(song, here) if isinstance(song, dict) else None
                if path in paths:
                    path = None
                items.append([path, song])
                if path:
                    paths.append(path)
            local = mine.get(server["id"]) or {"id": str(server["id"])}
            local.update({"name": str(server.get("name") or "Playlist"), "paths": paths})
            if server.get("public"):
                local["public"] = True
            else:
                local.pop("public", None)
            local.pop("changed_at", None)
            playlists.append(local)
            snapshot["playlists"][local["id"]] = {"state": self._state(local), "items": items}
        favorites = set()
        for song in reply.get("favorites") or []:
            path = self._resolve(song, here) if isinstance(song, dict) else None
            if path:
                favorites.add(path)
                snapshot["favorites"][path] = song_key(song)
        if not app.youtube_recent:
            for song in reply.get("recent") or []:
                track = resolve_song(app, song)
                if track is not None and youtube.is_kept(track) and track not in app.youtube_recent:
                    app.youtube_recent.append(track)
        settings.values["playlists"] = playlists + [p for p in settings.playlists if str(p["id"]).startswith("collab:")]
        settings.favorites.clear()
        settings.favorites.update(favorites)
        self.snapshot = snapshot
        self._write()
        if self._fingerprint() != before:
            self.restoring = True
            try:
                settings.save_now()
            finally:
                self.restoring = False
            refresh = getattr(getattr(app, "window", None), "refresh_playlists", None)
            if refresh is not None:
                refresh()

    def restore(self, done=None):
        """After signing in: what is here and what the account keeps are joined, then kept in sync."""
        if self.snapshot is not None and self.snapshot.get("account") != self.app.account.handle:
            self.snapshot = None
        playlists_before = {p["name"].lower() for p in self.app.settings.playlists}
        favorites_before = set(self.app.settings.favorites)

        def synced(_reply):
            settings = self.app.settings
            if done is not None:
                done((len([p for p in settings.playlists if p["name"].lower() not in playlists_before]),
                      len(settings.favorites - favorites_before)))

        def failed(_error):
            if done is not None:
                done(None)
        self.last = None
        if not self.send(True, synced, failed) and done is not None:
            done(None)

    def _unique(self, name):
        names = {p["name"].lower() for p in self.app.settings.playlists}
        if name.lower() not in names:
            return name
        number = 2
        while ("%s (%d)" % (name, number)).lower() in names:
            number += 1
        return "%s (%d)" % (name, number)
