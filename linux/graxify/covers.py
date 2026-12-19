"""Album covers, loaded in the background and kept small in memory and on disk."""

import hashlib
import os
import threading
from concurrent.futures import ThreadPoolExecutor

import gi

gi.require_version("Gdk", "3.0")
gi.require_version("GdkPixbuf", "2.0")
from gi.repository import Gdk, GdkPixbuf, GLib  # noqa: E402

from . import youtube  # noqa: E402
from .library import cover_bytes  # noqa: E402

THUMB_SIZE = 320


def pixbuf_from_bytes(data, size):
    """Decodes a picture straight at the wanted size (much faster than decoding the full picture)."""
    loader = GdkPixbuf.PixbufLoader()

    def prepared(_loader, width, height):
        if max(width, height) > size:
            scale = size / float(max(width, height))
            _loader.set_size(max(1, int(width * scale)), max(1, int(height * scale)))

    loader.connect("size-prepared", prepared)
    try:
        loader.write(data)
        loader.close()
        return loader.get_pixbuf()
    except GLib.Error:
        try:
            loader.close()
        except GLib.Error:
            pass
        return None


def square(pixbuf, size):
    """Crops to a centred square and scales to size × size."""
    width, height = pixbuf.get_width(), pixbuf.get_height()
    side = min(width, height)
    if width != height:
        pixbuf = pixbuf.new_subpixbuf((width - side) // 2, (height - side) // 2, side, side)
    if side != size:
        pixbuf = pixbuf.scale_simple(size, size, GdkPixbuf.InterpType.BILINEAR)
    return pixbuf


def rounded(pixbuf, radius):
    """Returns a copy with rounded corners (radius ≥ half the size makes a circle)."""
    import cairo
    width, height = pixbuf.get_width(), pixbuf.get_height()
    surface = cairo.ImageSurface(cairo.FORMAT_ARGB32, width, height)
    context = cairo.Context(surface)
    radius = min(radius, width / 2.0, height / 2.0)
    context.new_sub_path()
    context.arc(width - radius, radius, radius, -1.5708, 0)
    context.arc(width - radius, height - radius, radius, 0, 1.5708)
    context.arc(radius, height - radius, radius, 1.5708, 3.14159)
    context.arc(radius, radius, radius, 3.14159, 4.71239)
    context.close_path()
    context.clip()
    Gdk.cairo_set_source_pixbuf(context, pixbuf, 0, 0)
    context.paint()
    return Gdk.pixbuf_get_from_surface(surface, 0, 0, width, height)


class CoverCache:
    """Each cover is read once from the music file, saved as a small JPEG in the cache folder, and kept in
    memory per displayed size. Callbacks run on the main thread."""

    KEEP = 400

    def __init__(self, directory):
        self.directory = directory
        self.memory = {}
        self.missing = set()
        self.waiting = {}
        self.lock = threading.Lock()
        self.pool = ThreadPoolExecutor(max_workers=3, thread_name_prefix="covers")

    def _disk_path(self, track):
        key = "%s\n%s\n%s" % (track.path, track.mtime, track.size)
        return os.path.join(self.directory, hashlib.sha1(key.encode("utf-8", "surrogateescape")).hexdigest() + ".jpg")

    def cached(self, track, size, radius=0):
        return self.memory.get((track.path, size, radius))

    def request(self, track, size, callback, radius=0):
        """Calls callback(pixbuf or None) now if the cover is known, otherwise later from the main thread."""
        key = (track.path, size, radius)
        if key in self.memory:
            callback(self.memory[key])
            return
        if track.path in self.missing:
            callback(None)
            return
        with self.lock:
            if key in self.waiting:
                self.waiting[key].append(callback)
                return
            self.waiting[key] = [callback]
        self.pool.submit(self._load, track, size, radius, key)

    def _load(self, track, size, radius, key):
        try:
            pixbuf = self._load_square(track, size)
        except Exception:
            pixbuf = None
        GLib.idle_add(self._deliver, key, track.path, pixbuf, radius)

    def _load_square(self, track, size):
        disk = self._disk_path(track)
        if size <= THUMB_SIZE and os.path.exists(disk):
            try:
                return square(GdkPixbuf.Pixbuf.new_from_file_at_scale(disk, size, size, True), size)
            except GLib.Error:
                pass
        if youtube.is_kept(track):
            data = youtube.cover_bytes(track, small=size <= 120)
            if data and size <= 120:
                small = pixbuf_from_bytes(data, size)
                return square(small, size) if small is not None else None
        else:
            data = cover_bytes(track.path)
        if not data:
            return None
        if size <= THUMB_SIZE:
            thumb = pixbuf_from_bytes(data, THUMB_SIZE)
            if thumb is None:
                return None
            thumb = square(thumb, min(THUMB_SIZE, thumb.get_width(), thumb.get_height()))
            try:
                thumb.savev(disk, "jpeg", ["quality"], ["90"])
            except GLib.Error:
                pass
            return square(thumb, size)
        large = pixbuf_from_bytes(data, size)
        return square(large, size) if large is not None else None

    def _deliver(self, key, path, pixbuf, radius):
        if pixbuf is not None and radius:
            pixbuf = rounded(pixbuf, radius)  # drawing with cairo and GDK stays on the main thread
        if pixbuf is None:
            self.missing.add(path)
        else:
            self.memory[key] = pixbuf
            # A big library would otherwise keep every cover it ever showed; the oldest go first (shown again,
            # they come back quickly from the small JPEGs on disk).
            while len(self.memory) > self.KEEP:
                del self.memory[next(iter(self.memory))]
        with self.lock:
            callbacks = self.waiting.pop(key, [])
        for callback in callbacks:
            try:
                callback(pixbuf)
            except Exception:
                pass
        return False

    def art_file(self, track):
        """A file:// picture for the media controls of the desktop (MPRIS), or None."""
        disk = self._disk_path(track)
        if os.path.exists(disk):
            return disk
        try:
            pixbuf = self._load_square(track, THUMB_SIZE)
        except Exception:
            pixbuf = None
        return disk if pixbuf is not None and os.path.exists(disk) else None

    def shutdown(self):
        self.pool.shutdown(wait=False)
