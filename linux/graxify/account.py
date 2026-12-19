"""Graxify account in the Linux version: sign in with a code sent by email, follow people, Blend with mutuals.
The session is kept in account.json next to the settings, readable only by you."""

import json
import os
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


class Backup:
    """Sends the library a little after it changes, and brings it back after signing in. Lives on the
    application, so it goes on while the window is closed to the tray."""

    DELAY = 20

    def __init__(self, app):
        self.app = app
        self.timer = 0
        self.last = None
        self.restoring = False
        self.updated = None

    def soon(self):
        from gi.repository import GLib
        if not self.app.account.signed_in or self.restoring:
            return
        if self.timer:
            GLib.source_remove(self.timer)
        self.timer = GLib.timeout_add_seconds(self.DELAY, self._fire)

    def _fire(self):
        self.timer = 0
        self.send(False)
        return False

    def send(self, now, done=None, failed=None):
        from gi.repository import GLib
        if self.timer:
            GLib.source_remove(self.timer)
            self.timer = 0
        session = self.app.account
        if not session.signed_in or self.restoring or getattr(self.app, "scanning", False) and not now:
            return False
        data = build_backup(self.app)
        text = json.dumps(data, sort_keys=True)
        if not now and text == self.last:
            return False
        token = session.token

        def sent(reply):
            self.last = text
            self.updated = reply.get("updated")
            if done is not None:
                done(reply)
        self.app.in_background(lambda: call("PUT", "/me/backup", {"data": data}, token), sent,
                               failed or (lambda _e: None))
        return True

    def restore(self, done=None):
        """What the account keeps comes back, added to what is here; then the merged library is kept."""
        session = self.app.account
        token = session.token
        self.restoring = True

        def got(reply):
            data = reply.get("data")
            if not isinstance(data, dict) or session.token != token:
                self.restoring = False
                self.send(False)
                if done is not None:
                    done(None)
                return
            self._merge(data, done)

        def failed(_error):
            self.restoring = False
            if done is not None:
                done(None)
        self.app.in_background(lambda: call("GET", "/me/backup", None, token), got, failed)

    def _merge(self, data, done):
        from . import imports
        app, settings = self.app, self.app.settings
        favorites_back = 0
        for song in data.get("favorites") or []:
            track = resolve_song(app, song)
            if track is not None and track.path not in settings.favorites:
                settings.favorites.add(track.path)
                favorites_back += 1
        if not app.youtube_recent:
            for song in data.get("recent") or []:
                track = resolve_song(app, song)
                if track is not None and youtube.is_kept(track) and track not in app.youtube_recent:
                    app.youtube_recent.append(track)
        missing = []
        for playlist in data.get("playlists") or []:
            if not isinstance(playlist, dict):
                continue
            pid, name = str(playlist.get("id") or ""), str(playlist.get("name") or "")
            here = settings.playlist(pid) if pid else None
            if here is None:
                here = next((p for p in settings.playlists if p["name"].lower() == name.lower()), None)
            if here is not None:
                if playlist.get("public"):
                    here["public"] = True
                continue
            missing.append(playlist)
        settings.save_soon()
        lists = [[wanted_from(app, song) for song in playlist.get("songs") or []] for playlist in missing]
        library_tracks = list(app.library.tracks)

        def find():
            return [imports.match(wanted, library_tracks) if any(w.found is None for w in wanted) else [w.found for w in wanted]
                    for wanted in lists]

        def found(results):
            for playlist, tracks in zip(missing, results):
                paths = []
                for track in tracks:
                    if track is None:
                        continue
                    if youtube.is_kept(track):
                        track = app.remember_youtube(track)
                    if track.path not in paths:
                        paths.append(track.path)
                made = settings.create_playlist(self._unique(str(playlist.get("name") or "Playlist")), paths)
                if playlist.get("id") and settings.playlist(str(playlist["id"])) is None:
                    made["id"] = str(playlist["id"])
                if playlist.get("public"):
                    made["public"] = True
            settings.save_soon()
            self.restoring = False
            self.send(False)
            if done is not None:
                done((len(missing), favorites_back))

        def failed(_error):
            found([[w.found for w in wanted] for wanted in lists])
        app.in_background(find, found, failed)

    def _unique(self, name):
        names = {p["name"].lower() for p in self.app.settings.playlists}
        if name.lower() not in names:
            return name
        number = 2
        while ("%s (%d)" % (name, number)).lower() in names:
            number += 1
        return "%s (%d)" % (name, number)
