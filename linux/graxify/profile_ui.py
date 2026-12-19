"""Profiles in the Linux version: a photo, followers and following (which can be hidden), playlists shown on the
profile, someone else's profile and playlists, and the library backup that comes back after signing in."""

import base64
import math
import time

from gi.repository import Gdk, GdkPixbuf, GLib, Gtk

from . import account, imports, youtube
from .covers import pixbuf_from_bytes, rounded, square
from .texts import t, tf
from .views import label, text_button

PHOTO_SIZE = 320


def _initial_circle(name, size):
    """A round tile with the first letter of the name, shown when there is no photo."""
    import cairo
    surface = cairo.ImageSurface(cairo.FORMAT_ARGB32, size, size)
    context = cairo.Context(surface)
    context.arc(size / 2.0, size / 2.0, size / 2.0, 0, 2 * math.pi)
    context.set_source_rgb(0x2A / 255.0, 0x33 / 255.0, 0x3A / 255.0)
    context.fill()
    letter = (name.strip()[:1] or "?").upper()
    context.set_source_rgb(0xE8 / 255.0, 0xEC / 255.0, 0xEF / 255.0)
    context.select_font_face("Sans", cairo.FONT_SLANT_NORMAL, cairo.FONT_WEIGHT_BOLD)
    context.set_font_size(size * 0.42)
    extents = context.text_extents(letter)
    context.move_to((size - extents.width) / 2 - extents.x_bearing, (size - extents.height) / 2 - extents.y_bearing)
    context.show_text(letter)
    return Gdk.pixbuf_get_from_surface(surface, 0, 0, size, size)


def _clickable(widget, callback):
    box = Gtk.EventBox()
    box.add(widget)
    box.set_visible_window(False)
    box.connect("button-release-event", lambda _w, event: callback() if event.button == 1 else None)
    box.connect("realize", lambda w: w.get_window().set_cursor(Gdk.Cursor.new_from_name(w.get_display(), "pointer")))
    return box


def _link(text, callback):
    button = Gtk.Button(label=text)
    button.set_relief(Gtk.ReliefStyle.NONE)
    button.get_style_context().add_class("gx-muted")
    button.connect("clicked", lambda *_: callback())
    button.set_halign(Gtk.Align.START)
    return button


class ProfilePage:
    """Mixed into the main window, next to FriendsPage."""

    def init_profile(self):
        self.account_me = None       # GET /me: photo, counts, showFollows, backedUp, playlists
        self.account_views = []      # someone's profile, a follower list or a playlist: [{"kind", "handle", "data"}]
        self.photos = {}             # (handle, version) → photo bytes

    # ── Photos ──

    def avatar(self, handle, name, photo, size):
        image = Gtk.Image.new_from_pixbuf(_initial_circle(name or handle, size))
        if not photo:
            return image
        key = (handle, photo)

        def show(data):
            if data:
                self.photos[key] = data
                pixbuf = pixbuf_from_bytes(data, size)
                if pixbuf is not None:
                    image.set_from_pixbuf(rounded(square(pixbuf, size), size))
        if key in self.photos:
            show(self.photos[key])
        else:
            self.app.in_background(lambda: account.fetch_photo(handle, photo), show, lambda _e: None)
        return image

    def choose_photo(self):
        chooser = Gtk.FileChooserNative.new(t("prPhoto"), self, Gtk.FileChooserAction.OPEN, t("open"), t("cancel"))
        pictures = Gtk.FileFilter()
        pictures.set_name(t("prPhotoFilter"))
        for pattern in ("*.jpg", "*.jpeg", "*.png", "*.webp", "*.gif", "*.bmp"):
            pictures.add_pattern(pattern)
            pictures.add_pattern(pattern.upper())
        chooser.add_filter(pictures)
        if chooser.run() == Gtk.ResponseType.ACCEPT:
            self.upload_photo(chooser.get_filename())

    @staticmethod
    def photo_data(path):
        """The picture cut to a centred square, 320 × 320, as JPEG: small enough for the account."""
        try:
            pixbuf = GdkPixbuf.Pixbuf.new_from_file(path)
        except GLib.Error:
            return None
        pixbuf = square(pixbuf.apply_embedded_orientation() or pixbuf, PHOTO_SIZE)
        if pixbuf.get_has_alpha():
            pixbuf = pixbuf.composite_color_simple(PHOTO_SIZE, PHOTO_SIZE, GdkPixbuf.InterpType.BILINEAR, 255, 1, 0x202428, 0x202428)
        ok, data = pixbuf.save_to_bufferv("jpeg", ["quality"], ["85"])
        return bytes(data) if ok else None

    def upload_photo(self, path):
        data = self.photo_data(path)
        if data is None:
            self.toast(t("prPhotoBad"))
            return

        def done(reply):
            if self.account_me is not None:
                self.account_me["photo"] = reply.get("photo")
            self.photos[(self.app.account.handle, reply.get("photo"))] = data
            self._friends_refresh()
            self.toast(t("prPhotoSaved"))
        self._account_call("PUT", "/me/photo", {"data": base64.b64encode(data).decode("ascii")}, done)

    def remove_photo(self):
        def done(_reply):
            if self.account_me is not None:
                self.account_me["photo"] = None
            self._friends_refresh()
        self._account_call("DELETE", "/me/photo", None, done)

    # ── My profile ──

    def load_me(self):
        def done(reply):
            self.account_me = reply
            if reply.get("backedUp"):
                self.app.backup.updated = reply["backedUp"]
            self._friends_refresh()
        self._account_call("GET", "/me", None, done, lambda _e: None)

    def set_show_follows(self, on):
        if self.account_me is not None:
            self.account_me["showFollows"] = on
        self._account_call("PATCH", "/me", {"showFollows": on}, lambda _r: self._friends_refresh())

    def set_playlist_shown(self, playlist_id, on):
        playlist = self.settings.playlist(playlist_id)
        if playlist is None:
            return
        playlist["public"] = on
        self.settings.save_soon()
        # The profile shows what was backed up, so the change is sent now.
        self.app.backup.send(True, lambda _r: self.load_me(), lambda error: self.toast(self._account_error(error)))

    def backup_now(self):
        def done(_reply):
            self.toast(t("prBackupDone"))
            self._friends_refresh()
        self.app.backup.send(True, done, lambda error: self.toast(self._account_error(error)))

    def restore_library(self):
        def done(result):
            if result is None:
                return
            self.refresh_playlists()
            self._friends_refresh()
            self.toast(tf("prRestored", result[0], result[1]))
        self.app.backup.restore(done)

    # ── Other people ──

    def open_profile(self, handle):
        self._open_view("profile", handle, "/users/" + account.quote(handle))

    def open_follow_list(self, handle, which):
        self._open_view(which, handle, "/users/%s/%s" % (account.quote(handle), which))

    def open_shared_playlist(self, handle, playlist_id):
        self._open_view("playlist", handle, "/users/%s/playlists/%s" % (account.quote(handle), account.quote(playlist_id)))

    def _open_view(self, kind, handle, path):
        view = {"kind": kind, "handle": handle, "data": None}
        self.account_views.append(view)
        self._friends_refresh()

        def done(reply):
            view["data"] = reply
            self._friends_refresh()

        def failed(error):
            if view in self.account_views:
                self.account_views.remove(view)
            self.toast(self._account_error(error))
            self._friends_refresh()
        self._account_call("GET", path, None, done, failed)

    def close_account_view(self):
        if self.account_views:
            self.account_views.pop()
        self._friends_refresh()

    def follow_from_view(self, handle, on):
        def done(reply):
            for view in self.account_views:
                if view["kind"] == "profile" and view["handle"] == handle:
                    view["data"] = reply
                elif view["kind"] in ("followers", "following") and view["data"]:
                    for user in view["data"].get("users") or []:
                        if user.get("handle") == handle:
                            user["following"] = on
            self.friends = None
            self._friends_refresh()
        self._account_call("POST" if on else "DELETE", "/follow/" + account.quote(handle), None, done)

    def save_shared_playlist(self, data):
        if self.importing:
            self.toast(t("importBusy"))
            return
        name = data.get("name") or "Playlist"
        wanted = [account.wanted_from(self.app, song) for song in data.get("songs") or []]
        if not wanted:
            self.toast(t("importNothing"))
            return
        self.importing = True
        self.toast(tf("importProgress", name, 0, len(wanted)))
        library_tracks = list(self.app.library.tracks)

        def made(results):
            self.importing = False
            paths = []
            for track in results:
                if track is None:
                    continue
                if youtube.is_kept(track):
                    track = self.app.remember_youtube(track)
                if track.path not in paths:
                    paths.append(track.path)
            if not paths:
                self.toast(t("importNothing"))
                return
            playlist = self.settings.create_playlist(self.app.backup._unique(name), paths)
            self.refresh_playlists()
            self.toast(tf("prSaved", playlist["name"]))
        self.app.in_background(lambda: imports.match(wanted, library_tracks), made, self._import_failed)

    # ── Widgets ──

    def _counts_row(self, handle, followers, following, open_lists=True):
        row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=0)
        if followers is None:
            row.pack_start(label(t("prFollowersHidden"), "gx-muted gx-small"), False, False, 0)
            return row
        texts = (tf("prFollowers", followers), tf("prFollowing", following))
        if open_lists:
            row.pack_start(_link(texts[0], lambda: self.open_follow_list(handle, "followers")), False, False, 0)
            row.pack_start(label("·", "gx-muted"), False, False, 0)
            row.pack_start(_link(texts[1], lambda: self.open_follow_list(handle, "following")), False, False, 0)
        else:
            row.pack_start(label(texts[0] + " · " + texts[1], "gx-muted gx-small"), False, False, 0)
        return row

    def _switch_row(self, text, on, changed):
        row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        words = label(text, "gx-small", wrap=True)
        self._narrow(words, 26)
        row.pack_start(words, True, True, 0)
        switch = Gtk.Switch()
        switch.set_active(on)
        switch.set_valign(Gtk.Align.CENTER)
        switch.connect("notify::active", lambda widget, _p: changed(widget.get_active()))
        row.pack_start(switch, False, False, 0)
        return row

    def _my_profile_top(self):
        """Photo, name, counts and the switch that hides them: at the top of the profile column."""
        session, me = self.app.account, self.account_me or {}
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=6)
        top = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=12)
        top.pack_start(self.avatar(session.handle, session.name, me.get("photo"), 72), False, False, 0)
        names = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=2)
        names.set_valign(Gtk.Align.CENTER)
        names.pack_start(label(session.name or session.handle, "gx-root-title"), False, False, 0)
        names.pack_start(label("@" + session.handle, "gx-muted gx-small"), False, False, 0)
        top.pack_start(names, True, True, 0)
        box.pack_start(top, False, False, 0)
        photos = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=6)
        photos.pack_start(text_button(t("prPhoto"), self.choose_photo), False, False, 0)
        if me.get("photo"):
            photos.pack_start(text_button(t("prPhotoRemove"), self.remove_photo), False, False, 0)
        box.pack_start(photos, False, False, 0)
        if self.account_me is not None:
            box.pack_start(self._counts_row(session.handle, me.get("followers", 0), me.get("followingCount", 0)), False, False, 0)
            box.pack_start(self._switch_row(t("prShowFollows"), bool(me.get("showFollows", True)), self.set_show_follows), False, False, 0)
            box.pack_start(self._switch_row(t("soShareActivity"), bool(me.get("showActivity", True)), self.set_show_activity), False, False, 0)
            box.pack_start(self._narrow(label(t("soShareActivityInfo"), "gx-muted gx-small", wrap=True)), False, False, 0)
            self._top_artists(box, me.get("stats"))
        return box

    def set_show_activity(self, on):
        if self.account_me is not None:
            self.account_me["showActivity"] = on
        self.app.social.set_show_activity(on, self.load_me)

    def _top_artists(self, box, stats):
        """Top artists of the month on a profile."""
        artists = (stats or {}).get("topArtists") or []
        if not artists:
            return
        box.pack_start(label(t("soTopMonth"), "gx-sidebar-heading"), False, False, 8)
        if stats.get("minutes"):
            box.pack_start(label(tf("soMonthMinutes", "{:,}".format(int(stats["minutes"]))), "gx-muted gx-small"), False, False, 0)
        for number, artist in enumerate(artists[:5], 1):
            row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=10)
            row.pack_start(label(str(number), "gx-accent-text" if number == 1 else "gx-muted"), False, False, 0)
            row.pack_start(label(artist.get("name", "")), True, True, 0)
            row.pack_start(label(tf("soPlays", int(artist.get("plays") or 0)), "gx-muted gx-small"), False, False, 0)
            box.pack_start(row, False, False, 2)

    def _my_profile_library(self):
        """Which playlists show on the profile, and the backup."""
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=6)
        if self.settings.playlists:
            box.pack_start(label(t("prShownPlaylists"), "gx-sidebar-heading"), False, False, 8)
            box.pack_start(self._narrow(label(t("prShownInfo"), "gx-muted gx-small", wrap=True)), False, False, 0)
            for playlist in self.settings.playlists:
                if str(playlist["id"]).startswith("collab:"):
                    continue
                pid = playlist["id"]
                box.pack_start(self._switch_row(playlist["name"], bool(playlist.get("public")),
                                                lambda on, pid=pid: self.set_playlist_shown(pid, on)), False, False, 0)
        box.pack_start(label(t("prBackup"), "gx-sidebar-heading"), False, False, 8)
        box.pack_start(self._narrow(label(t("prBackupInfo"), "gx-muted gx-small", wrap=True)), False, False, 0)
        updated = self.app.backup.updated or (self.account_me or {}).get("backedUp")
        when = tf("prBackedUp", time.strftime("%d %b %Y %H:%M", time.localtime(updated / 1000.0))) if updated else t("prNotBackedUp")
        box.pack_start(label(when, "gx-small"), False, False, 0)
        now = text_button(t("prBackupNow"), self.backup_now)
        now.set_halign(Gtk.Align.START)
        box.pack_start(now, False, False, 0)
        return box

    def _account_view_page(self):
        """Someone's profile, a follower list or a shown playlist, with Back."""
        view = self.account_views[-1]
        data, handle = view["data"], view["handle"]
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=8)
        box.set_margin_start(24)
        box.set_margin_end(24)
        back = text_button(t("prBack"), self.close_account_view, None, "go-previous-symbolic")
        back.set_halign(Gtk.Align.START)
        box.pack_start(back, False, False, 0)
        if data is None:
            spinner = Gtk.Spinner()
            spinner.start()
            box.pack_start(spinner, False, False, 24)
            return box
        content = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=6)
        if view["kind"] == "profile":
            self._other_profile(content, data)
        elif view["kind"] == "playlist":
            self._shared_playlist(content, data, handle)
        else:
            heading = tf("prFollowersOf" if view["kind"] == "followers" else "prFollowingOf", handle)
            content.pack_start(label(heading, "gx-sidebar-heading"), False, False, 4)
            users = data.get("users") or []
            if not users:
                content.pack_start(label(t("accNoneYet"), "gx-muted"), False, False, 0)
            for user in users:
                content.pack_start(self._person_row(user, True if user.get("following") else None,
                                                    self_row=bool(user.get("self")), in_view=True), False, False, 0)
        scroller = Gtk.ScrolledWindow()
        scroller.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        scroller.add(content)
        box.pack_start(scroller, True, True, 0)
        return box

    def _other_profile(self, box, data):
        handle = data.get("handle", "")
        top = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=16)
        top.pack_start(self.avatar(handle, data.get("name", ""), data.get("photo"), 112), False, False, 0)
        names = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=4)
        names.set_valign(Gtk.Align.CENTER)
        title = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        title.pack_start(label(data.get("name") or handle, "gx-root-title"), False, False, 0)
        if data.get("mutual"):
            title.pack_start(label(t("accMutual"), "gx-tag"), False, False, 0)
        names.pack_start(title, False, False, 0)
        names.pack_start(label("@" + handle, "gx-muted"), False, False, 0)
        names.pack_start(self._counts_row(handle, data.get("followers"), data.get("followingCount")), False, False, 0)
        buttons = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        if not data.get("self"):
            if data.get("following"):
                buttons.pack_start(text_button(t("accUnfollow"), lambda: self.follow_from_view(handle, False)), False, False, 0)
            else:
                buttons.pack_start(text_button(t("accFollowBack") if data.get("followsYou") else t("accFollow"),
                                               lambda: self.follow_from_view(handle, True), "gx-accent-button"), False, False, 0)
            if data.get("mutual"):
                buttons.pack_start(text_button(t("accBlend"), lambda: self.make_blend(handle)), False, False, 0)
        names.pack_start(buttons, False, False, 4)
        top.pack_start(names, True, True, 0)
        box.pack_start(top, False, False, 8)
        self._top_artists(box, data.get("stats"))
        box.pack_start(label(t("prPlaylists"), "gx-sidebar-heading"), False, False, 8)
        playlists = data.get("playlists") or []
        if not playlists:
            box.pack_start(label(t("prNoPlaylists"), "gx-muted"), False, False, 0)
        for playlist in playlists:
            row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=10)
            row.get_style_context().add_class("gx-card")
            names = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=0)
            names.pack_start(label(playlist.get("name", "")), False, False, 0)
            names.pack_start(label(tf("prSongs", playlist.get("count", 0)), "gx-muted gx-small"), False, False, 0)
            row.pack_start(names, True, True, 0)
            pid = playlist.get("id", "")
            box.pack_start(_clickable(row, lambda pid=pid: self.open_shared_playlist(handle, pid)), False, False, 0)

    def _shared_playlist(self, box, data, handle):
        box.pack_start(label(tf("prBy", handle), "gx-sidebar-heading"), False, False, 4)
        box.pack_start(label(data.get("name", ""), "gx-root-title"), False, False, 0)
        songs = data.get("songs") or []
        box.pack_start(label(tf("prSongs", len(songs)), "gx-muted"), False, False, 0)
        save = text_button(t("prSave"), lambda: self.save_shared_playlist(data), "gx-accent-button", "list-add-symbolic")
        save.set_halign(Gtk.Align.START)
        box.pack_start(save, False, False, 6)
        for number, song in enumerate(songs, 1):
            row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=10)
            row.pack_start(label("%d" % number, "gx-muted gx-small"), False, False, 0)
            words = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=0)
            words.pack_start(label(song.get("title", "")), False, False, 0)
            words.pack_start(label(song.get("artist", ""), "gx-muted gx-small"), False, False, 0)
            row.pack_start(words, True, True, 0)
            box.pack_start(row, False, False, 2)
