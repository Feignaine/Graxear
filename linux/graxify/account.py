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
