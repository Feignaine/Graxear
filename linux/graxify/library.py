"""Music files: reading tags and covers, scanning folders, and grouping songs into albums and artists."""

import base64
import os
import re

try:
    import mutagen
    from mutagen.apev2 import APEv2
    from mutagen.asf import ASFTags
    from mutagen.flac import Picture
    from mutagen.id3 import ID3
    from mutagen.mp4 import MP4Tags
except ImportError:  # checked at startup, where a clear message is shown
    mutagen = None

from .store import read_json, write_json

AUDIO_EXTENSIONS = {
    ".flac", ".mp3", ".m4a", ".mp4", ".aac", ".alac", ".ogg", ".oga", ".opus", ".wav", ".wave",
    ".aif", ".aiff", ".wma", ".wv", ".ape", ".mpc", ".dsf", ".dff",
}
COVER_NAMES = ("cover", "folder", "front", "album", "albumart", "albumartlarge")
COVER_EXTENSIONS = (".jpg", ".jpeg", ".png")
VARIOUS = "\0various"
CACHE_VERSION = 2

_DISC_FOLDER = re.compile(r"^(cd|disc|disk|dis[ck]o)\s*[-_.]?\s*\d+$", re.IGNORECASE)


class Track:
    __slots__ = (
        "path", "title", "artist", "album_artist", "album", "year", "track", "disc", "genre", "duration",
        "rate", "bits", "channels", "bitrate", "codec", "rg_track", "rg_track_peak", "rg_album", "rg_album_peak",
        "mtime", "size",
    )

    def __init__(self, path):
        self.path = path
        self.title = ""
        self.artist = ""
        self.album_artist = ""
        self.album = ""
        self.year = 0
        self.track = 0
        self.disc = 0
        self.genre = ""
        self.duration = 0.0
        self.rate = 0
        self.bits = 0
        self.channels = 0
        self.bitrate = 0
        self.codec = ""
        self.rg_track = None
        self.rg_track_peak = None
        self.rg_album = None
        self.rg_album_peak = None
        self.mtime = 0.0
        self.size = 0

    @property
    def name(self):
        return self.title or os.path.splitext(os.path.basename(self.path))[0]

    @property
    def folder(self):
        return os.path.dirname(self.path)

    @property
    def uri(self):
        from gi.repository import GLib
        return GLib.filename_to_uri(self.path, None)

    def format_line(self):
        """For example "FLAC · 44.1 kHz · 16-bit · Stereo"."""
        parts = [self.codec] if self.codec else []
        if self.rate:
            parts.append(("%.1f" % (self.rate / 1000.0)).rstrip("0").rstrip(".") + " kHz")
        if self.bits:
            parts.append("%d-bit" % self.bits)
        elif self.bitrate:
            parts.append("%d kbps" % round(self.bitrate / 1000.0))
        if self.channels == 1:
            parts.append("Mono")
        elif self.channels == 2:
            parts.append("Stereo")
        elif self.channels > 2:
            parts.append("%d ch" % self.channels)
        return " · ".join(parts)

    def to_dict(self):
        return {name: getattr(self, name) for name in self.__slots__}

    @staticmethod
    def from_dict(data):
        track = Track(data["path"])
        for name in Track.__slots__:
            if name in data:
                setattr(track, name, data[name])
        return track


# ───────────────────────────── Tags ─────────────────────────────

def _first_text(values):
    if values is None:
        return ""
    if not isinstance(values, (list, tuple)):
        values = [values]
    texts = []
    for value in values:
        text = str(value).replace("\0", ", ").strip()
        if text:
            texts.append(text)
    return ", ".join(dict.fromkeys(texts))


def _number(text):
    match = re.match(r"\s*(\d+)", str(text or ""))
    return int(match.group(1)) if match else 0


def _gain(text):
    match = re.match(r"\s*([-+]?\d+(?:[.,]\d+)?)", str(text or ""))
    return float(match.group(1).replace(",", ".")) if match else None


_VORBIS = {
    "title": ("title",), "artist": ("artist",), "album_artist": ("albumartist", "album artist", "album_artist"),
    "album": ("album",), "date": ("date", "year", "originaldate"), "track": ("tracknumber", "track"),
    "disc": ("discnumber", "disc"), "genre": ("genre",),
}
_APE = {
    "title": ("Title",), "artist": ("Artist",), "album_artist": ("Album Artist", "AlbumArtist"),
    "album": ("Album",), "date": ("Year", "Date"), "track": ("Track",), "disc": ("Disc",), "genre": ("Genre",),
}
_ID3 = {
    "title": ("TIT2",), "artist": ("TPE1",), "album_artist": ("TPE2",), "album": ("TALB",),
    "date": ("TDRC", "TYER", "TDOR"), "track": ("TRCK",), "disc": ("TPOS",), "genre": ("TCON",),
}
_MP4 = {
    "title": ("\xa9nam",), "artist": ("\xa9ART",), "album_artist": ("aART",), "album": ("\xa9alb",),
    "date": ("\xa9day",), "genre": ("\xa9gen",),
}
_ASF = {
    "title": ("Title",), "artist": ("Author", "WM/AlbumArtist"), "album_artist": ("WM/AlbumArtist",),
    "album": ("WM/AlbumTitle",), "date": ("WM/Year",), "track": ("WM/TrackNumber", "WM/Track"),
    "disc": ("WM/PartOfSet",), "genre": ("WM/Genre",),
}


def _kind(tags):
    if isinstance(tags, ID3):
        return "id3"
    if isinstance(tags, MP4Tags):
        return "mp4"
    if isinstance(tags, ASFTags):
        return "asf"
    if isinstance(tags, APEv2):
        return "ape"
    return "vorbis"


def _read_tags(track, tags):
    kind = _kind(tags)
    gains = {}
    if kind == "id3":
        def get(field):
            for key in _ID3[field]:
                frame = tags.get(key)
                if frame is not None:
                    if key == "TCON" and hasattr(frame, "genres"):
                        return ", ".join(frame.genres)
                    return _first_text([str(t) for t in frame.text])
            return ""
        for frame in tags.getall("TXXX"):
            gains[frame.desc.lower()] = _first_text(frame.text)
    elif kind == "mp4":
        def get(field):
            if field == "track" or field == "disc":
                value = tags.get("trkn" if field == "track" else "disk")
                return str(value[0][0]) if value else ""
            for key in _MP4[field]:
                if key in tags:
                    return _first_text(tags[key])
            return ""
        for key, value in tags.items():
            if key.startswith("----:") and "replaygain" in key.lower():
                gains[key.split(":")[-1].lower()] = _first_text([bytes(v).decode("utf-8", "replace") for v in value])
    elif kind == "asf":
        def get(field):
            for key in _ASF[field]:
                if key in tags:
                    return _first_text(tags[key])
            return ""
        for key, value in tags.items():
            if "replaygain" in key.lower():
                gains[key.lower()] = _first_text(value)
    else:
        table = _APE if kind == "ape" else _VORBIS

        def get(field):
            for key in table[field]:
                try:
                    value = tags.get(key)
                except (KeyError, ValueError):
                    value = None
                if value:
                    return _first_text(value)
            return ""
        try:
            for key, value in tags.items():
                lower = key.lower()
                if "replaygain" in lower or lower.startswith("r128_"):
                    gains[lower] = _first_text(value)
        except (KeyError, ValueError, TypeError):
            pass

    track.title = get("title")
    track.artist = get("artist")
    track.album_artist = get("album_artist")
    track.album = get("album")
    date = re.search(r"\d{4}", get("date"))
    track.year = int(date.group(0)) if date else 0
    track.track = _number(get("track"))
    track.disc = _number(get("disc"))
    track.genre = get("genre")

    track.rg_track = _gain(gains.get("replaygain_track_gain"))
    track.rg_album = _gain(gains.get("replaygain_album_gain"))
    track.rg_track_peak = _gain(gains.get("replaygain_track_peak"))
    track.rg_album_peak = _gain(gains.get("replaygain_album_peak"))
    # Opus files carry loudness as R128 gains (1/256 dB relative to -23 LUFS; ReplayGain aims for -18 LUFS).
    if track.rg_track is None and gains.get("r128_track_gain"):
        value = _gain(gains["r128_track_gain"])
        track.rg_track = None if value is None else value / 256.0 + 5.0
    if track.rg_album is None and gains.get("r128_album_gain"):
        value = _gain(gains["r128_album_gain"])
        track.rg_album = None if value is None else value / 256.0 + 5.0


_CODECS = {
    ".flac": "FLAC", ".mp3": "MP3", ".ogg": "Vorbis", ".oga": "Vorbis", ".opus": "Opus", ".wav": "WAV",
    ".wave": "WAV", ".aif": "AIFF", ".aiff": "AIFF", ".wma": "WMA", ".wv": "WavPack", ".ape": "APE",
    ".mpc": "Musepack", ".dsf": "DSD", ".dff": "DSD", ".aac": "AAC",
}


def read_track(path, stat=None):
    """Reads one file's tags and audio details. Files mutagen cannot read still get a title from the name."""
    track = Track(path)
    stat = stat or os.stat(path)
    track.mtime = stat.st_mtime
    track.size = stat.st_size
    extension = os.path.splitext(path)[1].lower()
    track.codec = _CODECS.get(extension, extension.lstrip(".").upper())
    try:
        audio = mutagen.File(path) if mutagen else None
    except Exception:
        audio = None
    if audio is None:
        return track
    info = audio.info
    track.duration = float(getattr(info, "length", 0) or 0)
    track.rate = int(getattr(info, "sample_rate", 0) or 0)
    track.bits = int(getattr(info, "bits_per_sample", 0) or 0)
    track.channels = int(getattr(info, "channels", 0) or 0)
    track.bitrate = int(getattr(info, "bitrate", 0) or 0)
    if extension in (".m4a", ".mp4", ".alac"):
        codec = str(getattr(info, "codec", "") or "")
        track.codec = "ALAC" if codec.startswith("alac") else "AAC"
    if extension == ".ogg" and type(audio).__name__ == "OggOpus":
        track.codec = "Opus"
    if extension == ".ogg" and type(audio).__name__ == "OggFLAC":
        track.codec = "FLAC"
    if track.codec in ("MP3", "AAC", "Vorbis", "Opus", "WMA", "Musepack"):
        track.bits = 0  # lossy formats have no fixed bit depth
    if audio.tags is not None:
        try:
            _read_tags(track, audio.tags)
        except Exception:
            pass
    return track


# ───────────────────────────── Covers ─────────────────────────────

def _embedded_cover(path):
    try:
        audio = mutagen.File(path)
    except Exception:
        return None
    if audio is None:
        return None
    pictures = getattr(audio, "pictures", None)  # FLAC
    if pictures:
        front = [p for p in pictures if p.type == 3]
        return (front or pictures)[0].data
    tags = audio.tags
    if tags is None:
        return None
    kind = _kind(tags)
    try:
        if kind == "id3":
            frames = tags.getall("APIC")
            if frames:
                front = [f for f in frames if f.type == 3]
                return (front or frames)[0].data
        elif kind == "mp4":
            covers = tags.get("covr")
            if covers:
                return bytes(covers[0])
        elif kind == "ape":
            for key in ("Cover Art (Front)", "Cover Art (Other)"):
                if key in tags:
                    value = tags[key].value
                    return value.split(b"\0", 1)[1] if b"\0" in value else value
        elif kind == "asf":
            values = tags.get("WM/Picture")
            if values:
                raw = values[0].value
                # Picture type (1), size (4), then two UTF-16 strings ending in two zero bytes, then the data.
                position = 5
                for _ in range(2):
                    while position + 1 < len(raw) and raw[position:position + 2] != b"\0\0":
                        position += 2
                    position += 2
                return raw[position:] or None
        else:
            for value in tags.get("metadata_block_picture") or []:
                try:
                    return Picture(base64.b64decode(value)).data
                except Exception:
                    continue
            for value in tags.get("coverart") or []:
                try:
                    return base64.b64decode(value)
                except Exception:
                    continue
    except Exception:
        return None
    return None


def folder_cover(folder):
    try:
        names = os.listdir(folder)
    except OSError:
        return None
    lookup = {name.lower(): name for name in names}
    for base in COVER_NAMES:
        for extension in COVER_EXTENSIONS:
            name = lookup.get(base + extension)
            if name:
                return os.path.join(folder, name)
    return None


def cover_bytes(track_path):
    """The song's own picture: embedded in the file, or cover.jpg / folder.jpg next to it."""
    data = _embedded_cover(track_path)
    if data:
        return data
    folder = os.path.dirname(track_path)
    image = folder_cover(folder)
    if image is None and _DISC_FOLDER.match(os.path.basename(folder)):
        image = folder_cover(os.path.dirname(folder))
    if image:
        try:
            with open(image, "rb") as handle:
                return handle.read()
        except OSError:
            return None
    return None


# ───────────────────────────── Scanning ─────────────────────────────

def load_cache(path):
    data = read_json(path, {})
    if not isinstance(data, dict) or data.get("version") != CACHE_VERSION:
        return {}
    tracks = {}
    for item in data.get("tracks", []):
        try:
            track = Track.from_dict(item)
            tracks[track.path] = track
        except (KeyError, TypeError):
            continue
    return tracks


def save_cache(path, tracks):
    try:
        write_json(path, {"version": CACHE_VERSION, "tracks": [t.to_dict() for t in tracks]})
    except OSError:
        pass


def in_folder(path, folder):
    folder = folder.rstrip(os.sep) + os.sep
    return path.startswith(folder)


def scan(folders, known, progress=None, cancelled=None):
    """Finds every music file in the folders. Files unchanged since last time are not read again."""
    found = []
    seen = set()
    done = 0
    for folder in folders:
        for root, directories, files in os.walk(folder, followlinks=True):
            if cancelled is not None and cancelled.is_set():
                return None
            directories[:] = sorted(d for d in directories if not d.startswith("."))
            for name in sorted(files):
                if os.path.splitext(name)[1].lower() not in AUDIO_EXTENSIONS or name.startswith("._"):
                    continue
                path = os.path.join(root, name)
                if path in seen:
                    continue
                seen.add(path)
                try:
                    stat = os.stat(path)
                except OSError:
                    continue
                old = known.get(path)
                if old is not None and old.mtime == stat.st_mtime and old.size == stat.st_size:
                    found.append(old)
                else:
                    found.append(read_track(path, stat))
                done += 1
                if progress is not None and done % 25 == 0:
                    progress(done)
    return found


# ───────────────────────────── Albums and artists ─────────────────────────────

def fold(text):
    return (text or "").casefold().strip()


class Album:
    def __init__(self, key, title, artist, tracks):
        self.key = key
        self.title = title
        self.artist = artist
        self.tracks = tracks
        self.year = max((t.year for t in tracks), default=0)
        self.duration = sum(t.duration for t in tracks)

    @property
    def cover_track(self):
        return self.tracks[0]


class Artist:
    def __init__(self, name, albums):
        self.name = name
        self.albums = albums

    @property
    def tracks(self):
        return [t for album in self.albums for t in album.tracks]


def _album_key(track):
    album = fold(track.album)
    folder = track.folder
    if _DISC_FOLDER.match(os.path.basename(folder)):
        folder = os.path.dirname(folder)
    if track.album_artist:
        return "aa:" + fold(track.album_artist) + "\n" + album
    # Without an album-artist tag, songs of one album are recognised by album name and folder.
    return "f:" + album + "\n" + folder


class Library:
    def __init__(self, tracks):
        self.tracks = tracks
        self.by_path = {t.path: t for t in tracks}
        groups = {}
        for track in tracks:
            groups.setdefault(_album_key(track), []).append(track)
        self.albums = []
        for key, items in groups.items():
            items.sort(key=lambda t: (t.disc, t.track, fold(t.name), t.path))
            tagged = next((t.album_artist for t in items if t.album_artist), "")
            performers = list(dict.fromkeys(t.artist for t in items if t.artist))
            artist = tagged or (performers[0] if len(performers) == 1 else (VARIOUS if performers else ""))
            self.albums.append(Album(key, items[0].album, artist, items))
        self.albums.sort(key=lambda a: (fold(a.title) == "", fold(a.title), fold(a.artist)))
        self.album_by_key = {a.key: a for a in self.albums}
        self.album_of_path = {t.path: a for a in self.albums for t in a.tracks}
        by_artist = {}
        names = {}
        for album in self.albums:
            folded = fold(album.artist)
            names.setdefault(folded, album.artist)
            by_artist.setdefault(folded, []).append(album)
        self.artists = []
        for folded, albums in by_artist.items():
            albums.sort(key=lambda a: (-a.year, fold(a.title)))
            self.artists.append(Artist(names[folded], albums))
        self.artists.sort(key=lambda a: (a.name in ("", VARIOUS), fold(a.name)))
        self.artist_by_name = {fold(a.name): a for a in self.artists}

    def songs_by_title(self):
        return sorted(self.tracks, key=lambda t: (fold(t.name), fold(t.artist)))

    def album_of(self, track):
        return self.album_of_path.get(track.path)

    def artist(self, name):
        return self.artist_by_name.get(fold(name))

    def search(self, text):
        words = fold(text).split()
        if not words:
            return []
        results = []
        for track in self.tracks:
            haystack = fold(" ".join((track.name, track.artist, track.album_artist, track.album, track.genre)))
            if all(word in haystack for word in words):
                results.append(track)
        results.sort(key=lambda t: (fold(t.artist), fold(t.album), t.disc, t.track))
        return results


def format_time(seconds):
    seconds = int(max(0, seconds or 0))
    hours, rest = divmod(seconds, 3600)
    minutes, secs = divmod(rest, 60)
    return "%d:%02d:%02d" % (hours, minutes, secs) if hours else "%d:%02d" % (minutes, secs)
