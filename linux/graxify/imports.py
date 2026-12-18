"""Importing a playlist from Spotify, Apple Music, YouTube or a song list (TuneMyMusic, Exportify, "Artist - Title" lines).
Each song is matched to one on this computer, or else found on YouTube Music."""

import csv
import html
import io
import json
import re
import threading
import urllib.error
import urllib.request
from concurrent.futures import ThreadPoolExecutor

from . import youtube

BROWSER_AGENT = "Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/138.0.0.0 Safari/537.36"
UNWANTED_VERSIONS = ("sped up", "slowed", "remix", "live", "karaoke", "instrumental", "cover", "acoustic", "nightcore")


class NotAPlaylist(Exception):
    pass


class PrivatePlaylist(Exception):
    pass


class Wanted:
    __slots__ = ("title", "artist", "seconds", "found")

    def __init__(self, title, artist="", seconds=0.0, found=None):
        self.title = title
        self.artist = artist
        self.seconds = seconds
        self.found = found


# ── Links ──

def _youtube_id(link):
    match = re.match(r"^(https?://)?([a-z]+\.)?(youtube\.com|youtu\.be)/.*[?&]list=([A-Za-z0-9_-]{10,})", link, re.I)
    if match:
        return match.group(4)
    return link if re.match(r"^(PL|OLAK5uy_|RDCLAK)[A-Za-z0-9_-]{10,}$", link) else None


def _spotify_id(link):
    match = re.match(r"^(https?://)?open\.spotify\.com/(intl-[a-z-]+/)?(embed/)?(playlist|album)/([A-Za-z0-9]{22})", link, re.I)
    if match:
        return match.group(4).lower(), match.group(5)
    match = re.match(r"^spotify:(playlist|album):([A-Za-z0-9]{22})$", link)
    return (match.group(1), match.group(2)) if match else None


def _apple_link(link):
    return re.match(r"^(https?://)?(music|itunes)\.apple\.com/[a-z]{2}/(playlist|album)/", link, re.I) is not None


def understands(link):
    link = (link or "").strip()
    return bool(_youtube_id(link) or _spotify_id(link) or _apple_link(link))


def read(link):
    """(name, [Wanted]) for a playlist link. Raises NotAPlaylist or PrivatePlaylist."""
    link = link.strip()
    playlist_id = _youtube_id(link)
    if playlist_id:
        name, tracks = youtube.playlist(playlist_id)
        return name, [Wanted(t.title, t.artist, t.duration, t) for t in tracks]
    spotify = _spotify_id(link)
    if spotify:
        return _spotify(*spotify)
    if _apple_link(link):
        return _apple(link if link.lower().startswith("http") else "https://" + link)
    raise NotAPlaylist()


def _page(url):
    request = urllib.request.Request(url, headers={
        "User-Agent": BROWSER_AGENT, "Accept": "text/html,application/xhtml+xml", "Accept-Language": "en-US,en;q=0.9"})
    try:
        with urllib.request.urlopen(request, timeout=20) as response:
            return response.read().decode("utf-8", "replace")
    except urllib.error.HTTPError as error:
        if error.code in (401, 403, 404):
            raise PrivatePlaylist() from error
        raise


def _spotify(kind, playlist_id):
    """The embedded player page lists the first 100 songs without signing in."""
    page = _page("https://open.spotify.com/embed/%s/%s" % (kind, playlist_id))
    match = re.search(r'<script id="__NEXT_DATA__" type="application/json">(.*?)</script>', page, re.S)
    if not match:
        raise NotAPlaylist()
    entity = youtube._dig(json.loads(match.group(1)), "props", "pageProps", "state", "data", "entity") or {}
    songs = [Wanted(item["title"], str(item.get("subtitle") or "").replace("\u00a0", " "), (item.get("duration") or 0) / 1000)
             for item in entity.get("trackList") or [] if isinstance(item, dict) and item.get("title")]
    if not songs:
        raise NotAPlaylist()
    return str(entity.get("name") or ""), songs


def _apple(url):
    page = _page(url)
    match = re.search(r'<script type="application/json" id="serialized-server-data">(.*?)</script>', page, re.S)
    if not match:
        raise NotAPlaylist()
    name = ""
    title = re.search(r'<meta property="og:title" content="([^"]*)"', page)
    if title:
        name = re.sub(r"\s+(on|di|en|auf|sur|su|no|em)\s+Apple\s+Music$", "", html.unescape(title.group(1)), flags=re.I).strip()
    songs, seen = [], set()

    def walk(node, depth):
        if depth > 40:
            return
        if isinstance(node, dict):
            if "title" in node and "artistName" in node and "duration" in node:
                key = (str(node["title"]), str(node["artistName"]))
                if node["title"] and key not in seen:
                    seen.add(key)
                    songs.append(Wanted(key[0], key[1], (node.get("duration") or 0) / 1000))
                return
            for child in node.values():
                walk(child, depth + 1)
        elif isinstance(node, list):
            for child in node:
                walk(child, depth + 1)
    walk(json.loads(match.group(1)), 0)
    if not songs:
        raise NotAPlaylist()
    return name, songs


# ── Song lists ──

TITLE_COLUMNS = ("track name", "title", "name", "song", "track", "song name", "judul")
ARTIST_COLUMNS = ("artist name", "artist name(s)", "artist", "artists", "artist(s)", "artis")
LENGTH_COLUMNS = ("duration (ms)", "track duration (ms)", "duration")


def from_text(text):
    """[Wanted] from a CSV with a header (TuneMyMusic, Exportify and similar) or from "Artist - Title" lines."""
    lines = [line.strip().lstrip("\ufeff") for line in text.splitlines() if line.strip()]
    if not lines:
        return []
    separator = ";" if lines[0].count(";") > lines[0].count(",") else ","
    rows = list(csv.reader(io.StringIO("\n".join(lines)), delimiter=separator))
    header = [cell.strip().lower() for cell in rows[0]]
    column = lambda names: next((i for i, cell in enumerate(header) if cell in names), -1)
    title_column, artist_column, length_column = column(TITLE_COLUMNS), column(ARTIST_COLUMNS), column(LENGTH_COLUMNS)
    songs = []
    if title_column >= 0:
        for row in rows[1:]:
            cell = lambda i: row[i].strip() if 0 <= i < len(row) else ""
            if not cell(title_column):
                continue
            seconds = 0.0
            try:
                seconds = float(cell(length_column)) if length_column >= 0 else 0.0
                if "ms" in header[length_column]:
                    seconds /= 1000
            except ValueError:
                pass
            songs.append(Wanted(cell(title_column), cell(artist_column), seconds))
        return songs
    for line in lines:
        if line.startswith("#"):
            continue
        line = re.sub(r"^\d+[.)]\s+", "", line)
        match = re.match(r"^(.+?)\s+[-–—]\s+(.+)$", line)
        songs.append(Wanted(match.group(2).strip(), match.group(1).strip()) if match else Wanted(line))
    return songs


# ── Matching ──

def _names(text):
    parts = re.split(r"\s*(?:,|&|\band\b|\bx\b|\bfeat\.?|\bft\.?|\bwith\b|/|;|\+)\s*", (text or "").lower())
    return {youtube.simplify(part) for part in parts} - {""}


def artists_overlap(a, b):
    first, second = _names(a), _names(b)
    if not first or not second:
        return False
    if first & second:
        return True
    joined_a, joined_b = youtube.simplify(a), youtube.simplify(b)
    if min(len(joined_a), len(joined_b)) < 4:
        return False
    return joined_a in joined_b or joined_b in joined_a


def find_local(song, by_title):
    for track in by_title.get(youtube.simplify(song.title), ()):
        if not youtube.simplify(song.artist) or artists_overlap(song.artist, track.artist or ""):
            return track
    return None


def find_on_youtube(song):
    query = " ".join(part for part in (song.artist, song.title) if part)
    for attempt in range(2):
        try:
            found, _ = youtube.search(query)
            break
        except youtube.YouTubeBlocked:
            raise
        except Exception:  # network trouble: one more try
            if attempt:
                raise
    title = youtube.simplify(song.title)
    best, best_score = None, -1
    for candidate in found[:8]:
        score = 0
        name = youtube.simplify(candidate.title)
        if name == title:
            score += 4
        elif title and name and (name in title or title in name):
            score += 2
        same_artist = artists_overlap(song.artist, candidate.artist)
        same_length = song.seconds > 0 and candidate.duration > 0 and abs(song.seconds - candidate.duration) <= 6
        # The title has to agree, or else both the artist and the length.
        if score == 0 and not (same_artist and same_length):
            continue
        score += (3 if same_artist else 0) + (2 if same_length else 0)
        wanted, got = song.title.lower(), candidate.title.lower()
        score -= 3 * sum(1 for kind in UNWANTED_VERSIONS if kind in got and kind not in wanted)
        if score > best_score:
            best, best_score = candidate, score
    # Nothing alike: better left out than a wrong song.
    return best if best_score >= 3 else None


def match(songs, library_tracks, progress=None):
    """A track or None for each song: this computer first, then YouTube Music. progress(done, total) runs in a worker thread."""
    by_title = {}
    for track in library_tracks:
        key = youtube.simplify(track.title)
        if key:
            by_title.setdefault(key, []).append(track)
    results = [song.found or find_local(song, by_title) for song in songs]
    lock, counter, blocked = threading.Lock(), [0], []

    def one(index):
        if results[index] is None and not blocked:
            try:
                results[index] = find_on_youtube(songs[index])
            except youtube.YouTubeBlocked as error:
                blocked.append(error)
            except Exception:  # one song that could not be looked up
                pass
        with lock:
            counter[0] += 1
            done = counter[0]
        if progress is not None and done % 5 == 0:
            progress(done, len(songs))
    with ThreadPoolExecutor(max_workers=6) as pool:
        list(pool.map(one, range(len(songs))))
    if blocked and not any(results):
        raise blocked[0]
    return results
