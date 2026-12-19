"""Discord "Listening to" status, over the local socket the Discord desktop app opens (discord-ipc-0 … 9).

Works with the normal, Flatpak and Snap versions of Discord. Runs on its own thread, reconnects when
Discord starts later, and only sends the latest activity (Discord allows about five updates per 20 seconds).
"""

import collections
import hashlib
import select
import json
import os
import re
import socket
import struct
import threading
import time
import urllib.parse
import urllib.request
import uuid

from . import USER_AGENT
from .store import read_json, write_json

OFF, NO_ID, WAITING, CONNECTED, REJECTED = "off", "noId", "waiting", "connected", "rejected"


def valid_client_id(text):
    return bool(re.fullmatch(r"\d{15,21}", text or ""))


def _socket_paths():
    bases = []
    for variable in ("XDG_RUNTIME_DIR", "TMPDIR", "TMP", "TEMP"):
        value = os.environ.get(variable)
        if value and value not in bases:
            bases.append(value)
    bases.append("/tmp")
    paths = []
    for base in bases:
        for sub in ("", "app/com.discordapp.Discord", "app/com.discordapp.DiscordCanary", "snap.discord", "snap.discord-canary",
                    ".flatpak/dev.vencord.Vesktop/xdg-run", "app/dev.vencord.Vesktop"):
            for number in range(10):
                paths.append(os.path.join(base, sub, "discord-ipc-%d" % number))
    return paths


class DiscordPresence:
    def __init__(self, on_status=None, on_join=None):
        self.on_status = on_status
        # Called on the presence thread with the join secret (a Jam code) when someone pressed Join on our status.
        self.on_join = on_join
        self.gate = threading.Condition()
        self.enabled = False
        self.client_id = ""
        self.activity = None
        self.dirty = False
        self.closing = False
        self.version = 0
        self.status = OFF
        self.sock = None
        self.send_times = collections.deque()
        self.pinged = time.monotonic()
        self.thread = threading.Thread(target=self._run, name="Discord presence", daemon=True)
        self.thread.start()

    def configure(self, enabled, client_id):
        client_id = (client_id or "").strip()
        with self.gate:
            if self.enabled == enabled and self.client_id == client_id:
                return
            self.enabled = enabled
            self.client_id = client_id
            self.version += 1
            self.dirty = True
            self.gate.notify_all()

    def set_activity(self, activity):
        """activity: the Discord activity object (a dict), or None to clear the profile."""
        with self.gate:
            self.activity = activity
            self.dirty = True
            self.gate.notify_all()

    def close(self):
        with self.gate:
            self.closing = True
            self.gate.notify_all()
        self.thread.join(1.5)

    def _set_status(self, status):
        if status != self.status:
            self.status = status
            if self.on_status is not None:
                self.on_status(status)

    def _wait(self, seconds=None, wake_on_activity=True):
        """Sleeps until the time is up, the settings change, Graxify closes, or (optionally) a new
        activity arrives. Never returns early otherwise, so the thread does not spin."""
        deadline = None if seconds is None else time.monotonic() + seconds
        with self.gate:
            version = self.version
            while not self.closing and self.version == version and not (wake_on_activity and self.dirty):
                remaining = None if deadline is None else deadline - time.monotonic()
                if remaining is not None and remaining <= 0:
                    break
                self.gate.wait(remaining)

    def _run(self):
        connected_version = -1
        rejected_version = -1
        next_attempt = 0.0
        while True:
            with self.gate:
                if self.closing:
                    break
                enabled, client_id, version = self.enabled, self.client_id, self.version
                dirty, activity = self.dirty, self.activity
            if self.sock is not None and version != connected_version:
                self._disconnect()
                continue
            if not enabled:
                self._set_status(OFF)
                with self.gate:
                    self.dirty = False
                self._wait()
                continue
            if not valid_client_id(client_id):
                self._set_status(NO_ID)
                with self.gate:
                    self.dirty = False
                self._wait()
                continue
            if self.sock is None:
                if rejected_version == version:
                    self._set_status(REJECTED)
                    with self.gate:
                        self.dirty = False
                    self._wait()
                    continue
                delay = next_attempt - time.monotonic()
                if delay > 0:
                    self._wait(delay, wake_on_activity=False)
                    continue
                result = self._connect(client_id)
                if result is None:
                    self._set_status(WAITING)
                    next_attempt = time.monotonic() + 10
                    continue
                if result is False:
                    rejected_version = version
                    continue
                connected_version = version
                self._set_status(CONNECTED)
                with self.gate:
                    self.dirty = True
                continue
            if not dirty:
                # Short waits, so a Join from Discord is answered at once; a ping every 15 seconds notices a closed Discord.
                self._wait(1)
                if self.sock is not None and not self._poll():
                    self._disconnect()
                    next_attempt = time.monotonic() + 2
                elif self.sock is not None and time.monotonic() - self.pinged > 15:
                    self.pinged = time.monotonic()
                    if not self._alive():
                        self._disconnect()
                        next_attempt = time.monotonic() + 2
                continue
            now = time.monotonic()
            while self.send_times and now - self.send_times[0] > 20:
                self.send_times.popleft()
            if len(self.send_times) >= 5:
                self._wait(self.send_times[0] + 20.5 - now, wake_on_activity=False)
                continue
            with self.gate:
                self.dirty = False
            self.send_times.append(now)
            if not self._send(1, self._set_activity(activity)):
                self._disconnect()
                next_attempt = time.monotonic() + 2
                with self.gate:
                    self.dirty = True
        if self.sock is not None:
            self._send(1, self._set_activity(None))
            self._disconnect()

    def _set_activity(self, activity):
        args = {"pid": os.getpid()}
        if activity is not None:
            args["activity"] = activity
        return {"cmd": "SET_ACTIVITY", "args": args, "nonce": uuid.uuid4().hex}

    def _connect(self, client_id):
        """True when connected, False when Discord refused the application ID, None when Discord is not running."""
        for path in _socket_paths():
            if not os.path.exists(path):
                continue
            candidate = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
            candidate.settimeout(5)
            try:
                candidate.connect(path)
            except OSError:
                candidate.close()
                continue
            self.sock = candidate
            if not self._send(0, {"v": 1, "client_id": client_id}):
                self._disconnect()
                continue
            reply = self._receive()
            if reply is None:
                self._disconnect()
                continue
            opcode, data = reply
            if opcode == 1 and data.get("evt") == "READY":
                # Join buttons on someone's Discord status lead here.
                self._send(1, {"cmd": "SUBSCRIBE", "evt": "ACTIVITY_JOIN", "args": {}, "nonce": uuid.uuid4().hex})
                return True
            self._disconnect()
            if opcode == 2:  # CLOSE: unknown application ID
                return False
        return None

    def _dispatch(self, data):
        if data.get("evt") == "ACTIVITY_JOIN" and self.on_join is not None:
            secret = str((data.get("data") or {}).get("secret") or "")
            if secret:
                self.on_join(secret)

    def _poll(self):
        """Reads what Discord sent meanwhile; False when the connection is gone."""
        sock = self.sock
        while sock is not None:
            try:
                ready, _w, _x = select.select([sock], [], [], 0)
            except (OSError, ValueError):
                return False
            if not ready:
                return True
            reply = self._receive()
            if reply is None or reply[0] == 2:
                return False
            if reply[0] == 1:
                self._dispatch(reply[1])
        return False

    def _alive(self):
        """Pings Discord and reads replies, so a closed Discord is noticed."""
        if not self._send(3, {"nonce": uuid.uuid4().hex}):
            return False
        while True:
            reply = self._receive(timeout=5)
            if reply is None:
                return False
            if reply[0] in (4, 1):  # PONG, or an answer to an earlier command
                if reply[0] == 4:
                    return True
                self._dispatch(reply[1])
                continue
            return reply[0] != 2

    def _send(self, opcode, payload):
        sock = self.sock
        if sock is None:
            return False
        body = json.dumps(payload, ensure_ascii=False).encode("utf-8")
        try:
            sock.sendall(struct.pack("<ii", opcode, len(body)) + body)
            return True
        except OSError:
            return False

    def _receive(self, timeout=5):
        sock = self.sock
        if sock is None:
            return None
        try:
            sock.settimeout(timeout)
            header = self._read_exact(sock, 8)
            if header is None:
                return None
            opcode, length = struct.unpack("<ii", header)
            body = self._read_exact(sock, length) if length > 0 else b"{}"
            if body is None:
                return None
            return opcode, json.loads(body.decode("utf-8", "replace") or "{}")
        except (OSError, ValueError, struct.error):
            return None

    @staticmethod
    def _read_exact(sock, count):
        data = b""
        while len(data) < count:
            chunk = sock.recv(count - len(data))
            if not chunk:
                return None
            data += chunk
        return data

    def _disconnect(self):
        sock, self.sock = self.sock, None
        if sock is not None:
            try:
                sock.close()
            except OSError:
                pass


def fit(text, limit=128):
    text = (text or "").strip()
    if len(text) < 2:
        text = (text + "  ")[:2]
    return text if len(text) <= limit else text[:limit - 1] + "…"


# ───────────────────────────── Covers for Discord ─────────────────────────────

def _get_json(url):
    request = urllib.request.Request(url, headers={"User-Agent": USER_AGENT})
    with urllib.request.urlopen(request, timeout=8) as response:
        return json.loads(response.read().decode("utf-8", "replace"))


def _normalize(text):
    text = re.sub(r"\(.*?\)|\[.*?\]", " ", text or "")
    return "".join(c for c in text.casefold() if c.isalnum())


def same_text(a, b):
    x, y = _normalize(a), _normalize(b)
    if not x or not y:
        return False
    return x == y or (min(len(x), len(y)) >= 4 and (x.startswith(y) or y.startswith(x)))


def same_artist(wanted, found):
    first = re.split(r"\s*(?:,|&|;|/|\bfeat\.?|\bft\.?|\bwith\b|\sx\s)\s*", wanted or "", flags=re.IGNORECASE)[0]
    x, y = _normalize(first), _normalize(found)
    if not x:
        return True
    return bool(y) and (x in y or y in x)


def _https(url):
    return url if url and url.startswith("https://") and len(url) <= 256 else None


def _itunes(term, entity):
    query = urllib.parse.urlencode({"media": "music", "limit": 10, "entity": entity, "term": term.strip()})
    return _get_json("https://itunes.apple.com/search?" + query).get("results") or []


def _deezer(kind, query):
    return _get_json("https://api.deezer.com/search/%s?limit=10&q=%s" % (kind, urllib.parse.quote(query.strip()))).get("data") or []


def _itunes_art(item):
    url = _https(item.get("artworkUrl100"))
    return url.replace("100x100bb", "512x512bb") if url else None


def find_online_cover(album_artist, album, artist, title):
    """Looks the album (or the song) up on iTunes, then Deezer. Returns an https picture link or None."""
    def attempt(search):
        try:
            return search()
        except Exception:
            return None

    def itunes_album():
        for item in _itunes(album_artist + " " + album, "album"):
            if same_text(item.get("collectionName"), album) and same_artist(album_artist, item.get("artistName")):
                return _itunes_art(item)
        return None

    def deezer_album():
        for item in _deezer("album", album_artist + " " + album):
            if same_text(item.get("title"), album) and same_artist(album_artist, (item.get("artist") or {}).get("name")):
                return _https(item.get("cover_big"))
        return None

    def itunes_song():
        fallback = None
        for item in _itunes(artist + " " + title, "song"):
            if not same_text(item.get("trackName"), title) or not same_artist(artist, item.get("artistName")):
                continue
            if same_text(item.get("collectionName"), album):
                return _itunes_art(item)
            fallback = fallback or item
        return _itunes_art(fallback) if fallback else None

    def deezer_song():
        fallback = None
        for item in _deezer("track", artist + " " + title):
            found_album = item.get("album") or {}
            if not same_text(item.get("title"), title) or not same_artist(artist, (item.get("artist") or {}).get("name")):
                continue
            if same_text(found_album.get("title"), album):
                return _https(found_album.get("cover_big"))
            fallback = fallback or found_album
        return _https(fallback.get("cover_big")) if fallback else None

    url = None
    if album.strip():
        url = attempt(itunes_album) or attempt(deezer_album)
    if url is None and title.strip():
        url = attempt(itunes_song) or attempt(deezer_song)
    return url


class CoverUploader:
    """Puts a song's own cover online once so Discord can show it (Discord cannot read files on this PC).
    Uses freeimage.host with the public API key from its documentation; links are remembered in
    cover-links.json, so the same picture is never uploaded twice."""

    ENDPOINT = "https://freeimage.host/api/1/upload"
    PUBLIC_KEY = "6d207e02198a847aa98d0a2a901485a5"

    def __init__(self, path):
        self.path = path
        self.lock = threading.Lock()
        self.links = None
        self.paused_until = 0.0

    def link(self, picture):
        if not picture:
            return None
        digest = hashlib.sha256(picture).hexdigest()
        with self.lock:
            if self.links is None:
                data = read_json(self.path, [])
                self.links = {item["hash"]: item for item in data if isinstance(item, dict) and "hash" in item and "url" in item}
            known = self.links.get(digest)
            if known and time.time() - known.get("uploaded", 0) < 30 * 86400:
                return known["url"]
            if time.time() < self.paused_until:
                return known["url"] if known else None
        jpeg = _jpeg(picture, 512)
        if jpeg is None:
            return known["url"] if known else None
        try:
            url = self._upload(jpeg)
        except Exception:
            with self.lock:
                self.paused_until = time.time() + 15 * 60
            return known["url"] if known else None
        with self.lock:
            self.links[digest] = {"hash": digest, "url": url, "uploaded": time.time()}
            try:
                write_json(self.path, list(self.links.values()))
            except OSError:
                pass
        return url

    def _upload(self, jpeg):
        boundary = "----graxify" + uuid.uuid4().hex
        parts = []
        for name, value in (("key", self.PUBLIC_KEY), ("action", "upload"), ("format", "json")):
            parts.append(("--%s\r\nContent-Disposition: form-data; name=\"%s\"\r\n\r\n%s\r\n" % (boundary, name, value)).encode())
        parts.append(("--%s\r\nContent-Disposition: form-data; name=\"source\"; filename=\"cover.jpg\"\r\n"
                      "Content-Type: image/jpeg\r\n\r\n" % boundary).encode() + jpeg + b"\r\n")
        parts.append(("--%s--\r\n" % boundary).encode())
        request = urllib.request.Request(self.ENDPOINT, data=b"".join(parts), headers={
            "User-Agent": USER_AGENT, "Content-Type": "multipart/form-data; boundary=" + boundary,
        })
        with urllib.request.urlopen(request, timeout=30) as response:
            reply = json.loads(response.read().decode("utf-8", "replace"))
        url = _https(((reply or {}).get("image") or {}).get("url"))
        if reply.get("status_code") != 200 or not url:
            raise IOError("upload failed")
        return url


def _jpeg(picture, size):
    from .covers import pixbuf_from_bytes
    pixbuf = pixbuf_from_bytes(picture, size)
    if pixbuf is None:
        return None
    ok, data = pixbuf.save_to_bufferv("jpeg", ["quality"], ["90"])
    return bytes(data) if ok else None
