"""Jam: listening together. The server (jam-server/ in the repository, a Cloudflare Worker) keeps one shared
queue and a clock ("song X, at second Y, playing or paused, as of server time T"); each Graxify plays the
song itself and follows that clock. No audio passes through the server.

The connection is a small WebSocket client on the standard library, so nothing extra has to be installed."""

import base64
import hashlib
import itertools
import json
import os
import random
import re
import socket
import ssl
import struct
import threading
import time
import urllib.parse
import urllib.request

SERVER = os.environ.get("GRAXIFY_JAM_URL", "").rstrip("/") or "https://graxify-jam.siegcles.workers.dev"
INVITE = "https://graxify.my.id/jam/?c="
CODE_ALPHABET = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"
USER_AGENT = "Graxify-Linux"


def code_from(text):
    """The code from what the user typed or pasted: "K7Q2XM", "k7q-2xm" or an invite link."""
    text = (text or "").strip()
    found = re.search(r"[?&]c=([A-Za-z0-9-]+)", text)
    if found:
        text = found.group(1)
    code = "".join(c for c in text.upper() if c.isalnum())
    return code if len(code) == 6 and all(c in CODE_ALPHABET for c in code) else None


def create(member, name):
    """Starts a new Jam and returns its code. Blocking."""
    body = json.dumps({"member": member, "name": name, "platform": "linux"}).encode()
    request = urllib.request.Request(SERVER + "/jam/new", data=body, method="POST",
                                     headers={"Content-Type": "application/json", "User-Agent": USER_AGENT})
    with urllib.request.urlopen(request, timeout=15) as response:
        return json.loads(response.read().decode())["code"]


def position_at(state, server_now):
    """Seconds into the current song, given the server's clock (milliseconds)."""
    pos = float(state.get("pos") or 0)
    if state.get("playing"):
        pos += max(0, server_now - int(state.get("updated") or 0)) / 1000.0
    return pos


def current_song(state):
    queue = state.get("queue") or []
    index = int(state.get("index", -1))
    return queue[index] if 0 <= index < len(queue) else None


# ── A minimal WebSocket client (RFC 6455): text messages, ping/pong, close ──

class WebSocketClosed(Exception):
    def __init__(self, code=1006, reason=""):
        super().__init__("closed %d %s" % (code, reason))
        self.code = code
        self.reason = reason


class WebSocket:
    def __init__(self, url, timeout=15):
        parts = urllib.parse.urlsplit(url)
        secure = parts.scheme in ("wss", "https")
        host = parts.hostname
        port = parts.port or (443 if secure else 80)
        path = (parts.path or "/") + ("?" + parts.query if parts.query else "")
        raw = socket.create_connection((host, port), timeout=timeout)
        if secure:
            raw = ssl.create_default_context().wrap_socket(raw, server_hostname=host)
        self.sock = raw
        self._send_lock = threading.Lock()
        self._buffer = b""
        key = base64.b64encode(os.urandom(16)).decode()
        host_header = host if port in (80, 443) else "%s:%d" % (host, port)
        request = ("GET %s HTTP/1.1\r\nHost: %s\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
                   "Sec-WebSocket-Key: %s\r\nSec-WebSocket-Version: 13\r\nUser-Agent: %s\r\n\r\n"
                   % (path, host_header, key, USER_AGENT))
        self.sock.sendall(request.encode())
        head = b""
        while b"\r\n\r\n" not in head:
            chunk = self.sock.recv(4096)
            if not chunk:
                raise WebSocketClosed(1006, "handshake")
            head += chunk
            if len(head) > 65536:
                raise WebSocketClosed(1002, "handshake")
        head, self._buffer = head.split(b"\r\n\r\n", 1)
        lines = head.decode("latin-1").split("\r\n")
        if " 101 " not in lines[0] + " ":
            raise WebSocketClosed(1002, lines[0])
        headers = {k.strip().lower(): v.strip() for k, _, v in (line.partition(":") for line in lines[1:])}
        expected = base64.b64encode(hashlib.sha1((key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11").encode()).digest()).decode()
        if headers.get("sec-websocket-accept") != expected:
            raise WebSocketClosed(1002, "handshake")
        self.sock.settimeout(None)

    def _read(self, count):
        while len(self._buffer) < count:
            chunk = self.sock.recv(65536)
            if not chunk:
                raise WebSocketClosed(1006, "")
            self._buffer += chunk
        data, self._buffer = self._buffer[:count], self._buffer[count:]
        return data

    def _send_frame(self, opcode, payload):
        header = bytes([0x80 | opcode])
        length = len(payload)
        if length < 126:
            header += bytes([0x80 | length])
        elif length < 65536:
            header += bytes([0x80 | 126]) + struct.pack("!H", length)
        else:
            header += bytes([0x80 | 127]) + struct.pack("!Q", length)
        mask = os.urandom(4)
        masked = bytes(b ^ mask[i % 4] for i, b in enumerate(payload))
        with self._send_lock:
            self.sock.sendall(header + mask + masked)

    def send(self, text):
        self._send_frame(0x1, text.encode("utf-8"))

    def receive(self):
        """The next text message. Raises WebSocketClosed when the connection ends."""
        message = b""
        while True:
            first, second = self._read(2)
            opcode = first & 0x0F
            length = second & 0x7F
            if length == 126:
                length = struct.unpack("!H", self._read(2))[0]
            elif length == 127:
                length = struct.unpack("!Q", self._read(8))[0]
            mask = self._read(4) if second & 0x80 else None
            payload = self._read(length)
            if mask:
                payload = bytes(b ^ mask[i % 4] for i, b in enumerate(payload))
            if opcode == 0x8:
                code = struct.unpack("!H", payload[:2])[0] if len(payload) >= 2 else 1005
                reason = payload[2:].decode("utf-8", "replace")
                try:
                    self._send_frame(0x8, payload[:2])
                except OSError:
                    pass
                raise WebSocketClosed(code, reason)
            if opcode == 0x9:
                self._send_frame(0xA, payload)
                continue
            if opcode == 0xA:
                continue
            message += payload
            if first & 0x80:
                return message.decode("utf-8", "replace")

    def close(self, code=1000):
        try:
            self._send_frame(0x8, struct.pack("!H", code))
        except OSError:
            pass
        try:
            self.sock.close()
        except OSError:
            pass


class JamClient:
    """The connection to one Jam. Reconnects by itself; on_message(dict) and on_status(text) are handed to
    `dispatch` (GLib.idle_add in the app), so they run on the main thread. Status is "connecting",
    "connected", "reconnecting" or "closed:<reason>"."""

    def __init__(self, code, member, name, on_message, on_status, dispatch):
        self.code = code
        self.member = member
        self.name = name
        self.on_message = on_message
        self.on_status = on_status
        self.dispatch = dispatch
        self.clock_offset = 0.0
        self._best_round_trip = None
        self._ws = None
        self._closed = threading.Event()
        self._thread = threading.Thread(target=self._run, name="jam", daemon=True)

    @property
    def server_now(self):
        return time.time() * 1000 + self.clock_offset

    def start(self):
        self._thread.start()

    def _status(self, value):
        self.dispatch(lambda: self.on_status(value) and False)

    def _run(self):
        attempt = 0
        while not self._closed.is_set():
            self._status("connecting" if attempt == 0 else "reconnecting")
            query = urllib.parse.urlencode({"member": self.member, "name": self.name, "platform": "linux"})
            url = SERVER.replace("http", "ws", 1) + "/jam/" + self.code + "/ws?" + query
            try:
                ws = WebSocket(url)
            except (OSError, WebSocketClosed):
                ws = None
            if ws is not None:
                self._ws = ws
                self._best_round_trip = None
                attempt = 0
                self._status("connected")
                pinger = threading.Thread(target=self._ping_loop, args=(ws,), name="jam ping", daemon=True)
                pinger.start()
                try:
                    while True:
                        self._handle(ws.receive())
                except WebSocketClosed as closed:
                    if 4000 <= closed.code <= 4003 and not self._closed.is_set():
                        self._closed.set()
                        self._status("closed:" + (closed.reason or "ended"))
                        return
                except OSError:
                    pass
                finally:
                    self._ws = None
                    ws.close()
            if self._closed.is_set():
                return
            attempt += 1
            self._status("reconnecting")
            self._closed.wait(min(15.0, 2 ** min(attempt - 1, 4)))

    def _ping_loop(self, ws):
        # A few quick pings first, so the clock is right from the start; then one every 10 seconds.
        for wait in itertools.chain((0.0, 0.7, 0.9), itertools.repeat(10.0)):
            if self._closed.wait(wait) or self._ws is not ws:
                return
            try:
                ws.send(json.dumps({"type": "ping", "t": int(time.time() * 1000)}))
            except OSError:
                return

    def _handle(self, text):
        received = time.time() * 1000
        try:
            message = json.loads(text)
        except ValueError:
            return
        kind = message.get("type")
        if kind == "pong":
            sent = float(message.get("t") or 0)
            round_trip = received - sent
            best = self._best_round_trip
            # The quickest answer gives the most accurate clock.
            if round_trip >= 0 and (best is None or round_trip <= best + 40):
                self._best_round_trip = round_trip if best is None else min(best, round_trip)
                self.clock_offset = float(message.get("server") or 0) - (sent + round_trip / 2)
            return
        if kind == "state" and self._best_round_trip is None and message.get("server"):
            self.clock_offset = float(message["server"]) - received
        self.dispatch(lambda: self.on_message(message) and False)

    def send(self, message):
        ws = self._ws
        if ws is None:
            return False
        try:
            ws.send(json.dumps(message))
            return True
        except OSError:
            return False

    def close(self):
        self._closed.set()
        ws = self._ws
        if ws is not None:
            ws.close()


def song_message(track):
    """What a YouTube Music song looks like when it is sent to the Jam."""
    return {"videoId": track.video_id, "title": track.title, "artist": track.artist, "album": track.album,
            "seconds": track.duration, "cover": getattr(track, "cover_url", "") or ""}


def random_member():
    return "%016x" % random.getrandbits(64)
