"""Audius: a free music platform where artists upload their own songs; full-length streams, no account.
Shown on the YouTube Music page as a second source. Songs are kept like YouTube songs, with "audius:" paths."""

import json
import urllib.parse
import urllib.request

from .library import Track

PREFIX = "audius:"
API = "https://api.audius.co/v1"
APP = "Graxify"


class AudiusTrack(Track):
    __slots__ = ("audius_id", "cover_url")

    def __init__(self, audius_id):
        super().__init__(PREFIX + audius_id)
        self.audius_id = audius_id
        self.cover_url = ""
        self.codec = "MP3"
        self.channels = 2

    @property
    def folder(self):
        return ""

    @property
    def uri(self):
        return stream_url(self.audius_id)

    def format_line(self):
        return "Audius · MP3"

    def to_dict(self):
        return {"id": self.path, "title": self.title, "artist": self.artist, "album": "", "year": 0,
                "duration": self.duration, "cover": self.cover_url}


def is_audius(track):
    return isinstance(track, AudiusTrack)


def stream_url(audius_id):
    return "%s/tracks/%s/stream?app_name=%s" % (API, urllib.parse.quote(audius_id, safe=""), APP)


def make(audius_id, title, artist, seconds, cover):
    track = AudiusTrack(audius_id)
    track.title = title or audius_id
    track.artist = artist or ""
    track.duration = float(seconds or 0)
    track.cover_url = cover or ""
    return track


def from_path(path, title="", artist="", seconds=0.0, cover=""):
    return make(path[len(PREFIX):], title, artist, seconds, cover) if path.startswith(PREFIX) else None


def search(query):
    """Songs for the search, as (tracks, continuation) like youtube.search; Audius gives one page."""
    url = "%s/tracks/search?query=%s&limit=40&app_name=%s" % (API, urllib.parse.quote(query), APP)
    request = urllib.request.Request(url, headers={"Accept": "application/json", "User-Agent": "Graxify (Linux)"})
    with urllib.request.urlopen(request, timeout=15) as reply:
        data = json.loads(reply.read().decode("utf-8")).get("data") or []
    tracks = []
    for item in data:
        if not isinstance(item, dict) or item.get("is_streamable") is False or item.get("is_stream_gated"):
            continue
        artwork = item.get("artwork") or {}
        cover = artwork.get("480x480") or artwork.get("150x150") or ""
        if item.get("id"):
            tracks.append(make(str(item["id"]), item.get("title", ""), (item.get("user") or {}).get("name", ""),
                               item.get("duration") or 0, cover))
    return tracks, None
