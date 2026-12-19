"""Streaming from YouTube Music: search, song radio and the audio link of a song, through YouTube's own web API
(the requests the YouTube Music website and YouTube's Apple Vision Pro app make). Nothing is downloaded to files."""

import json
import locale
import os
import random
import re
import string
import threading
import time
import urllib.error
import urllib.parse
import urllib.request

from .library import Track

PREFIX = "youtube:"
MUSIC_VERSION = "1.20260804.16.00"
VISION_VERSION = "1.04"
VISION_MODEL = "RealityDevice17,1"
VISION_OS = "26.6.0.23O770"
BROWSER_AGENT = "Mozilla/5.0 (X11; Linux x86_64; rv:140.0) Gecko/20100101 Firefox/140.0"
SONGS_FILTER = "Eg-KAQwIARAAGAAgACgAMABqChAEEAUQAxAKEAk="  # the "Songs" filter of the search
ALPHABET = string.ascii_letters + string.digits + "-_"
# Opus first: GStreamer plays it with its base plug-ins. AAC needs gst-libav or similar, which not every system has.
AUDIO_ITAGS = ("251", "250", "249", "140", "139")
LINK_LIFETIME = 2 * 3600


class YouTubeBlocked(Exception):
    """YouTube wants to confirm that the listener is not a bot (it does this for some networks)."""


def _country():
    for variable in ("LC_ALL", "LC_MESSAGES", "LANG"):
        match = re.match(r"^[a-z]{2,3}_([A-Z]{2})", os.environ.get(variable, ""))
        if match:
            return match.group(1)
    try:
        match = re.match(r"^[a-z]{2,3}_([A-Z]{2})", locale.getlocale()[0] or "")
    except ValueError:
        match = None
    return match.group(1) if match else "US"


COUNTRY = _country()
VISION_AGENT = "com.google.visionos.youtube/%s(%s; U; CPU visionOS 26_6_0 like Mac OS X; %s)" % (VISION_VERSION, VISION_MODEL, COUNTRY)

_lock = threading.Lock()
_links = {}
_visitor = None


class YouTubeTrack(Track):
    __slots__ = ("video_id", "cover_url")

    def __init__(self, video_id):
        super().__init__(PREFIX + video_id)
        self.video_id = video_id
        self.cover_url = ""
        self.codec = "Opus"
        self.channels = 2

    @property
    def folder(self):
        return ""

    @property
    def uri(self):
        return "https://music.youtube.com/watch?v=" + self.video_id

    def format_line(self):
        return "YouTube Music · Opus"

    def to_dict(self):
        return {"id": self.video_id, "title": self.title, "artist": self.artist, "album": self.album,
                "year": self.year, "duration": self.duration, "cover": self.cover_url}

    @staticmethod
    def from_dict(data):
        from . import audius, jamendo
        kept = audius.from_path(str(data.get("id", "")), data.get("title", ""), data.get("artist", ""),
                                float(data.get("duration") or 0), data.get("cover") or "") or \
            jamendo.from_path(str(data.get("id", "")), data.get("title", ""), data.get("artist", ""), data.get("album", ""),
                              float(data.get("duration") or 0), data.get("cover") or "")
        if kept is not None:
            return kept
        return make(str(data.get("id", "")), data.get("title", ""), data.get("artist", ""), data.get("album", ""),
                    int(data.get("year") or 0), float(data.get("duration") or 0), data.get("cover") or "")


def is_youtube(track):
    return isinstance(track, YouTubeTrack)


def is_kept(track):
    """A song from an online catalog (YouTube Music or Audius), kept by Graxify rather than found in a folder."""
    from .audius import AudiusTrack
    from .jamendo import JamendoTrack
    return isinstance(track, (YouTubeTrack, AudiusTrack, JamendoTrack))


def make(video_id, title, artist, album, year, seconds, cover):
    track = YouTubeTrack(video_id)
    track.title = title or video_id
    track.artist = artist or ""
    track.album = album or ""
    track.year = year
    track.duration = seconds
    track.cover_url = cover or ""
    return track


# ── Requests ──

def _music_client():
    return {"clientName": "WEB_REMIX", "clientVersion": MUSIC_VERSION, "hl": "id" if os.environ.get("LANG", "").startswith("id") else "en",
            "gl": COUNTRY, "platform": "DESKTOP", "utcOffsetMinutes": 0}


def _vision_client(visitor=None):
    client = {"clientName": "VISIONOS", "clientVersion": VISION_VERSION, "clientScreen": "WATCH", "platform": "MOBILE",
              "deviceMake": "Apple", "deviceModel": VISION_MODEL, "osName": "visionOS", "osVersion": VISION_OS,
              "hl": "en", "gl": COUNTRY, "utcOffsetMinutes": 0}
    if visitor:
        client["visitorData"] = visitor
    return client


def _body(client):
    return {"context": {"client": client, "request": {"internalExperimentFlags": [], "useSsl": True},
                        "user": {"lockedSafetyMode": False}}}


def _music_headers():
    return {"User-Agent": BROWSER_AGENT, "Origin": "https://music.youtube.com", "Referer": "https://music.youtube.com/",
            "X-YouTube-Client-Name": "67", "X-YouTube-Client-Version": MUSIC_VERSION}


def _vision_headers():
    return {"User-Agent": VISION_AGENT, "X-Goog-Api-Format-Version": "2"}


def _post(url, body, headers):
    data = json.dumps(body).encode("utf-8")
    request = urllib.request.Request(url, data=data, method="POST")
    request.add_header("Content-Type", "application/json")
    for key, value in headers.items():
        request.add_header(key, value)
    try:
        with urllib.request.urlopen(request, timeout=15) as response:
            text = response.read().decode("utf-8", "replace")
    except urllib.error.HTTPError as error:
        if error.code == 429:
            raise YouTubeBlocked("HTTP 429") from error
        raise
    if text.lstrip().startswith("<"):
        # A web page instead of an answer: YouTube refuses this network (as with "confirm you're not a bot").
        raise YouTubeBlocked("YouTube sent a web page instead of an answer.")
    try:
        return json.loads(text)
    except ValueError as error:
        raise OSError("YouTube sent an answer Graxify does not understand.") from error


def _dig(node, *path):
    for step in path:
        if node is None:
            return None
        if isinstance(step, int):
            node = node[step] if isinstance(node, list) and -len(node) <= step < len(node) else None
        else:
            node = node.get(step) if isinstance(node, dict) else None
    return node


def _text(value):
    return "" if value is None else str(value).strip()


def _runs_text(runs):
    return "".join(_text(_dig(run, "text")) for run in (runs or [])).strip()


def _random_text(length):
    return "".join(random.choice(ALPHABET) for _ in range(length))


def _duration(text):
    if not re.match(r"^\d+(:\d+)+$", text or ""):
        return 0.0
    seconds = 0
    for part in text.split(":"):
        seconds = seconds * 60 + int(part)
    return float(seconds)


def _best_thumbnail(thumbnails):
    best = max(thumbnails or [], key=lambda t: t.get("width", 0) if isinstance(t, dict) else 0, default=None)
    url = _text(_dig(best, "url"))
    if not url:
        return ""
    # YouTube Music covers come small ("=w120-h120-…"); ask for a big square one.
    return re.sub(r"=w\d+-h\d+.*$", "=w544-h544-l90-rj", url) if "googleusercontent.com" in url else url


def _describe(video_id, title, runs, thumbnails):
    """Runs like "Raisa • Handmade • 4:18": artists, album, length (the album can be missing, a year can come instead)."""
    artists, album, length, year = [], "", "", 0
    for run in runs or []:
        text = _text(_dig(run, "text"))
        page = _text(_dig(run, "navigationEndpoint", "browseEndpoint", "browseEndpointContextSupportedConfigs",
                          "browseEndpointContextMusicConfig", "pageType"))
        if page in ("MUSIC_PAGE_TYPE_ARTIST", "MUSIC_PAGE_TYPE_USER_CHANNEL"):
            artists.append(text)
        elif page == "MUSIC_PAGE_TYPE_ALBUM":
            album = text
        elif re.match(r"^\d{1,2}(:\d{2}){1,2}$", text):
            length = text
        elif re.match(r"^(19|20)\d{2}$", text):
            year = int(text)
    if not artists and runs:
        first = _text(_dig(runs[0], "text"))
        if first != length and "•" not in first and not first.endswith(" plays"):
            artists.append(first)
    return make(video_id, title, ", ".join(artists), album, year, _duration(length), _best_thumbnail(thumbnails))


def _from_list_item(item):
    if not item:
        return None
    video_id = _text(_dig(item, "playlistItemData", "videoId")) or _text(_dig(
        item, "flexColumns", 0, "musicResponsiveListItemFlexColumnRenderer", "text", "runs", 0,
        "navigationEndpoint", "watchEndpoint", "videoId"))
    if not video_id:
        return None
    title = _runs_text(_dig(item, "flexColumns", 0, "musicResponsiveListItemFlexColumnRenderer", "text", "runs"))
    runs = _dig(item, "flexColumns", 1, "musicResponsiveListItemFlexColumnRenderer", "text", "runs") or []
    return _describe(video_id, title, runs, _dig(item, "thumbnail", "musicThumbnailRenderer", "thumbnail", "thumbnails"))


def _read_shelf(shelf):
    tracks = []
    for entry in _dig(shelf, "contents") or []:
        track = _from_list_item(_dig(entry, "musicResponsiveListItemRenderer"))
        if track is not None:
            tracks.append(track)
    return tracks, _text(_dig(shelf, "continuations", 0, "nextContinuationData", "continuation")) or None


# ── Search and radio ──

def search(query):
    """Songs on YouTube Music: ([tracks], continuation or None)."""
    body = _body(_music_client())
    body["query"] = query
    body["params"] = SONGS_FILTER
    reply = _post("https://music.youtube.com/youtubei/v1/search?prettyPrint=false", body, _music_headers())
    shelf = None
    for section in _dig(reply, "contents", "tabbedSearchResultsRenderer", "tabs", 0, "tabRenderer", "content",
                        "sectionListRenderer", "contents") or []:
        shelf = _dig(section, "musicShelfRenderer")
        if shelf is not None:
            break
    return _read_shelf(shelf)


def playlist(playlist_id):
    """(name, [tracks]) of a public or unlisted playlist (or an album's "OLAK5uy_…" playlist), page by page."""
    body = _body(_music_client())
    body["browseId"] = playlist_id if playlist_id.startswith("VL") else "VL" + playlist_id
    reply = _post("https://music.youtube.com/youtubei/v1/browse?prettyPrint=false", body, _music_headers())
    name = _runs_text(_dig(reply, "contents", "twoColumnBrowseResultsRenderer", "tabs", 0, "tabRenderer", "content",
                           "sectionListRenderer", "contents", 0, "musicResponsiveHeaderRenderer", "title", "runs")) \
        or _runs_text(_dig(reply, "header", "musicDetailHeaderRenderer", "title", "runs"))
    shelf = None
    sections = (_dig(reply, "contents", "twoColumnBrowseResultsRenderer", "secondaryContents", "sectionListRenderer", "contents") or []) \
        + (_dig(reply, "contents", "singleColumnBrowseResultsRenderer", "tabs", 0, "tabRenderer", "content",
                "sectionListRenderer", "contents") or [])
    for section in sections:
        shelf = _dig(section, "musicPlaylistShelfRenderer") or _dig(section, "musicShelfRenderer")
        if shelf is not None:
            break
    if shelf is None:
        raise OSError("not-a-playlist")
    tracks, seen = [], set()
    items = _dig(shelf, "contents") or []
    for _ in range(100):
        token = None
        for item in items:
            row = _dig(item, "musicResponsiveListItemRenderer")
            track = _from_list_item(row)
            if track is not None and track.path not in seen:
                seen.add(track.path)
                if track.duration <= 0:
                    # The length is in a later column (or a fixed one), depending on the playlist.
                    columns = [_dig(c, "musicResponsiveListItemFlexColumnRenderer") for c in _dig(row, "flexColumns") or []] \
                        + [_dig(c, "musicResponsiveListItemFixedColumnRenderer") for c in _dig(row, "fixedColumns") or []]
                    track.duration = next((d for d in (_duration(_runs_text(_dig(c, "text", "runs"))) for c in columns[2:]) if d > 0), 0.0)
                tracks.append(track)
            token = _text(_dig(item, "continuationItemRenderer", "continuationEndpoint", "continuationCommand", "token")) or token
        if not token:
            break
        body = _body(_music_client())
        body["continuation"] = token
        reply = _post("https://music.youtube.com/youtubei/v1/browse?prettyPrint=false", body, _music_headers())
        items = _dig(reply, "onResponseReceivedActions", 0, "appendContinuationItemsAction", "continuationItems") or []
    return name, tracks


def more(continuation):
    token = urllib.parse.quote(continuation, safe="")
    reply = _post("https://music.youtube.com/youtubei/v1/search?prettyPrint=false&ctoken=%s&continuation=%s&type=next" % (token, token),
                  _body(_music_client()), _music_headers())
    return _read_shelf(_dig(reply, "continuationContents", "musicShelfContinuation"))


def radio(seed):
    """Songs like this one (YouTube Music's "song radio"), starting with the song itself."""
    video_id = seed.video_id
    body = _body(_music_client())
    body["videoId"] = video_id
    body["playlistId"] = "RDAMVM" + video_id
    body["isAudioOnly"] = True
    reply = _post("https://music.youtube.com/youtubei/v1/next?prettyPrint=false", body, _music_headers())
    tracks = [seed]
    seen = {video_id}
    for entry in _dig(reply, "contents", "singleColumnMusicWatchNextResultsRenderer", "tabbedRenderer",
                      "watchNextTabbedResultsRenderer", "tabs", 0, "tabRenderer", "content", "musicQueueRenderer",
                      "content", "playlistPanelRenderer", "contents") or []:
        video = _dig(entry, "playlistPanelVideoRenderer")
        other = _text(_dig(video, "videoId"))
        if not other or other in seen:
            continue
        seen.add(other)
        track = _describe(other, _runs_text(_dig(video, "title", "runs")), _dig(video, "longBylineText", "runs") or [],
                          _dig(video, "thumbnail", "thumbnails"))
        if track.duration <= 0:
            track.duration = _duration(_runs_text(_dig(video, "lengthText", "runs")))
        tracks.append(track)
    return tracks


def simplify(text):
    text = re.sub(r"[\(\[].*?[\)\]]", "", (text or "").lower())
    return re.sub(r"[\W_]", "", text)


def similar_to(track):
    """Songs like this one, without it. A song on this computer is looked up on YouTube Music first."""
    if is_youtube(track):
        return radio(track)[1:]
    query = " ".join(part for part in (track.artist, track.name) if part).strip()
    found, _ = search(query)
    if not found:
        return []
    songs = radio(found[0])
    return songs[1:] if simplify(found[0].title) == simplify(track.name) else songs


# ── The audio of a song ──

def _visitor_data():
    global _visitor
    with _lock:
        if _visitor:
            return _visitor
    reply = _post("https://www.youtube.com/youtubei/v1/visitor_id?prettyPrint=false", _body(_vision_client()), _vision_headers())
    data = _text(_dig(reply, "responseContext", "visitorData"))
    if not data:
        raise OSError("YouTube did not answer.")
    with _lock:
        _visitor = data
    return data


def cached_url(video_id):
    with _lock:
        known = _links.get(video_id)
    return known[0] if known and time.time() - known[1] < LINK_LIFETIME else None


def audio_url(video_id):
    """A link to the song's audio, valid for some hours. It only works with VISION_AGENT as the User-Agent."""
    known = cached_url(video_id)
    if known:
        return known
    body = _body(_vision_client(_visitor_data()))
    body.update({"videoId": video_id, "cpn": _random_text(16), "contentCheckOk": True, "racyCheckOk": True})
    reply = _post("https://youtubei.googleapis.com/youtubei/v1/player?prettyPrint=false&t=%s&id=%s" % (_random_text(12), video_id),
                  body, _vision_headers())
    status = _text(_dig(reply, "playabilityStatus", "status"))
    if status and status.upper() != "OK":
        reason = _text(_dig(reply, "playabilityStatus", "reason"))
        if "bot" in reason.lower():
            raise YouTubeBlocked(reason)
        raise OSError(reason or "YouTube does not play this song (%s)." % status)
    formats = _dig(reply, "streamingData", "adaptiveFormats") or []
    for itag in AUDIO_ITAGS:
        for item in formats:
            if _text(_dig(item, "itag")) != itag:
                continue
            default = _dig(item, "audioTrack", "audioIsDefault")
            if default is False:
                continue
            url = _text(_dig(item, "url"))
            if url:
                with _lock:
                    _links[video_id] = (url, time.time())
                return url
    raise OSError("YouTube sent no audio for this song.")


def forget(video_id):
    """Drops a refused link. The next one is asked for with a new visitor too: YouTube can refuse all links of one."""
    global _visitor
    with _lock:
        _links.pop(video_id, None)
        _visitor = None


# ── A small web server on this computer between GStreamer and YouTube ──
# GStreamer asks for parts of a file with a Range header; YouTube wants the part in the link ("&range=from-to"),
# as its own apps do, and may refuse the header. It also fetches a new link when one is refused.

_server = None


def local_uri(video_id):
    return "http://127.0.0.1:%d/%s" % (local_port(), urllib.parse.quote(video_id))


def local_port():
    """Starts the web server on this computer the first time; it also serves songs saved for offline listening."""
    global _server
    with _lock:
        if _server is None:
            import http.server

            class Handler(http.server.BaseHTTPRequestHandler):
                protocol_version = "HTTP/1.1"

                def do_GET(self):
                    _serve(self)

                def log_message(self, *_):
                    pass

            server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Handler)
            server.daemon_threads = True
            threading.Thread(target=server.serve_forever, name="youtube proxy", daemon=True).start()
            _server = server
        return _server.server_port


def _serve(handler):
    if handler.path.startswith("/offline/"):
        from . import offline
        offline.serve(handler, handler.path[len("/offline/"):].split("?")[0])
        return
    video_id = urllib.parse.unquote(handler.path.lstrip("/").split("?")[0])
    match = re.match(r"bytes=(\d+)-(\d*)", handler.headers.get("Range", ""))
    start = int(match.group(1)) if match else 0
    upstream = None
    for attempt in range(3):
        try:
            url = audio_url(video_id)
        except Exception as error:
            handler.send_error(502, str(error)[:200])
            return
        size = re.search(r"[?&]clen=(\d+)", url)
        total = int(size.group(1)) if size else None
        headers = {"User-Agent": VISION_AGENT}
        if total:
            if start >= total:
                handler.send_response(416)
                handler.send_header("Content-Range", "bytes */%d" % total)
                handler.send_header("Content-Length", "0")
                handler.end_headers()
                return
            end = min(int(match.group(2)), total - 1) if match and match.group(2) else total - 1
            link = "%s&range=%d-%d" % (url, start, end)
        else:
            link = url
            if match:
                headers["Range"] = handler.headers["Range"]
        try:
            upstream = urllib.request.urlopen(urllib.request.Request(link, headers=headers), timeout=20)
            break
        except urllib.error.HTTPError as error:
            if error.code in (403, 410) and attempt < 2:
                forget(video_id)
                time.sleep(0.4 * (attempt + 1))
                continue
            handler.send_error(error.code)
            return
        except OSError as error:
            handler.send_error(502, str(error)[:200])
            return
    if upstream is None:
        handler.send_error(502)
        return
    with upstream:
        if total:
            handler.send_response(206 if match else 200)
            handler.send_header("Content-Length", str(end - start + 1))
            if match:
                handler.send_header("Content-Range", "bytes %d-%d/%d" % (start, end, total))
        else:
            handler.send_response(upstream.status)
            for name in ("Content-Length", "Content-Range"):
                if upstream.headers.get(name):
                    handler.send_header(name, upstream.headers[name])
        handler.send_header("Content-Type", upstream.headers.get("Content-Type", "audio/webm"))
        handler.send_header("Accept-Ranges", "bytes" if total else "none")
        handler.end_headers()
        try:
            while True:
                chunk = upstream.read(65536)
                if not chunk:
                    break
                handler.wfile.write(chunk)
        except (BrokenPipeError, ConnectionResetError, OSError):
            pass  # GStreamer closed the connection (a seek, or the song changed)


def is_stream_link(url):
    return "googlevideo.com/" in (url or "")


def cover_bytes(track, small=False):
    url = track.cover_url
    if not url:
        return None
    if small:
        url = url.replace("=w544-h544", "=w120-h120")
    request = urllib.request.Request(url, headers={"User-Agent": BROWSER_AGENT})
    try:
        with urllib.request.urlopen(request, timeout=10) as response:
            return response.read(5 * 1024 * 1024)
    except (OSError, ValueError):
        return None
