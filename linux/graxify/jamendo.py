"""Jamendo: songs under Creative Commons licences, full length and free. Shown on the YouTube Music page as a
third source; songs are kept like YouTube songs, with "jamendo:" paths. The client ID belongs to Graxify's
Jamendo application and is public by design (it goes in every request)."""

import json
import urllib.parse
import urllib.request

from .library import Track

PREFIX = "jamendo:"
API = "https://api.jamendo.com/v3.0"
CLIENT_ID = "95e5832d"


class JamendoTrack(Track):
    __slots__ = ("jamendo_id", "cover_url")

    def __init__(self, jamendo_id):
        super().__init__(PREFIX + jamendo_id)
        self.jamendo_id = jamendo_id
        self.cover_url = ""
        self.codec = "MP3"
        self.channels = 2

    @property
    def folder(self):
        return ""

    @property
    def uri(self):
        return stream_url(self.jamendo_id)

    def format_line(self):
        return "Jamendo · MP3"

    def to_dict(self):
        return {"id": self.path, "title": self.title, "artist": self.artist, "album": self.album, "year": 0,
                "duration": self.duration, "cover": self.cover_url}


def is_jamendo(track):
    return isinstance(track, JamendoTrack)


def stream_url(jamendo_id):
    return "https://prod-1.storage.jamendo.com/?trackid=%s&format=mp32" % urllib.parse.quote(jamendo_id, safe="")


def make(jamendo_id, title, artist, album, seconds, cover):
    track = JamendoTrack(jamendo_id)
    track.title = title or jamendo_id
    track.artist = artist or ""
    track.album = album or ""
    track.duration = float(seconds or 0)
    track.cover_url = cover or ""
    return track


def from_path(path, title="", artist="", album="", seconds=0.0, cover=""):
    return make(path[len(PREFIX):], title, artist, album, seconds, cover) if path.startswith(PREFIX) else None


def search(query):
    """Songs for the search, as (tracks, continuation) like youtube.search; one page."""
    url = "%s/tracks/?client_id=%s&format=json&limit=50&audioformat=mp32&search=%s" % (API, CLIENT_ID, urllib.parse.quote(query))
    request = urllib.request.Request(url, headers={"Accept": "application/json", "User-Agent": "Graxify (Linux)"})
    with urllib.request.urlopen(request, timeout=15) as reply:
        data = json.loads(reply.read().decode("utf-8"))
    headers = data.get("headers") or {}
    if headers.get("status") not in (None, "success"):
        raise OSError("Jamendo: " + str(headers.get("error_message") or headers.get("status")))
    tracks = []
    for item in data.get("results") or []:
        if isinstance(item, dict) and item.get("id"):
            tracks.append(make(str(item["id"]), item.get("name", ""), item.get("artist_name", ""), item.get("album_name", ""),
                               item.get("duration") or 0, item.get("image") or ""))
    return tracks, None
