"""Listening history from Spotify (account data or extended history), YouTube Music (Google Takeout) and Apple Music.
Files can be picked as they are or inside the export's .zip (Apple sends a zip inside a zip)."""

import csv
import html
import io
import json
import os
import re
import zipfile
from datetime import datetime, timedelta, timezone

from . import youtube

LARGEST_FILE = 200 * 1024 * 1024
SHORTEST_PLAY_MS = 30000          # shorter plays are skips, as Spotify counts them
TOP = 50
RECENT = 50
OLDEST = datetime.min.replace(tzinfo=timezone.utc)
WATCHED_WORDS = ("Watched ", "Menonton ", "Ditonton ", "Visto ", "Has visto ", "Vu ", "Vous avez regardé ", "Angesehen: ",
                 "hat angesehen ", "Assistiu a ", "Assistiu ", "Hai guardato ", "Bekeken: ", "Просмотрено: ", "İzlendi: ", "Đã xem ")


class HeardSong:
    __slots__ = ("title", "artist", "video_id", "plays", "last")

    def __init__(self, title, artist):
        self.title = title
        self.artist = artist
        self.video_id = None
        self.plays = 0
        self.last = OLDEST


def read(paths):
    """[HeardSong], every play of a song added up."""
    songs, order = {}, [0]
    for path in paths:
        if path.lower().endswith(".zip"):
            with open(path, "rb") as handle:
                _read_zip(handle, songs, order, 0)
        else:
            with open(path, "rb") as handle:
                read_text(handle.read().decode("utf-8", "replace"), songs, order)
    return list(songs.values())


def _read_zip(stream, songs, order, depth):
    with zipfile.ZipFile(stream) as archive:
        for entry in archive.infolist():
            if entry.file_size > LARGEST_FILE or entry.is_dir():
                continue
            kind = os.path.splitext(entry.filename)[1].lower()
            if kind == ".zip" and depth < 2:
                try:
                    _read_zip(io.BytesIO(archive.read(entry)), songs, order, depth + 1)
                except zipfile.BadZipFile:
                    pass
            elif kind in (".json", ".html", ".csv") and _looks_like_history(entry.filename):
                read_text(archive.read(entry).decode("utf-8", "replace"), songs, order)


def _looks_like_history(path):
    """Exports hold much more than plays (photos, payments); only what can be listening history is read."""
    return re.search(r"streaming|history|histori|riwayat|youtube|play activity|play history|endsong", path, re.I) is not None


def read_text(text, songs, order):
    """What a file is follows from what is in it: Takeout names files in the account's language."""
    text = text.lstrip("\ufeff \r\n\t")
    if text.startswith(("[", "{")):
        _read_json(text, songs)
    elif text.startswith("<"):
        _read_takeout_html(text, songs, order)
    else:
        _read_apple_csv(text, songs)


def _read_json(text, songs):
    try:
        items = json.loads(text)
    except ValueError:
        return
    if not isinstance(items, list):
        return
    for item in items:
        if not isinstance(item, dict):
            continue
        if "trackName" in item:
            # Spotify account data: StreamingHistory_music_0.json
            if _number(item.get("msPlayed")) >= SHORTEST_PLAY_MS:
                _add(songs, item.get("trackName"), item.get("artistName"), None, _time(item.get("endTime")))
        elif "master_metadata_track_name" in item:
            # Spotify extended history: Streaming_History_Audio_2024.json; podcasts have no track name.
            if _number(item.get("ms_played")) >= SHORTEST_PLAY_MS:
                _add(songs, item.get("master_metadata_track_name"), item.get("master_metadata_album_artist_name"), None, _time(item.get("ts")))
        elif "titleUrl" in item:
            # Google Takeout watch-history.json; plain YouTube videos are not music and are left out.
            link = item.get("titleUrl") or ""
            if item.get("header") != "YouTube Music" and "music.youtube.com" not in link:
                continue
            video_id = _video_id(link)
            if video_id is None:
                continue
            subtitles = item.get("subtitles") or []
            artist = subtitles[0].get("name", "") if subtitles and isinstance(subtitles[0], dict) else ""
            _add(songs, _watched_title(item.get("title")), _channel(artist), video_id, _time(item.get("time")))


def _read_takeout_html(text, songs, order):
    """The HTML watch-history lists the newest first; its dates are in the account's language, so the order is used."""
    newest = datetime.now(timezone.utc)
    pattern = re.compile(r'<a href="https://music\.youtube\.com/watch\?v=([\w-]{11})[^"]*">([^<]*)</a>(?:\s*<br>\s*<a [^>]*>([^<]*)</a>)?')
    for cell in text.split('class="outer-cell'):
        found = pattern.search(cell)
        if not found:
            continue
        order[0] += 1
        _add(songs, html.unescape(found.group(2)), _channel(html.unescape(found.group(3) or "")), found.group(1),
             newest - timedelta(minutes=order[0]))


def _read_apple_csv(text, songs):
    """Apple: "Apple Music - Play History Daily Tracks.csv" (a row per song per day) or the older "Play Activity" file."""
    rows = list(csv.reader(io.StringIO(text)))
    if len(rows) < 2:
        return
    header = [cell.strip().lower() for cell in rows[0]]
    column = lambda *names: next((header.index(name) for name in names if name in header), -1)
    description = column("track description")
    title = column("song name", "track name", "title", "content name")
    artist = column("artist name", "artist", "container artist name")
    date = column("date played", "event start timestamp", "event received timestamp", "last played date")
    duration = column("play duration milliseconds")
    count = column("play count")
    if description < 0 and title < 0:
        return
    for row in rows[1:]:
        cell = lambda i: row[i].strip() if 0 <= i < len(row) else ""
        song_title, song_artist = cell(title), cell(artist)
        if not song_title and description >= 0:
            # "Artist - Title"; the artist can hold " - " too, the title seldom does.
            artist_part, dash, title_part = cell(description).partition(" - ")
            if not dash:
                continue
            song_artist, song_title = artist_part, title_part
        plays = 1
        if count >= 0:
            # Daily rows add up the plays of that day; skipped plays are not in the count.
            plays = int(_number(cell(count)))
            if plays < 1:
                continue
        elif duration >= 0 and cell(duration) and _number(cell(duration)) < SHORTEST_PLAY_MS:
            continue
        _add(songs, song_title, song_artist, None, _time(cell(date)), plays)


# ── Choosing ──

def choose(songs):
    """(top, recent): the most played songs and the latest ones."""
    top = sorted(songs, key=lambda s: (s.plays, s.last), reverse=True)[:TOP]
    recent = sorted(songs, key=lambda s: (s.last, s.plays), reverse=True)[:RECENT]
    return top, recent


def wanted(song):
    from .imports import Wanted
    found = None
    if song.video_id:
        found = youtube.make(song.video_id, song.title, song.artist, "", 0, 0.0,
                             "https://i.ytimg.com/vi/%s/hqdefault.jpg" % song.video_id)
    return Wanted(song.title, song.artist, 0.0, found)


# ── Helpers ──

def _add(songs, title, artist, video_id, when, plays=1):
    title, artist = (title or "").strip(), (artist or "").strip()
    if not title or title.lower().startswith("http"):
        return
    key = youtube.simplify(artist) + "|" + youtube.simplify(title)
    if key == "|":
        return
    song = songs.get(key)
    if song is None:
        song = songs[key] = HeardSong(title, artist)
    song.plays += plays
    if when > song.last:
        song.last = when
    if song.video_id is None:
        song.video_id = video_id


def _watched_title(title):
    title = title or ""
    for word in WATCHED_WORDS:
        if title.lower().startswith(word.lower()):
            return title[len(word):]
    return title


def _channel(name):
    """Songs come from the artist's "Artist - Topic" channel."""
    return re.sub(r"\s+-\s+(Topic|Topik|Tema|Thème|Thema)$", "", (name or "").strip(), flags=re.I)


def _video_id(link):
    found = re.search(r"[?&]v=([\w-]{11})", link or "")
    return found.group(1) if found else None


def _time(text):
    text = str(text or "").strip()
    if not text:
        return OLDEST
    for pattern in ("%Y%m%d", "%Y-%m-%d %H:%M", "%Y-%m-%dT%H:%M:%SZ", "%Y-%m-%dT%H:%M:%S.%fZ", "%Y-%m-%d %H:%M:%S", "%Y-%m-%d"):
        try:
            return datetime.strptime(text, pattern).replace(tzinfo=timezone.utc)
        except ValueError:
            pass
    try:
        when = datetime.fromisoformat(text.replace("Z", "+00:00"))
        return when if when.tzinfo else when.replace(tzinfo=timezone.utc)
    except ValueError:
        return OLDEST


def _number(value):
    try:
        return float(value)
    except (TypeError, ValueError):
        return 0.0
