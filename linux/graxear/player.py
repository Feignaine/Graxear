"""Playback with GStreamer: gapless transitions, ReplayGain, a 10-band equalizer and the play queue."""

import math
import os
import random
import threading

import gi

gi.require_version("Gst", "1.0")
gi.require_version("GstPbutils", "1.0")
from gi.repository import GLib, GObject, Gst, GstPbutils  # noqa: E402

EQ_FREQUENCIES = (31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000)
EQ_PRESETS = (
    ("flat", (0, 0, 0, 0, 0, 0, 0, 0, 0, 0)),
    ("bassBoost", (6, 5, 4, 2, 0, 0, 0, 0, 0, 0)),
    ("lessBass", (-6, -5, -4, -2, 0, 0, 0, 0, 0, 0)),
    ("trebleBoost", (0, 0, 0, 0, 0, 1, 2, 4, 5, 6)),
    ("lessTreble", (0, 0, 0, 0, 0, -1, -2, -4, -5, -6)),
    ("rock", (5, 4, 2, -1, -2, -1, 2, 3, 4, 4)),
    ("pop", (-1, 1, 3, 4, 3, 1, -1, -1, 0, 1)),
    ("jazz", (3, 2, 1, 2, -1, -1, 0, 1, 2, 3)),
    ("classical", (4, 3, 2, 1, -1, -1, 0, 2, 3, 4)),
    ("electronic", (5, 4, 1, 0, -2, 1, 0, 1, 4, 5)),
    ("hiphop", (5, 4, 2, 3, -1, -1, 1, 0, 2, 3)),
    ("vocal", (-2, -3, -2, 1, 3, 4, 4, 3, 1, 0)),
    ("acoustic", (4, 3, 2, 1, 1, 1, 2, 2, 3, 2)),
    ("loudness", (6, 4, 0, 0, -2, 0, -1, -4, 4, 2)),
)
PRESET_VALUES = dict(EQ_PRESETS)

PLAY_FLAG_AUDIO = 1 << 1
PLAY_FLAG_SOFT_VOLUME = 1 << 4


def _make(factory, name=None):
    return Gst.ElementFactory.make(factory, name)


class Player(GObject.Object):
    __gsignals__ = {
        "track-changed": (GObject.SignalFlags.RUN_FIRST, None, ()),
        "state-changed": (GObject.SignalFlags.RUN_FIRST, None, ()),
        "queue-changed": (GObject.SignalFlags.RUN_FIRST, None, ()),
        "seeked": (GObject.SignalFlags.RUN_FIRST, None, (float,)),
        "error": (GObject.SignalFlags.RUN_FIRST, None, (str,)),
    }

    def __init__(self, settings):
        super().__init__()
        self.settings = settings
        self.items = []
        self.index = -1
        self._original = None
        self._pending = None
        self._lock = threading.Lock()
        self._errors = 0
        self.playing = False
        self.stopped = True
        self.repeat = settings["repeat"] if settings["repeat"] in ("off", "all", "one") else "off"
        self.shuffle = bool(settings["shuffle"])
        self.has_equalizer = False

        self.playbin = _make("playbin", "player")
        if self.playbin is None:
            raise RuntimeError("GStreamer's playbin is missing (install gstreamer1.0-plugins-base).")
        self.playbin.set_property("flags", PLAY_FLAG_AUDIO | PLAY_FLAG_SOFT_VOLUME)
        sink_name = os.environ.get("GRAXEAR_AUDIOSINK")
        if sink_name:
            sink = Gst.parse_bin_from_description(sink_name, True)
            self.playbin.set_property("audio-sink", sink)
        self._build_filter()
        self.playbin.connect("about-to-finish", self._about_to_finish)
        bus = self.playbin.get_bus()
        bus.add_signal_watch()
        bus.connect("message", self._on_message)
        self.set_volume(settings["volume"])
        self.apply_equalizer()

    # ── Pipeline ──

    def _build_filter(self):
        """audioconvert → gain (ReplayGain + preamp) → equalizer → soft limiter. Elements that are not
        installed are left out."""
        chain = [_make("audioconvert")]
        self.gain = _make("volume", "gain")
        chain.append(self.gain)
        self.equalizer = _make("equalizer-10bands", "equalizer")
        if self.equalizer is not None:
            self.has_equalizer = True
            chain.append(self.equalizer)
        chain.append(_make("audioconvert"))
        self.limiter = _make("rglimiter", "limiter")
        if self.limiter is not None:
            self.limiter.set_property("enabled", False)
            chain.append(self.limiter)
            chain.append(_make("audioconvert"))
        if any(element is None for element in chain):
            return  # without audioconvert / volume nothing can be filtered; play unfiltered
        bin_ = Gst.Bin.new("graxear-filter")
        for element in chain:
            bin_.add(element)
        for first, second in zip(chain, chain[1:]):
            first.link(second)
        bin_.add_pad(Gst.GhostPad.new("sink", chain[0].get_static_pad("sink")))
        bin_.add_pad(Gst.GhostPad.new("src", chain[-1].get_static_pad("src")))
        self.playbin.set_property("audio-filter", bin_)

    def apply_equalizer(self):
        """Sets the equalizer bands and the overall gain from the settings and the current song."""
        enabled = bool(self.settings["eq_enabled"])
        bands = [float(v) for v in self.settings["eq_bands"]] if enabled else [0.0] * 10
        if self.equalizer is not None:
            for number, value in enumerate(bands):
                self.equalizer.set_property("band%d" % number, max(-24.0, min(12.0, value)))
        preamp = float(self.settings["eq_preamp"]) if enabled else 0.0
        decibels, peak = self._replaygain()
        linear = math.pow(10.0, (decibels + preamp) / 20.0)
        if peak and peak > 0:
            # Clipping protection: never raise a song above its loudest sample.
            linear = min(linear, max(1.0, math.pow(10.0, preamp / 20.0)) / peak)
        self.gain.set_property("volume", max(0.0, min(10.0, linear)))
        boosting = linear > 1.0001 or any(v > 0 for v in bands)
        if self.limiter is not None:
            # Rounds off peaks gently instead of hard clipping; only needed when something is boosted.
            self.limiter.set_property("enabled", boosting)

    def _replaygain(self):
        mode = self.settings["replaygain"]
        track = self.current
        if track is None or mode == "off":
            return 0.0, None
        if mode == "album" and track.rg_album is not None:
            return track.rg_album, track.rg_album_peak
        if track.rg_track is not None:
            return track.rg_track, track.rg_track_peak
        if track.rg_album is not None:
            return track.rg_album, track.rg_album_peak
        return 0.0, None

    # ── State ──

    @property
    def current(self):
        return self.items[self.index] if 0 <= self.index < len(self.items) else None

    def position(self):
        ok, value = self.playbin.query_position(Gst.Format.TIME)
        return value / Gst.SECOND if ok and value >= 0 else 0.0

    def duration(self):
        ok, value = self.playbin.query_duration(Gst.Format.TIME)
        if ok and value > 0:
            return value / Gst.SECOND
        track = self.current
        return track.duration if track else 0.0

    def set_volume(self, value):
        value = max(0.0, min(1.0, float(value)))
        # A cubic curve makes the slider feel even across its range.
        self.playbin.set_property("volume", value ** 3)
        self.settings["volume"] = value

    # ── Playing ──

    def play_list(self, tracks, start=0, shuffle=None):
        if not tracks:
            return
        if shuffle is not None:
            self.shuffle = shuffle
            self.settings["shuffle"] = shuffle
        start = max(0, min(start, len(tracks) - 1))
        with self._lock:
            self.items = list(tracks)
            self._original = None
            if self.shuffle:
                self._original = list(self.items)
                first = self.items.pop(start)
                random.shuffle(self.items)
                self.items.insert(0, first)
                start = 0
        self._load(start)
        self.emit("queue-changed")

    def _load(self, index, play=True):
        if not 0 <= index < len(self.items):
            return
        self.index = index
        self._pending = None
        self.playbin.set_state(Gst.State.READY)
        self.playbin.set_property("uri", self.items[index].uri)
        self.apply_equalizer()
        self.playbin.set_state(Gst.State.PLAYING if play else Gst.State.PAUSED)
        self.playing = play
        self.stopped = False
        self.emit("track-changed")
        self.emit("state-changed")

    def toggle(self):
        if self.current is None:
            return
        if self.playing:
            self.pause()
        else:
            self.play()

    def play(self):
        if self.current is None:
            return
        _, state, _ = self.playbin.get_state(0)
        if state in (Gst.State.NULL, Gst.State.READY):
            self._load(self.index)
            return
        self.playbin.set_state(Gst.State.PLAYING)
        self.playing = True
        self.stopped = False
        self.emit("state-changed")

    def pause(self):
        if self.current is None:
            return
        self.playbin.set_state(Gst.State.PAUSED)
        self.playing = False
        self.emit("state-changed")

    def stop(self):
        self.playbin.set_state(Gst.State.READY)
        self.playing = False
        self.stopped = True
        self._pending = None
        self.emit("state-changed")

    def next(self):
        target = self._next_index(automatic=False)
        if target is not None:
            self._load(target, play=True)

    def previous(self):
        if self.position() > 3 or self.index <= 0:
            if self.index <= 0 and self.repeat == "all" and self.position() <= 3 and self.items:
                self._load(len(self.items) - 1)
            else:
                self.seek(0)
            return
        self._load(self.index - 1)

    def seek(self, seconds):
        if self.current is None:
            return
        seconds = max(0.0, seconds)
        if not self._seek_now(seconds):
            # Right after a song change the pipeline may refuse a seek for a moment; try again shortly.
            GLib.timeout_add(150, lambda: self._seek_now(seconds) and False)
        self.emit("seeked", seconds)

    def _seek_now(self, seconds):
        return self.playbin.seek_simple(Gst.Format.TIME, Gst.SeekFlags.FLUSH | Gst.SeekFlags.ACCURATE, int(seconds * Gst.SECOND))

    def jump(self, index):
        self._load(index)

    def _next_index(self, automatic):
        count = len(self.items)
        if count == 0:
            return None
        if automatic and self.repeat == "one":
            return self.index
        if self.index + 1 < count:
            return self.index + 1
        return 0 if self.repeat != "off" else None

    def set_repeat(self, mode):
        self.repeat = mode
        self.settings["repeat"] = mode
        self.emit("state-changed")

    def cycle_repeat(self):
        self.set_repeat({"off": "all", "all": "one"}.get(self.repeat, "off"))

    def set_shuffle(self, value):
        if value == self.shuffle:
            return
        self.shuffle = value
        self.settings["shuffle"] = value
        current = self.current
        with self._lock:
            if value and self.items:
                self._original = list(self.items)
                rest = self.items[self.index + 1:] + self.items[:max(self.index, 0)]
                random.shuffle(rest)
                self.items = ([current] if current else []) + rest
                self.index = 0 if current else -1
            elif not value and self._original is not None:
                extra = [t for t in self.items if t not in self._original]
                self.items = self._original + extra
                self.index = self._index_of(current)
                self._original = None
        self.emit("state-changed")
        self.emit("queue-changed")

    def _index_of(self, track, start=0):
        for i in range(start, len(self.items)):
            if self.items[i] is track:
                return i
        for i in range(0, min(start, len(self.items))):
            if self.items[i] is track:
                return i
        return -1

    # ── Queue ──

    def play_next(self, tracks):
        if self.current is None:
            self.play_list(tracks)
            return
        with self._lock:
            self.items[self.index + 1:self.index + 1] = list(tracks)
            if self._original is not None:
                self._original.extend(tracks)
        self.emit("queue-changed")

    def add_to_queue(self, tracks):
        if self.current is None:
            self.play_list(tracks)
            return
        with self._lock:
            self.items.extend(tracks)
            if self._original is not None:
                self._original.extend(tracks)
        self.emit("queue-changed")

    def remove(self, indexes):
        indexes = sorted(set(i for i in indexes if 0 <= i < len(self.items) and i != self.index), reverse=True)
        if not indexes:
            return
        with self._lock:
            for i in indexes:
                removed = self.items.pop(i)
                if self._original is not None and removed in self._original:
                    self._original.remove(removed)
                if i < self.index:
                    self.index -= 1
        self.emit("queue-changed")

    def move(self, index, offset):
        target = index + offset
        if not (0 <= index < len(self.items) and 0 <= target < len(self.items)):
            return
        with self._lock:
            current = self.current
            item = self.items.pop(index)
            self.items.insert(target, item)
            self.index = self._index_of(current)
        self.emit("queue-changed")

    def clear_upcoming(self):
        with self._lock:
            del self.items[self.index + 1:]
            self._original = None
        self.emit("queue-changed")

    def forget(self, paths):
        """Takes songs whose folder was removed out of the queue (the playing song keeps playing)."""
        paths = set(paths)
        indexes = [i for i, t in enumerate(self.items) if t.path in paths]
        self.remove(indexes)

    # ── GStreamer callbacks ──

    def _about_to_finish(self, playbin):
        # Called on a streaming thread shortly before the song ends: queue the next one for a gapless join.
        if not self.settings["gapless"]:
            return
        with self._lock:
            target = self._next_index(automatic=True)
            if target is None:
                return
            track = self.items[target]
        self._pending = track
        playbin.set_property("uri", track.uri)

    def _on_message(self, bus, message):
        kind = message.type
        if kind == Gst.MessageType.STREAM_START:
            pending = self._pending
            if pending is not None:
                self._pending = None
                index = self._index_of(pending, self.index + 1)
                if index >= 0:
                    self.index = index
                self._errors = 0
                self.apply_equalizer()
                self.emit("track-changed")
        elif kind == Gst.MessageType.EOS:
            target = self._next_index(automatic=True)
            if target is not None:
                self._load(target)
            else:
                self.playbin.set_state(Gst.State.READY)
                self.playing = False
                self.stopped = True
                self.emit("state-changed")
        elif kind == Gst.MessageType.ERROR:
            error, _debug = message.parse_error()
            self._errors += 1
            self.emit("error", error.message if error else "")
            self._pending = None
            target = self._next_index(automatic=False)
            if self._errors < 3 and target is not None and target != self.index:
                GLib.idle_add(self._load, target)
            else:
                self.playbin.set_state(Gst.State.READY)
                self.playing = False
                self.stopped = True
                self.emit("state-changed")
        elif kind == Gst.MessageType.ELEMENT and GstPbutils.is_missing_plugin_message(message):
            self.emit("error", GstPbutils.missing_plugin_message_get_description(message))
        elif kind == Gst.MessageType.STATE_CHANGED and message.src is self.playbin:
            self.emit("state-changed")

    def shutdown(self):
        self.playbin.set_state(Gst.State.NULL)
