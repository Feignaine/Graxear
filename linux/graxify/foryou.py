"""For you: plays counted here, Home with shelves, daily mixes, Recap, quality badges and pictures to share.

plays.tsv has the same lines as on Windows and Android: .NET ticks, seconds heard, path, title, artist, album, flags."""

import datetime
import math
import os
import random
import time

import gi

gi.require_version("Gtk", "3.0")
from gi.repository import Gdk, GdkPixbuf, GLib, Gtk  # noqa: E402

from . import youtube  # noqa: E402
from .texts import t, tf  # noqa: E402
from .views import artist_label, cover_image, label, text_button  # noqa: E402

TICKS_1970 = 621355968000000000
LOSSLESS = ("FLAC", "ALAC", "WAV", "WAVE", "AIFF", "APE", "WAVPACK", "WV", "DSD", "DSF", "TTA", "PCM")


def is_lossless(track):
    if track is None or youtube.is_kept(track):
        return False
    return any(name in (track.codec or "").upper() for name in LOSSLESS)


def is_hi_res(track):
    return is_lossless(track) and (track.bits > 16 or track.rate > 48000)


def quality_badge(track):
    """"HI-RES" or "LOSSLESS", or nothing."""
    if is_hi_res(track):
        return "HI-RES"
    if is_lossless(track):
        return "LOSSLESS"
    return ""


class PlayRecord:
    __slots__ = ("at", "seconds", "path", "title", "artist", "album", "hi_res", "lossless")

    def __init__(self, at, seconds, path, title, artist, album, hi_res, lossless):
        self.at, self.seconds, self.path, self.title = at, seconds, path, title
        self.artist, self.album, self.hi_res, self.lossless = artist, album, hi_res, lossless


def _clean(text):
    return (text or "").replace("\t", " ").replace("\n", " ").replace("\r", " ")


class PlayLog:
    LIMIT = 60000

    def __init__(self, folder):
        self.path = os.path.join(folder, "plays.tsv")
        self.records = []
        try:
            with open(self.path, encoding="utf-8") as handle:
                for line in handle:
                    record = self._parse(line.rstrip("\n"))
                    if record is not None:
                        self.records.append(record)
        except OSError:
            pass

    def all(self):
        return list(self.records)

    @staticmethod
    def _parse(line):
        parts = line.split("\t")
        if len(parts) < 7:
            return None
        try:
            at = (int(parts[0]) - TICKS_1970) / 10000000.0
            seconds = int(parts[1])
        except ValueError:
            return None
        return PlayRecord(at, seconds, parts[2], parts[3], parts[4], parts[5], "h" in parts[6], "l" in parts[6])

    @staticmethod
    def _line(r):
        return "\t".join((str(int(r.at * 10000000) + TICKS_1970), str(r.seconds), _clean(r.path), _clean(r.title),
                          _clean(r.artist), _clean(r.album), ("h" if r.hi_res else "-") + ("l" if r.lossless else "-")))

    def add(self, record):
        self.records.append(record)
        try:
            if len(self.records) > self.LIMIT:
                del self.records[:len(self.records) - 50000]
                with open(self.path, "w", encoding="utf-8") as handle:
                    handle.writelines(self._line(r) + "\n" for r in self.records)
            else:
                with open(self.path, "a", encoding="utf-8") as handle:
                    handle.write(self._line(record) + "\n")
        except OSError:
            pass


class Listening:
    """Counts how long the song playing now was really heard (once a second), and logs a play once it counts."""

    def __init__(self, app):
        self.app = app
        self.track = None
        self.heard = 0
        GLib.timeout_add_seconds(1, self._tick)

    def _tick(self):
        player = self.app.player
        track = player.current
        if not player.playing or track is None or getattr(track, "is_radio", False):
            return True
        if track is not self.track:
            self.flush()
            self.track = track
            self.heard = 0
        self.heard += 1
        if self.heard % 4 == 0:
            self.app.social.playing(track, self.heard)
        return True

    def flush(self):
        track, heard = self.track, self.heard
        self.track, self.heard = None, 0
        if track is None:
            return
        length = track.duration if track.duration > 0 else 240.0
        if heard < min(30.0, max(10.0, length * 0.5)):
            return
        self.app.plays.add(PlayRecord(time.time(), heard, track.path, track.title or track.name, track.artist or "",
                                      track.album or "", is_hi_res(track), is_lossless(track)))
        window = getattr(self.app, "window", None)
        if window is not None and window.history and window.history[-1][0] == "home":
            window.refresh_home()


# ── What Home shows ──

def recent_tracks(app, log):
    seen, out = set(), []
    for record in reversed(log):
        if record.path in seen:
            continue
        seen.add(record.path)
        track = app.track_by_path(record.path)
        if track is not None:
            out.append(track)
        if len(out) >= 14:
            break
    if len(out) < 6:
        for track in app.youtube_recent:
            if track.path not in seen and len(out) < 14:
                seen.add(track.path)
                out.append(track)
    return out


def top_artists(log, days):
    since = time.time() - days * 86400
    counts = {}
    for record in log:
        if record.at >= since and record.artist:
            entry = counts.setdefault(record.artist.lower(), [record.artist, 0])
            entry[1] += 1
    return sorted(counts.values(), key=lambda e: -e[1])


def daily_mixes(app, log):
    tracks = app.library.tracks
    if not tracks:
        return []
    by_artist = {}
    for track in tracks:
        by_artist.setdefault((track.artist or "").lower(), []).append(track)
    top = [name for name, _count in top_artists(log, 60)[:12]]
    day = datetime.date.today().toordinal()
    mixes = []
    for index, artist in enumerate(top):
        if len(mixes) >= 3:
            break
        own = by_artist.get(artist.lower())
        if not own:
            continue
        rng = random.Random(day * 31 + index)
        others = [t_ for name in top if name != artist for t_ in by_artist.get(name.lower(), [])]
        rng.shuffle(others)
        mine = list(own)
        rng.shuffle(mine)
        mix = mine[:12] + others[:14]
        rng.shuffle(mix)
        mix = list({t_.path: t_ for t_ in mix}.values())
        if len(mix) >= 5:
            mixes.append((artist, mix))
    return mixes


def rediscover(app, log):
    recent = time.time() - 30 * 86400
    lately = {r.album.lower() for r in log if r.at >= recent}
    before = {r.album.lower() for r in log if r.at < recent}
    albums = [a for a in app.library.albums if a.title and a.title.lower() not in lately]
    rng = random.Random(datetime.date.today().toordinal())
    first = [a for a in albums if a.title.lower() in before]
    rng.shuffle(first)
    rest = list(albums)
    rng.shuffle(rest)
    out, seen = [], set()
    for album in first + rest:
        if id(album) not in seen:
            seen.add(id(album))
            out.append(album)
        if len(out) >= 12:
            break
    return out


class Recap:
    def __init__(self, app, year):
        today = datetime.date.today()
        start = today.replace(month=1, day=1) if year else today.replace(day=1)
        since = time.mktime(start.timetuple())
        log = [r for r in app.plays.all() if r.at >= since]
        self.year = year
        self.label = str(start.year) if year else start.strftime("%B %Y")
        self.minutes = sum(r.seconds for r in log) // 60
        self.plays = len(log)
        artists = top_artists(log, 10000)
        self.artists = len(artists)
        self.top_artists = artists[:5]
        songs = {}
        for record in log:
            entry = songs.setdefault(record.path, [record, 0])
            entry[0] = record
            entry[1] += 1
        self.top_songs = sorted(songs.values(), key=lambda e: -e[1])[:5]
        self.lossless = (sum(1 for r in log if r.lossless) * 100 // len(log)) if log else 0
        parts = {}
        for record in log:
            hour = time.localtime(record.at).tm_hour
            part = "morning" if 5 <= hour < 12 else "afternoon" if hour < 17 else "evening" if 17 <= hour < 22 else "night"
            parts[part] = parts.get(part, 0) + 1
        self.vibe = max(parts, key=parts.get) if parts else "evening"
        self.cover_track = None
        if self.top_artists:
            name = self.top_artists[0][0].lower()
            self.cover_track = next((t_ for t_ in app.library.tracks if (t_.artist or "").lower() == name), None)
            if self.cover_track is None:
                record = next((r for r in reversed(log) if r.artist.lower() == name), None)
                self.cover_track = app.track_by_path(record.path) if record else None


# ── Pictures (Recap, the song playing) ──

def _cover_pixbuf(app, track, size):
    if track is None:
        return None
    try:
        path = app.covers.art_file(track)
        if path:
            return GdkPixbuf.Pixbuf.new_from_file_at_scale(path, size, size, False)
    except Exception:
        pass
    return None


def _rounded(context, x, y, w, h, r):
    context.new_sub_path()
    context.arc(x + w - r, y + r, r, -math.pi / 2, 0)
    context.arc(x + w - r, y + h - r, r, 0, math.pi / 2)
    context.arc(x + r, y + h - r, r, math.pi / 2, math.pi)
    context.arc(x + r, y + r, r, math.pi, 1.5 * math.pi)
    context.close_path()


def _rgb(value):
    return ((value >> 16) & 255) / 255.0, ((value >> 8) & 255) / 255.0, (value & 255) / 255.0


def _text(context, text, x, y, size, color, width, bold=False, center=False):
    import cairo
    context.select_font_face("Sans", cairo.FONT_SLANT_NORMAL, cairo.FONT_WEIGHT_BOLD if bold else cairo.FONT_WEIGHT_NORMAL)
    context.set_font_size(size)
    context.set_source_rgb(*_rgb(color))
    while text and context.text_extents(text).x_advance > width:
        text = text[:-2] + "…" if len(text) > 2 else ""
    if center:
        x -= context.text_extents(text).x_advance / 2
    context.move_to(x, y)
    context.show_text(text)


def _background(context, w, h):
    import cairo
    gradient = cairo.LinearGradient(0, 0, w * 0.4, h)
    gradient.add_color_stop_rgb(0, *_rgb(0x2A2440))
    gradient.add_color_stop_rgb(1, *_rgb(0x0F0E17))
    context.set_source(gradient)
    context.paint()


def _picture(context, pixbuf, x, y, size, radius):
    _rounded(context, x, y, size, size, radius)
    if pixbuf is None:
        context.set_source_rgb(*_rgb(0x2A2638))
        context.fill()
        return
    context.save()
    context.clip()
    scaled = pixbuf.scale_simple(int(size), int(size), GdkPixbuf.InterpType.BILINEAR)
    Gdk.cairo_set_source_pixbuf(context, scaled, x, y)
    context.paint()
    context.restore()


def draw_song(app, track):
    import cairo
    size = 1080
    surface = cairo.ImageSurface(cairo.FORMAT_ARGB32, size, size)
    context = cairo.Context(surface)
    _background(context, size, size)
    _picture(context, _cover_pixbuf(app, track, 600), 240, 120, 600, 36)
    _text(context, track.title or track.name, 540, 820, 58, 0xF2F2F4, 940, True, True)
    _text(context, artist_label(track.artist), 540, 885, 40, 0xD4CCF5, 940, False, True)
    quality = quality_badge(track)
    bottom = t("fyListening") + ("   ·   " + quality.title() + " · " + track.format_line() if quality else "")
    _text(context, bottom, 540, 1000, 30, 0xAFA2EC, 980, True, True)
    return surface


def draw_recap(app, recap):
    import cairo
    w, h = 1080, 1920
    surface = cairo.ImageSurface(cairo.FORMAT_ARGB32, w, h)
    context = cairo.Context(surface)
    _background(context, w, h)
    left, width = 96, w - 192
    _text(context, "GRAXIFY RECAP", left, 190, 36, 0xAFA2EC, width, True)
    _text(context, recap.label, left, 280, 84, 0xF2F2F4, width, True)
    _picture(context, _cover_pixbuf(app, recap.cover_track, 360), left, 360, 360, 180)
    _text(context, t("fyTopArtist"), left + 410, 500, 32, 0xA29EB6, width - 410, True)
    _text(context, recap.top_artists[0][0] if recap.top_artists else "", left + 410, 580, 62, 0xF2F2F4, width - 410, True)
    stats = (("{:,}".format(recap.minutes), t("fyMinutes")), (str(recap.plays), t("fyPlays")),
             (str(recap.artists), t("fyArtists")), ("%d%%" % recap.lossless, "lossless"))
    for i, (value, name) in enumerate(stats):
        x = left + i * (width / 4)
        _text(context, value, x, 880, 60, 0xF2F2F4, width / 4 - 10, True)
        _text(context, name, x, 930, 30, 0xA29EB6, width / 4 - 10)
    _text(context, t("fyTopSongs"), left, 1070, 32, 0xA29EB6, width, True)
    for i, (record, _count) in enumerate(recap.top_songs):
        y = 1160 + i * 120
        _text(context, str(i + 1), left, y, 48, 0xAFA2EC if i == 0 else 0x85838E, 60, True)
        _text(context, record.title, left + 80, y, 46, 0xEEEDF4, width - 80, True)
        _text(context, record.artist, left + 80, y + 48, 34, 0x8F8B9E, width - 80)
    _text(context, tf("fyVibe", t("fyVibe_" + recap.vibe)), left, 1800, 40, 0xD4CCF5, width, True)
    return surface


def pictures_folder():
    folder = GLib.get_user_special_dir(GLib.UserDirectory.DIRECTORY_PICTURES) or os.path.expanduser("~/Pictures")
    return os.path.join(folder, "Graxify")


def keep_picture(surface, name):
    """Saved to Pictures/Graxify and copied, ready to paste anywhere. Returns the file."""
    folder = pictures_folder()
    os.makedirs(folder, exist_ok=True)
    path = os.path.join(folder, name)
    surface.write_to_png(path)
    pixbuf = Gdk.pixbuf_get_from_surface(surface, 0, 0, surface.get_width(), surface.get_height())
    Gtk.Clipboard.get(Gdk.SELECTION_CLIPBOARD).set_image(pixbuf)
    return path


# ── The pages ──

class HomePage:
    """Mixed into the main window."""

    def init_home(self):
        self.app.social.on_change = self._social_changed

    def _social_changed(self, what):
        if isinstance(what, tuple) and what[0] == "error":
            self.toast(self._account_error(what[1]))
            return
        if what == "collabs":
            self.refresh_playlists()
            if self.history and isinstance(self.history[-1][0], tuple) and self.history[-1][0][0] == "playlist":
                self._rebuild_top()
        if self.history and self.history[-1][0] == "home":
            self._rebuild_top()

    def refresh_home(self):
        if self.history and self.history[-1][0] == "home":
            self._rebuild_top()

    def _home_page(self):
        app = self.app
        log = app.plays.all()
        app.social.load_activity()
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=4)
        box.get_style_context().add_class("gx-home")
        hour = time.localtime().tm_hour
        greeting = "fyMorning" if 5 <= hour < 12 else "fyAfternoon" if hour < 15 else "fyEvening" if 15 <= hour < 19 else "fyNight"
        if hour < 5:
            greeting = "fyNight"
        box.pack_start(label(t(greeting), "gx-root-title"), False, False, 0)
        box.pack_start(label(time.strftime("%A, %d %B"), "gx-muted"), False, False, 0)
        if not app.library.tracks and not log and not app.youtube_recent:
            box.pack_start(label(t("fyWelcomeText"), "gx-muted", wrap=True), False, False, 16)
            box.pack_start(text_button(t("addFolder"), self.choose_folder, "gx-accent-button", "folder-new-symbolic"), False, False, 0)
            return self._scrolling(box)
        box.pack_start(self._quick_tiles(), False, False, 12)
        friends = app.social.friends_now
        if friends:
            self._shelf(box, t("soFriends"), [self._friend_card(f) for f in friends])
        recent = recent_tracks(app, log)
        if recent:
            self._shelf(box, t("fyRecent"), [self._card(track, track.title or track.name, artist_label(track.artist),
                                                        lambda i=i: self.play_tracks(recent, i)) for i, track in enumerate(recent)])
        mixes = daily_mixes(app, log)
        if mixes:
            self._shelf(box, t("fyMixes"), [self._card(next((t_ for t_ in songs if not youtube.is_kept(t_)), songs[0]),
                                                       tf("fyMixName", i + 1), tf("fyMixWith", artist),
                                                       lambda songs=songs: self.play_tracks(songs, 0))
                                            for i, (artist, songs) in enumerate(mixes)])
        recap = Recap(app, False)
        if recap.plays:
            banner = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=14)
            banner.get_style_context().add_class("gx-card")
            banner.pack_start(cover_image(self, recap.cover_track, 64, 32), False, False, 0)
            words = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=2)
            words.set_valign(Gtk.Align.CENTER)
            words.pack_start(label(tf("fyRecapBanner", recap.label), "gx-section-title"), False, False, 0)
            words.pack_start(label(tf("fyRecapLine", recap.minutes, recap.top_artists[0][0] if recap.top_artists else ""), "gx-muted"),
                             False, False, 0)
            banner.pack_start(words, True, True, 0)
            banner.pack_start(text_button(t("fyRecapOpen"), self.open_recap, "gx-accent-button"), False, False, 0)
            box.pack_start(banner, False, False, 16)
        artists = []
        for name, _count in top_artists(log, 90):
            artist = app.library.artist(name) or next((a for a in app.library.artists if a.name.lower() == name.lower()), None)
            if artist is not None:
                artists.append(artist)
            if len(artists) >= 12:
                break
        if artists:
            self._shelf(box, t("fyTopArtists"), [self._card(a.albums[0].cover_track if a.albums else None, a.name,
                                                            tf("songCount", len(a.tracks)), lambda a=a: self.open_artist(a), round_=True)
                                                 for a in artists])
        albums = rediscover(app, log)
        if albums:
            self._shelf(box, t("fyRediscover"), [self._card(a.cover_track, a.title, artist_label(a.artist), lambda a=a: self.open_album(a))
                                                 for a in albums])
        return self._scrolling(box)

    def _scrolling(self, box):
        box.set_margin_start(28)
        box.set_margin_end(28)
        box.set_margin_top(20)
        box.set_margin_bottom(24)
        scroller = Gtk.ScrolledWindow()
        scroller.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        scroller.add(box)
        return scroller

    def _quick_tiles(self):
        grid = Gtk.FlowBox()
        grid.set_selection_mode(Gtk.SelectionMode.NONE)
        grid.set_max_children_per_line(3)
        grid.set_min_children_per_line(2)
        grid.set_column_spacing(8)
        grid.set_row_spacing(8)
        grid.set_homogeneous(True)
        tiles = [(None, t("favorites"), lambda: self.show_root("favorites")), (None, t("fyRecap"), self.open_recap)]
        for playlist in self.settings.playlists[:4]:
            first = next((self.app.track_by_path(p) for p in playlist["paths"] if self.app.track_by_path(p) is not None), None)
            tiles.append((first, playlist["name"], lambda pid=playlist["id"]: self.open_playlist(pid)))
        for track, title, open_ in tiles:
            button = Gtk.Button()
            button.set_relief(Gtk.ReliefStyle.NONE)
            button.get_style_context().add_class("gx-tile")
            row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=12)
            row.pack_start(cover_image(self, track, 52, 6), False, False, 0)
            row.pack_start(label(title, "gx-tile-title"), True, True, 0)
            button.add(row)
            button.connect("clicked", lambda *_a, o=open_: o())
            grid.add(button)
        return grid

    def _shelf(self, box, title, cards):
        box.pack_start(label(title, "gx-section-title"), False, False, 10)
        row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=12)
        for card in cards:
            row.pack_start(card, False, False, 0)
        scroller = Gtk.ScrolledWindow()
        scroller.set_policy(Gtk.PolicyType.AUTOMATIC, Gtk.PolicyType.NEVER)
        scroller.add(row)
        scroller.set_size_request(-1, 222)
        box.pack_start(scroller, False, False, 0)

    def _card(self, track, title, subtitle, open_, round_=False, badge=None):
        button = Gtk.Button()
        button.set_relief(Gtk.ReliefStyle.NONE)
        button.get_style_context().add_class("gx-shelf-card")
        column = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=4)
        art = Gtk.Overlay()
        art.add(cover_image(self, track, 150, 75 if round_ else 8))
        if badge is not None:
            badge.set_halign(Gtk.Align.START)
            badge.set_valign(Gtk.Align.START)
            badge.set_margin_start(8)
            badge.set_margin_top(8)
            art.add_overlay(badge)
        column.pack_start(art, False, False, 0)
        name = label(title, "gx-card-title", xalign=0.5 if round_ else 0.0)
        name.set_max_width_chars(16)
        column.pack_start(name, False, False, 0)
        line = label(subtitle, "gx-muted gx-small", xalign=0.5 if round_ else 0.0)
        line.set_max_width_chars(18)
        column.pack_start(line, False, False, 0)
        button.add(column)
        button.set_tooltip_text(title + ("\n" + subtitle if subtitle else ""))
        button.connect("clicked", lambda *_: open_())
        return button

    def _friend_card(self, friend):
        from . import account
        song = friend.get("song") or {}
        handle, name = friend.get("handle", ""), friend.get("name") or "@" + friend.get("handle", "")
        track = account.resolve_song(self.app, song)
        minutes = max(1, int((time.time() * 1000 - (friend.get("at") or 0)) / 60000))
        when = t("soNow") if friend.get("live") else tf("soMinutes", minutes) if minutes < 60 else tf("soHours", minutes // 60)
        face = self.avatar(handle, name, friend.get("photo"), 36)
        return self._card(track, song.get("title", ""), name + " · " + when,
                          lambda: self.app.social.play(song, lambda tracks: self.play_tracks(tracks, 0), self.toast), badge=face)

    # ── Recap ──

    def open_recap(self):
        self.recap_year = getattr(self, "recap_year", False)
        self._push("recap", self._recap_page)

    def _recap_page(self):
        recap = Recap(self.app, getattr(self, "recap_year", False))
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=10)
        row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        row.pack_start(label(t("fyRecap"), "gx-root-title"), False, False, 0)
        row.pack_start(Gtk.Box(), True, True, 0)
        for year, key in ((False, "fyThisMonth"), (True, "fyThisYear")):
            button = text_button(t(key), lambda y=year: self._recap_choose(y), "gx-accent-button" if recap.year == year else None)
            row.pack_start(button, False, False, 0)
        box.pack_start(row, False, False, 0)
        if not recap.plays:
            box.pack_start(label(t("fyRecapEmpty"), "gx-muted", wrap=True), False, False, 20)
            return self._scrolling(box)
        surface = draw_recap(self.app, recap)
        pixbuf = Gdk.pixbuf_get_from_surface(surface, 0, 0, 1080, 1920).scale_simple(360, 640, GdkPixbuf.InterpType.BILINEAR)
        picture = Gtk.Image.new_from_pixbuf(pixbuf)
        picture.set_halign(Gtk.Align.CENTER)
        box.pack_start(picture, False, False, 10)
        save = text_button(t("fySavePicture"), lambda: self._keep(surface, "recap-%s.png" % recap.label.replace(" ", "-").lower()),
                           "gx-accent-button", "document-save-symbolic")
        save.set_halign(Gtk.Align.CENTER)
        box.pack_start(save, False, False, 0)
        return self._scrolling(box)

    def _recap_choose(self, year):
        self.recap_year = year
        self._rebuild_top()

    def _keep(self, surface, name):
        try:
            path = keep_picture(surface, name)
            self.toast(tf("fyPictureSaved", os.path.dirname(path)))
        except Exception as error:
            self.toast(tf("fyPictureFailed", str(error)))

    def share_now_playing(self):
        track = self.player.current
        if track is None:
            self.toast(t("fyNothingToShare"))
            return
        self._keep(draw_song(self.app, track), "now-playing.png")
