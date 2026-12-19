"""Songs saved to play without internet, like the offline mode of other streaming apps (YouTube Music songs).

They are kept in Graxify's data folder, scrambled with a key of this installation, so they are not music files that
play anywhere else or can be shared: only Graxify plays them, through its small web server on this computer.
"""

import hashlib
import os
import re
import threading
import time
import urllib.error
import urllib.request

from . import youtube

PAD = 4096
_lock = threading.Lock()
_folder = None
_pad = b""
_saved = set()
_types = {}


def init(data_folder):
    global _folder, _pad
    folder = os.path.join(data_folder, "offline")
    os.makedirs(folder, exist_ok=True)
    key_file = os.path.join(folder, "key")
    key = b""
    if os.path.exists(key_file):
        with open(key_file, "rb") as f:
            key = f.read()
    if len(key) < 16:
        key = os.urandom(32)
        descriptor = os.open(key_file, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
        with os.fdopen(descriptor, "wb") as f:
            f.write(key)
    _pad = b"".join(hashlib.sha256(key + block.to_bytes(4, "little")).digest() for block in range(PAD // 32))
    _folder = folder
    with _lock:
        _saved.clear()
        _types.clear()
        listing = os.path.join(folder, "saved.txt")
        if os.path.exists(listing):
            with open(listing, encoding="utf-8") as f:
                for line in f.read().splitlines():
                    path, _, kind = line.partition("\t")
                    if path and os.path.exists(_file(path)):
                        _saved.add(path)
                        _types[path] = kind or "audio/webm"
    # Pieces of songs that were still being saved when Graxify closed.
    for name in os.listdir(folder):
        if name.endswith(".part"):
            try:
                os.remove(os.path.join(folder, name))
            except OSError:
                pass


def can_save(track):
    return youtube.is_youtube(track)


def has(path):
    with _lock:
        return path in _saved


def saved():
    with _lock:
        return set(_saved)


def size():
    if _folder is None:
        return 0
    total = 0
    for name in os.listdir(_folder):
        if name.endswith(".gxo"):
            try:
                total += os.path.getsize(os.path.join(_folder, name))
            except OSError:
                pass
    return total


def _name(path):
    return hashlib.sha1(path.encode("utf-8")).hexdigest()


def _file(path):
    return os.path.join(_folder, _name(path) + ".gxo")


def _write_list():
    with _lock:
        lines = ["%s\t%s" % (path, _types.get(path, "")) for path in sorted(_saved)]
    with open(os.path.join(_folder, "saved.txt"), "w", encoding="utf-8") as f:
        f.write("\n".join(lines))


def scramble(data, position):
    """XORs with this installation's key; doing it twice gives the original bytes back."""
    count = len(data)
    if count == 0:
        return data
    start = position % PAD
    key = (_pad * ((start + count) // PAD + 1))[start:start + count]
    return (int.from_bytes(data, "big") ^ int.from_bytes(key, "big")).to_bytes(count, "big")


def save(track, progress=None, cancelled=lambda: False):
    """Saves one song; blocks, so never on the GTK thread. Raises when it cannot be saved."""
    if _folder is None or has(track.path):
        return
    video_id = track.video_id
    response = None
    for attempt in range(3):
        url = youtube.audio_url(video_id)
        size = re.search(r"[?&]clen=(\d+)", url)
        if size:
            url += "&range=0-%d" % (int(size.group(1)) - 1)
        try:
            response = urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": youtube.VISION_AGENT}), timeout=20)
            break
        except urllib.error.HTTPError as error:
            if error.code in (403, 410) and attempt < 2:
                youtube.forget(video_id)
                time.sleep(0.4 * (attempt + 1))
                continue
            raise
    target = _file(track.path)
    part = target + ".part"
    written = 0
    with response:
        kind = response.headers.get("Content-Type", "audio/webm")
        if any(word in kind for word in ("json", "xml", "html")):
            raise OSError("The song was not sent.")
        length = int(response.headers.get("Content-Length") or 0)
        with open(part, "wb") as out:
            while True:
                if cancelled():
                    break
                chunk = response.read(65536)
                if not chunk:
                    break
                out.write(scramble(chunk, written))
                written += len(chunk)
                if progress is not None and length:
                    progress(min(1.0, written / length))
    if cancelled() or written == 0 or (length and written != length):
        try:
            os.remove(part)
        except OSError:
            pass
        if cancelled():
            return
        raise OSError("The download stopped before the end.")
    os.replace(part, target)
    with _lock:
        _saved.add(track.path)
        _types[track.path] = kind
    _write_list()


def remove(paths):
    for path in list(paths):
        with _lock:
            _saved.discard(path)
            _types.pop(path, None)
        try:
            os.remove(_file(path))
        except OSError:
            pass
    _write_list()


def remove_all():
    with _lock:
        _saved.clear()
        _types.clear()
    for name in os.listdir(_folder):
        if name.endswith((".gxo", ".part")):
            try:
                os.remove(os.path.join(_folder, name))
            except OSError:
                pass
    _write_list()


def local_uri(path):
    """Where the player gets a saved song: Graxify's web server on this computer gives the original bytes back."""
    return "http://127.0.0.1:%d/offline/%s" % (youtube.local_port(), _name(path))


def serve(handler, name):
    """Answers the player's request for a saved song (with Range, so it can seek)."""
    with _lock:
        path = next((p for p in _saved if _name(p) == name), None)
        kind = _types.get(path, "audio/webm")
    if path is None or not re.fullmatch(r"[0-9a-f]{40}", name):
        handler.send_error(404)
        return
    file_name = _file(path)
    try:
        total = os.path.getsize(file_name)
    except OSError:
        handler.send_error(404)
        return
    match = re.match(r"bytes=(\d+)-(\d*)", handler.headers.get("Range", ""))
    start = int(match.group(1)) if match else 0
    if start >= total and total > 0:
        handler.send_response(416)
        handler.send_header("Content-Range", "bytes */%d" % total)
        handler.send_header("Content-Length", "0")
        handler.end_headers()
        return
    end = min(int(match.group(2)), total - 1) if match and match.group(2) else total - 1
    handler.send_response(206 if match else 200)
    handler.send_header("Content-Length", str(end - start + 1))
    if match:
        handler.send_header("Content-Range", "bytes %d-%d/%d" % (start, end, total))
    handler.send_header("Content-Type", kind)
    handler.send_header("Accept-Ranges", "bytes")
    handler.end_headers()
    try:
        with open(file_name, "rb") as f:
            f.seek(start)
            position = start
            while position <= end:
                chunk = f.read(min(65536, end - position + 1))
                if not chunk:
                    break
                handler.wfile.write(scramble(chunk, position))
                position += len(chunk)
    except OSError:
        pass  # the player stopped reading
