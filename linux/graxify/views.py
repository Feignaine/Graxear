"""The views inside the window: cover grids, song tables and the headers of album / artist / playlist pages."""

import math

import gi

gi.require_version("Gtk", "3.0")
from gi.repository import Gdk, GdkPixbuf, GLib, Gtk, Pango  # noqa: E402

from .library import VARIOUS, format_time  # noqa: E402
from .texts import t, tf  # noqa: E402

MUTED = "#9E9CA6"
_placeholders = {}


def artist_label(name):
    if name == VARIOUS:
        return t("variousArtists")
    return name or t("unknownArtist")


def album_label(title):
    return title or t("unknownAlbum")


def esc(text):
    return GLib.markup_escape_text(text or "")


def shorten(text, limit):
    return text if len(text) <= limit else text[:limit - 1].rstrip() + "…"


def placeholder(size, radius):
    """A dark tile with a music note, shown until (or instead of) a cover."""
    key = (size, radius)
    if key in _placeholders:
        return _placeholders[key]
    import cairo
    surface = cairo.ImageSurface(cairo.FORMAT_ARGB32, size, size)
    context = cairo.Context(surface)
    r = min(radius, size / 2.0)
    context.new_sub_path()
    context.arc(size - r, r, r, -math.pi / 2, 0)
    context.arc(size - r, size - r, r, 0, math.pi / 2)
    context.arc(r, size - r, r, math.pi / 2, math.pi)
    context.arc(r, r, r, math.pi, 1.5 * math.pi)
    context.close_path()
    context.set_source_rgb(0x20 / 255.0, 0x24 / 255.0, 0x28 / 255.0)
    context.fill()
    context.set_source_rgb(0x3E / 255.0, 0x46 / 255.0, 0x4C / 255.0)
    context.select_font_face("Sans")
    context.set_font_size(size * 0.36)
    extents = context.text_extents("♫")
    context.move_to((size - extents.width) / 2 - extents.x_bearing, (size - extents.height) / 2 - extents.y_bearing)
    context.show_text("♫")
    pixbuf = Gdk.pixbuf_get_from_surface(surface, 0, 0, size, size)
    _placeholders[key] = pixbuf
    return pixbuf


def cover_image(win, track, size, radius):
    """A Gtk.Image that shows the track's cover once it has loaded."""
    image = Gtk.Image.new_from_pixbuf(placeholder(size, radius))
    if track is not None:
        def loaded(pixbuf):
            if pixbuf is not None:
                image.set_from_pixbuf(pixbuf)
        win.covers.request(track, size, loaded, radius)
    return image


def icon_button(icon, tooltip, callback, size=Gtk.IconSize.BUTTON, css=None):
    button = Gtk.Button()
    button.set_image(Gtk.Image.new_from_icon_name(icon, size))
    button.set_relief(Gtk.ReliefStyle.NONE)
    button.set_tooltip_text(tooltip)
    button.set_valign(Gtk.Align.CENTER)
    button.set_focus_on_click(False)
    if callback is not None:
        button.connect("clicked", lambda *_: callback())
    if css:
        button.get_style_context().add_class(css)
    return button


def text_button(label, callback, css=None, icon=None):
    button = Gtk.Button(label=label)
    if icon:
        button.set_image(Gtk.Image.new_from_icon_name(icon, Gtk.IconSize.BUTTON))
        button.set_always_show_image(True)
    button.connect("clicked", lambda *_: callback())
    button.set_valign(Gtk.Align.CENTER)
    if css:
        button.get_style_context().add_class(css)
    return button


def label(text, css=None, xalign=0.0, ellipsize=True, markup=False, wrap=False):
    widget = Gtk.Label()
    if markup:
        widget.set_markup(text)
    else:
        widget.set_text(text)
    widget.set_xalign(xalign)
    if ellipsize and not wrap:
        widget.set_ellipsize(Pango.EllipsizeMode.END)
    if wrap:
        widget.set_line_wrap(True)
        widget.set_line_wrap_mode(Pango.WrapMode.WORD_CHAR)
    if css:
        for name in css.split():
            widget.get_style_context().add_class(name)
    return widget


def menu_item(text, callback=None, submenu=None, sensitive=True):
    item = Gtk.MenuItem(label=text)
    if submenu is not None:
        item.set_submenu(submenu)
    elif callback is not None:
        item.connect("activate", lambda *_: callback())
    item.set_sensitive(sensitive)
    return item


def popup(win, menu, event=None, widget=None):
    menu.show_all()
    win.keep_menu(menu)
    if event is not None:
        menu.popup_at_pointer(event)
    elif widget is not None:
        menu.popup_at_widget(widget, Gdk.Gravity.SOUTH_WEST, Gdk.Gravity.NORTH_WEST, None)
    else:
        menu.popup_at_pointer(None)


# ───────────────────────────── Cover grid (albums, artists) ─────────────────────────────

class CoverGrid(Gtk.ScrolledWindow):
    """Albums or artists as a grid of covers. IconView keeps thousands of items fast."""

    def __init__(self, win, items, kind):
        super().__init__()
        self.win = win
        self.items = items
        self.kind = kind
        self.size = 168 if kind == "album" else 148
        self.radius = 8 if kind == "album" else self.size // 2
        self.store = Gtk.ListStore(GdkPixbuf.Pixbuf, str, int)
        self.view = Gtk.IconView(model=self.store)
        # Own cell renderers: fixed width and ellipsized lines keep the grid tight and even.
        picture = Gtk.CellRendererPixbuf()
        self.view.pack_start(picture, False)
        self.view.add_attribute(picture, "pixbuf", 0)
        text = Gtk.CellRendererText()
        text.set_property("ellipsize", Pango.EllipsizeMode.END)
        text.set_property("alignment", Pango.Alignment.CENTER)
        text.set_property("xalign", 0.5)
        text.set_fixed_size(self.size, -1)
        self.view.pack_start(text, False)
        self.view.add_attribute(text, "markup", 1)
        self.view.set_item_width(self.size)
        self.view.set_item_padding(6)
        self.view.set_margin(14)
        self.view.set_column_spacing(10)
        self.view.set_row_spacing(14)
        self.view.set_spacing(6)
        self.view.set_activate_on_single_click(True)
        self.view.set_selection_mode(Gtk.SelectionMode.SINGLE)
        self.view.get_style_context().add_class("gx-grid")
        self.view.connect("item-activated", self._activated)
        self.view.connect("button-press-event", self._pressed)
        self.view.connect("key-press-event", self._key)
        self.add(self.view)
        self.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        empty = placeholder(self.size, self.radius)
        for number, item in enumerate(items):
            if kind == "album":
                text = "<b>%s</b>\n<span size='small' foreground='%s'>%s</span>" % (
                    esc(shorten(album_label(item.title), 46)), MUTED, esc(shorten(artist_label(item.artist), 40)))
                track = item.cover_track
            else:
                count = len(item.albums)
                text = "<b>%s</b>\n<span size='small' foreground='%s'>%s</span>" % (
                    esc(shorten(artist_label(item.name), 40)), MUTED, esc(tf("albumCount", count)))
                track = item.albums[0].cover_track if item.albums else None
            row = self.store.append([empty, text, number])
            if track is not None:
                self._request(track, row)

    def _request(self, track, row):
        store = self.store

        def loaded(pixbuf):
            if pixbuf is not None and store.iter_is_valid(row):
                store.set_value(row, 0, pixbuf)
        self.win.covers.request(track, self.size, loaded, self.radius)

    def _item(self, path):
        return self.items[self.store[path][2]]

    def _activated(self, _view, path):
        item = self._item(path)
        if self.kind == "album":
            self.win.open_album(item)
        else:
            self.win.open_artist(item)

    def _pressed(self, view, event):
        if event.type == Gdk.EventType.BUTTON_PRESS and event.button == 3:
            path = view.get_path_at_pos(int(event.x), int(event.y))
            if path is not None:
                view.select_path(path)
                item = self._item(path)
                tracks = item.tracks
                extra = []
                if self.kind == "album" and item.artist not in ("", VARIOUS):
                    extra.append((t("goToArtist"), lambda: self.win.open_artist_named(item.artist)))
                popup(self.win, self.win.collection_menu(tracks, extra), event)
            return True
        return False

    def _key(self, view, event):
        if event.keyval == Gdk.KEY_Menu or (event.keyval == Gdk.KEY_F10 and event.state & Gdk.ModifierType.SHIFT_MASK):
            selected = view.get_selected_items()
            if selected:
                popup(self.win, self.win.collection_menu(self._item(selected[0]).tracks), None)
            return True
        return False


# ───────────────────────────── Song table ─────────────────────────────

C_INDEX, C_ICON, C_NUM, C_NUM_SORT, C_TITLE, C_ARTIST, C_ALBUM, C_YEAR, C_YEAR_TEXT, C_FORMAT, C_TIME, C_SECONDS, C_WEIGHT, C_PATH = range(14)
ALL_COLUMNS = ("num", "title", "artist", "album", "year", "format", "time")


class SongTable(Gtk.ScrolledWindow):
    """A sortable list of songs. Double-click or Enter plays; right-click opens the song menu.

    owner may provide: menu_extra(tracks) -> [(label, callback)], delete(tracks), move(tracks, offset),
    activate(tracks, index), playing_index() (for the queue, where the same song can be listed twice)."""

    def __init__(self, win, tracks, columns=ALL_COLUMNS, sortable=True, owner=None):
        super().__init__()
        self.win = win
        self.tracks = list(tracks)
        self.owner = owner
        self.sortable = sortable
        self.store = Gtk.ListStore(int, str, str, int, str, str, str, int, str, str, str, int, int, str)
        self.view = Gtk.TreeView(model=self.store)
        self.view.set_enable_search(False)
        self.view.set_rubber_banding(True)
        self.view.set_fixed_height_mode(False)
        self.view.get_selection().set_mode(Gtk.SelectionMode.MULTIPLE)
        self.view.get_style_context().add_class("gx-table")
        self.view.connect("row-activated", self._activated)
        self.view.connect("button-press-event", self._pressed)
        self.view.connect("key-press-event", self._key)

        icon = Gtk.CellRendererPixbuf()
        icon.set_padding(6, 0)
        column = Gtk.TreeViewColumn("", icon, icon_name=C_ICON)
        column.set_fixed_width(30)
        column.set_sizing(Gtk.TreeViewColumnSizing.FIXED)
        self.view.append_column(column)
        specs = {
            "num": ("#", C_NUM, C_NUM_SORT, False, 1.0, 44),
            "title": (t("colTitle"), C_TITLE, C_TITLE, True, 0.0, 220),
            "artist": (t("colArtist"), C_ARTIST, C_ARTIST, True, 0.0, 160),
            "album": (t("colAlbum"), C_ALBUM, C_ALBUM, True, 0.0, 160),
            "year": (t("colYear"), C_YEAR_TEXT, C_YEAR, False, 0.0, 60),
            "format": (t("colFormat"), C_FORMAT, C_FORMAT, False, 0.0, 70),
            "time": (t("colTime"), C_TIME, C_SECONDS, False, 1.0, 64),
        }
        for name in columns:
            title, text_column, sort_column, expand, xalign, width = specs[name]
            renderer = Gtk.CellRendererText()
            renderer.set_property("xalign", xalign)
            renderer.set_property("ellipsize", Pango.EllipsizeMode.END)
            renderer.set_padding(6, 7)
            column = Gtk.TreeViewColumn(title, renderer, text=text_column, weight=C_WEIGHT)
            column.set_resizable(True)
            column.set_expand(expand)
            column.set_min_width(width if not expand else 80)
            if not expand:
                column.set_fixed_width(width)
            if name in ("num", "year", "format", "time"):
                renderer.set_property("foreground", MUTED)
            if sortable:
                column.set_sort_column_id(sort_column)
            self.view.append_column(column)
        self.add(self.view)
        self.set_policy(Gtk.PolicyType.AUTOMATIC, Gtk.PolicyType.AUTOMATIC)
        self._handlers = [win.player.connect("track-changed", lambda *_: self.refresh_playing())]
        self.connect("destroy", self._destroyed)
        self.fill()

    def _destroyed(self, *_):
        for handler in self._handlers:
            self.win.player.disconnect(handler)
        self._handlers = []

    def set_tracks(self, tracks):
        self.tracks = list(tracks)
        self.fill()

    def fill(self):
        sort = self.store.get_sort_column_id()
        if sort[0] is not None:
            self.store.set_sort_column_id(Gtk.TREE_SORTABLE_UNSORTED_SORT_COLUMN_ID, Gtk.SortType.ASCENDING)
        self.view.set_model(None)
        self.store.clear()
        playing = self._playing_marker()
        for number, track in enumerate(self.tracks):
            current = playing(number, track)
            self.store.append([
                number,
                "media-playback-start-symbolic" if current else "",
                str(track.track) if track.track else "",
                track.disc * 1000 + track.track,
                track.name,
                artist_label(track.artist) if track.artist else "",
                track.album,
                track.year,
                str(track.year) if track.year else "",
                track.codec,
                format_time(track.duration),
                int(track.duration),
                Pango.Weight.BOLD if current else Pango.Weight.NORMAL,
                track.path,
            ])
        self.view.set_model(self.store)
        if sort[0] is not None and sort[0] >= 0:
            self.store.set_sort_column_id(sort[0], sort[1])

    def _playing_marker(self):
        player = self.win.player
        if self.owner is not None and hasattr(self.owner, "playing_index"):
            index = self.owner.playing_index()
            return lambda number, _track: number == index
        current = player.current
        path = current.path if current is not None else None
        return lambda _number, track: track.path == path

    def refresh_playing(self):
        playing = self._playing_marker()
        for row in self.store:
            current = playing(row[C_INDEX], self.tracks[row[C_INDEX]])
            icon = "media-playback-start-symbolic" if current else ""
            if row[C_ICON] != icon:
                row[C_ICON] = icon
                row[C_WEIGHT] = Pango.Weight.BOLD if current else Pango.Weight.NORMAL

    def visible(self):
        return [self.tracks[row[C_INDEX]] for row in self.store]

    def selected(self):
        model, paths = self.view.get_selection().get_selected_rows()
        return [model[p][C_INDEX] for p in paths]

    def selected_tracks(self):
        return [self.tracks[i] for i in self.selected()]

    def select_indexes(self, indexes):
        if self.view.get_model() is None:
            return
        selection = self.view.get_selection()
        selection.unselect_all()
        first = None
        for row in self.store:
            if row[C_INDEX] in indexes:
                selection.select_iter(row.iter)
                if first is None:
                    first = row.path
        if first is not None:
            self.view.scroll_to_cell(first, None, False, 0, 0)
            self.view.set_cursor(first, None, False)

    def scroll_to_playing(self):
        if self.view.get_model() is None:
            return
        for row in self.store:
            if row[C_ICON]:
                self.view.scroll_to_cell(row.path, None, True, 0.3, 0)
                break

    def _activated(self, _view, path, _column):
        index = self.store[path][C_INDEX]
        if self.owner is not None and hasattr(self.owner, "activate"):
            self.owner.activate(self.tracks, index)
            return
        visible = [row[C_INDEX] for row in self.store]
        self.win.play_tracks([self.tracks[i] for i in visible], visible.index(index))

    def _pressed(self, view, event):
        if event.type == Gdk.EventType.BUTTON_PRESS and event.button == 3:
            hit = view.get_path_at_pos(int(event.x), int(event.y))
            if hit is None:
                return True
            selection = view.get_selection()
            if not selection.path_is_selected(hit[0]):
                selection.unselect_all()
                selection.select_path(hit[0])
            self.show_menu(event)
            return True
        return False

    def show_menu(self, event=None):
        indexes = self.selected()
        if not indexes:
            return
        tracks = [self.tracks[i] for i in indexes]
        extra = []
        if self.owner is not None and hasattr(self.owner, "menu_extra"):
            extra = self.owner.menu_extra(indexes)
        popup(self.win, self.win.song_menu(tracks, extra, play=lambda: self._play_selection(indexes)), event)

    def _play_selection(self, indexes):
        if len(indexes) == 1:
            path = None
            for row in self.store:
                if row[C_INDEX] == indexes[0]:
                    path = row.path
            if path is not None:
                self._activated(self.view, path, None)
            return
        self.win.play_tracks([self.tracks[i] for i in indexes], 0)

    def _key(self, _view, event):
        state = event.state & Gtk.accelerator_get_default_mod_mask()
        key = event.keyval
        if key == Gdk.KEY_Delete and state == 0 and self.owner is not None and hasattr(self.owner, "delete"):
            indexes = self.selected()
            if indexes:
                self.owner.delete(indexes)
            return True
        if key in (Gdk.KEY_Up, Gdk.KEY_Down) and state == Gdk.ModifierType.MOD1_MASK:
            if self.owner is not None and hasattr(self.owner, "move"):
                indexes = self.selected()
                if indexes:
                    self.owner.move(indexes, -1 if key == Gdk.KEY_Up else 1)
            return True
        if key == Gdk.KEY_Menu or (key == Gdk.KEY_F10 and state == Gdk.ModifierType.SHIFT_MASK):
            self.show_menu()
            return True
        return False


# ───────────────────────────── Page header ─────────────────────────────

def page_header(win, cover_track, kicker, title, subtitle=None, on_subtitle=None, detail="", buttons=(), round_cover=False):
    """Cover, small kind label (ALBUM / ARTIST / PLAYLIST), title, a clickable subtitle, details and buttons."""
    box = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=22)
    box.get_style_context().add_class("gx-header")
    if cover_track is not False:
        box.pack_start(cover_image(win, cover_track, 176, 88 if round_cover else 10), False, False, 0)
    text = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=4)
    text.set_valign(Gtk.Align.END)
    text.pack_start(label(kicker, "gx-kicker"), False, False, 0)
    text.pack_start(label(title, "gx-page-title", wrap=True), False, False, 0)
    if subtitle:
        if on_subtitle is not None:
            link = Gtk.Button(label=subtitle)
            link.set_relief(Gtk.ReliefStyle.NONE)
            link.get_style_context().add_class("gx-link")
            link.set_halign(Gtk.Align.START)
            link.connect("clicked", lambda *_: on_subtitle())
            text.pack_start(link, False, False, 0)
        else:
            text.pack_start(label(subtitle, "gx-accent-text"), False, False, 0)
    if detail:
        text.pack_start(label(detail, "gx-muted"), False, False, 0)
    if buttons:
        row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        row.set_margin_top(10)
        for button in buttons:
            row.pack_start(button, False, False, 0)
        text.pack_start(row, False, False, 0)
    box.pack_start(text, True, True, 0)
    return box


def collection_detail(tracks, year=0):
    parts = []
    if year:
        parts.append(str(year))
    parts.append(tf("songCount", len(tracks)))
    total = sum(t_.duration for t_ in tracks)
    if total >= 60:
        minutes = int(round(total / 60.0))
        parts.append(tf("hoursMinutes", minutes // 60, minutes % 60) if minutes >= 60 else tf("minutes", minutes))
    elif total > 0:
        parts.append(format_time(total))
    codecs = sorted({t_.codec for t_ in tracks if t_.codec})
    if codecs and len(codecs) <= 2:
        parts.append(" / ".join(codecs))
    return " · ".join(parts)


def empty_state(icon, title, message, buttons=()):
    box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=10)
    box.set_valign(Gtk.Align.CENTER)
    box.set_halign(Gtk.Align.CENTER)
    image = Gtk.Image.new_from_icon_name(icon, Gtk.IconSize.DIALOG)
    image.set_pixel_size(72)
    image.get_style_context().add_class("gx-dim")
    box.pack_start(image, False, False, 0)
    box.pack_start(label(title, "gx-empty-title", xalign=0.5), False, False, 0)
    message_label = label(message, "gx-muted", xalign=0.5, wrap=True)
    message_label.set_justify(Gtk.Justification.CENTER)
    message_label.set_max_width_chars(60)
    box.pack_start(message_label, False, False, 0)
    if buttons:
        row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        row.set_halign(Gtk.Align.CENTER)
        row.set_margin_top(8)
        for button in buttons:
            row.pack_start(button, False, False, 0)
        box.pack_start(row, False, False, 0)
    return box
