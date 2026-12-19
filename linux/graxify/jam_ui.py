"""Jam in the Linux version: following the shared clock (JamSession) and the Jam page of the main window."""

import time

from gi.repository import Gdk, GLib, Gtk

from . import imports, jam, youtube
from .dialogs import confirm
from .online import describe_error
from .texts import t, tf
from .views import SongTable, label, text_button


class JamSession:
    """Being in a Jam. While active, the player's buttons, song choices and media keys act on the shared
    queue (the player calls the methods at the bottom), and only the Jam's current song is loaded."""

    def __init__(self, app):
        self.app = app
        self.code = None
        self.state = None
        self.status = ""
        self.is_host = False
        self.starting = False
        self.client = None
        self._timer = 0
        self._finished_handler = 0
        self._playing_key = None
        self._quiet_until = 0.0
        self._retry_at = 0.0
        self._ended_sent = None
        self._autoplay_for = None
        self._was_reconnecting = False

    @property
    def active(self):
        return self.code is not None

    @property
    def player(self):
        return self.app.player

    @property
    def can_control(self):
        return self.is_host or bool(self.state is None or (self.state.get("settings") or {}).get("guestsControl", True))

    @property
    def invite_link(self):
        return jam.INVITE + (self.code or "")

    def member(self):
        if not self.app.settings["jam_member"]:
            self.app.settings["jam_member"] = jam.random_member()
        return self.app.settings["jam_member"]

    def name(self):
        return (self.app.settings["jam_name"] or "").strip()

    def _toast(self, text):
        if self.app.window is not None:
            self.app.window.toast(text)

    def _changed(self):
        if self.app.window is not None:
            self.app.window.jam_changed()
        self.app.update_discord()

    # ── Starting, joining, leaving ──

    def start(self):
        name = self.name()
        if not name:
            self._toast(t("jamNeedName"))
            return
        if self.active or self.starting:
            return
        self.starting = True
        self._changed()

        def done(code):
            self.starting = False
            self._open(code)

        def failed(_error):
            self.starting = False
            self._toast(t("jamOffline"))
            self._changed()

        self.app.in_background(lambda: jam.create(self.member(), name), done, failed)

    def join(self, text):
        if not self.name():
            self._toast(t("jamNeedName"))
            return
        code = jam.code_from(text)
        if code is None:
            self._toast(t("jamBadCode"))
            return
        if self.active:
            self.leave()
        self._open(code)

    def _open(self, code):
        self.code = code
        self.state = None
        self.is_host = False
        self._playing_key = None
        self._ended_sent = None
        self._autoplay_for = None
        self._was_reconnecting = False
        self.player.override = self
        self.player.single = True
        self._finished_handler = self.player.connect("finished", lambda *_: self._song_finished())
        self.client = jam.JamClient(code, self.member(), self.name(), self._handle, self._status_changed, GLib.idle_add)
        self.client.start()
        self._timer = GLib.timeout_add(1000, self._tick)
        self._changed()

    def leave(self):
        self._close(None)

    def end(self):
        if not self.is_host:
            return
        self._send("end")
        self._close(None)

    def _close(self, message):
        if not self.active:
            return
        if self.client is not None:
            self.client.close()
        self.client = None
        if self._timer:
            GLib.source_remove(self._timer)
        self._timer = 0
        if self._finished_handler:
            self.player.disconnect(self._finished_handler)
        self._finished_handler = 0
        self.code = None
        self.state = None
        self.status = ""
        self.is_host = False
        self.player.override = None
        self.player.single = False
        if message:
            self._toast(message)
        self._changed()

    def shutdown(self):
        self._close(None)

    # ── Messages from the server ──

    def _handle(self, message):
        if not self.active:
            return
        kind = message.get("type")
        if kind == "welcome":
            self.is_host = bool(message.get("host"))
        elif kind == "state":
            self.state = message
            self._follow()
            self._autoplay()
            self._changed()
        elif kind == "added":
            name, count = message.get("name", ""), int(message.get("count") or 1)
            if name != self.name() or count > 1:
                self._toast(tf("jamAddedMany", name, count) if count > 1 else tf("jamAdded", name, message.get("title", "")))
        elif kind == "joined":
            if message.get("name") != self.name():
                self._toast(tf("jamJoined", message.get("name", "")))
        elif kind == "left":
            self._toast(tf("jamLeft", message.get("name", "")))
        elif kind == "kicked":
            self._close(t("jamKicked"))
        elif kind == "jam-ended":
            self._close(t("jamEnded"))
        elif kind == "error":
            code = message.get("code")
            if code == "no-jam":
                self._close(t("jamNoJam"))
            elif code == "full":
                self._close(t("jamFull"))
            elif code == "queue-full":
                self._toast(t("jamQueueFull"))

    def _status_changed(self, value):
        if not self.active:
            return
        if value.startswith("closed:"):
            reason = value[len("closed:"):]
            self._close(t({"no-jam": "jamNoJam", "full": "jamFull", "kicked": "jamKicked",
                           "replaced": "jamReplaced"}.get(reason, "jamEnded")))
            return
        if value == "connected" and self._was_reconnecting:
            self._toast(t("jamConnected"))
        self._was_reconnecting = value == "reconnecting"
        self.status = value
        self._changed()

    def _send(self, kind, **fields):
        if self.client is not None:
            fields["type"] = kind
            self.client.send(fields)

    # ── Following the shared clock ──

    def track_of(self, song):
        return self.app.remember_youtube(youtube.make(
            song.get("videoId", ""), song.get("title", ""), song.get("artist", ""), song.get("album", ""), 0,
            float(song.get("seconds") or 0), song.get("cover", "")))

    def _tick(self):
        self._follow()
        return True

    def _follow(self):
        state, client = self.state, self.client
        if state is None or client is None:
            return
        song = jam.current_song(state)
        player = self.player
        now = time.monotonic()
        if song is None:
            if self._playing_key is not None:
                self._playing_key = None
                player.clear()
            return
        target = jam.position_at(state, client.server_now)
        playing = bool(state.get("playing"))
        track = self.track_of(song)
        seconds = float(song.get("seconds") or 0)
        # Played to the end here, but the Jam went back to an earlier point; or the song could not start.
        replay = player.stopped and playing and now >= self._retry_at and (seconds <= 0 or target < seconds - 2)
        if song.get("key") != self._playing_key or player.current is not track or replay:
            self._playing_key = song.get("key")
            self._quiet_until = now + 6
            self._retry_at = now + 10
            # Starting takes a moment; begin a little ahead so the song lines up sooner.
            player.play_only(track, target + (1.2 if playing else 0.0), playing)
            return
        if player.stopped:
            return
        if playing != player.playing:
            player.set_playing(playing)
        if now < self._quiet_until or player._resolving is not None:
            return
        drift = player.position() - target
        if abs(drift) > 1.5:
            player.seek_direct(max(0.0, target + (0.4 if playing else 0.0)))
            self._quiet_until = now + 4

    def _song_finished(self):
        song = jam.current_song(self.state or {})
        if song is not None and song.get("key") == self._playing_key and self._ended_sent != song.get("key"):
            # Everyone says so; the first report moves the Jam on.
            self._ended_sent = song.get("key")
            self._send("ended", key=song.get("key"))

    def _autoplay(self):
        """The host's Graxify keeps the music going: when the last song starts, similar songs are added."""
        state = self.state
        song = jam.current_song(state)
        queue = state.get("queue") or []
        if (song is None or not self.is_host or not self.app.settings["autoplay"]
                or int(state.get("index", -1)) != len(queue) - 1 or self._autoplay_for == song.get("key")):
            return
        self._autoplay_for = song.get("key")
        known = {q.get("videoId") for q in queue} | {youtube.simplify(q.get("title", "")) for q in queue}
        seed = self.track_of(song)

        def done(found):
            fresh = [s for s in found if s.video_id not in known and youtube.simplify(s.name) not in known][:10]
            if fresh and self.active:
                self._send_tracks([self.app.remember_youtube(s) for s in fresh], False)
                self._toast(tf("jamAutoplay", len(fresh)))

        def failed(_error):
            self._autoplay_for = None

        self.app.in_background(lambda: youtube.similar_to(seed), done, failed)

    # ── Changing the Jam ──

    def _allowed(self):
        if self.can_control:
            return True
        self._toast(t("jamNotAllowed"))
        return False

    def _send_tracks(self, tracks, next_):
        songs = [jam.song_message(track) for track in tracks if youtube.is_youtube(track)]
        for i in range(0, len(songs), 100):
            self._send("add", songs=songs[i:i + 100], next=next_)

    def add(self, tracks, next_):
        """Adds songs to the shared queue. Songs on this computer are looked up on YouTube Music first."""
        if not self.active or not tracks:
            return
        ready = [track for track in tracks if youtube.is_youtube(track)]
        look_up = [track for track in tracks if not youtube.is_youtube(track)][:100]
        if ready:
            self._send_tracks(ready, next_)
        if not look_up:
            self._toast(t("jamWillPlayNext" if next_ else "jamAddedYou"))
            return
        if len(look_up) == 1:
            self._toast(tf("jamLooking", look_up[0].name))

        def work():
            found = []
            for track in look_up:
                try:
                    found.append(imports.find_on_youtube(imports.Wanted(track.name, track.artist, track.duration)))
                except Exception:
                    found.append(None)
            return found

        def done(found):
            hits = [self.app.remember_youtube(s) for s in found if s is not None]
            if not self.active:
                return
            if hits:
                self._send_tracks(hits, next_)
            if not hits:
                self._toast(tf("jamNotFound", look_up[0].name))
            elif len(hits) < len(look_up):
                self._toast(tf("jamAddedSome", len(hits), len(look_up)))
            else:
                self._toast(t("jamWillPlayNext" if next_ else "jamAddedYou"))

        self.app.in_background(work, done, lambda error: self._toast(describe_error(error)))

    def jump(self, song):
        if self._allowed():
            self._send("jump", key=song.get("key"))

    def remove(self, song):
        if song.get("by") == self.member() or self._allowed():
            self._send("remove", key=song.get("key"))

    def kick(self, member):
        if self.is_host:
            self._send("kick", member=member)

    def set_guests_control(self, on):
        if self.is_host:
            self._send("settings", guestsControl=bool(on))

    # ── Called by the player while in the Jam ──

    def play_list(self, tracks, start, shuffle):
        if shuffle:
            import random
            tracks = list(tracks)
            random.shuffle(tracks)
            self.add(tracks[:100], False)
        else:
            self.add([tracks[max(0, min(start, len(tracks) - 1))]], True)

    def toggle(self):
        state = self.state
        if state is None or jam.current_song(state) is None or not self._allowed():
            return
        self.set_playing(not state.get("playing"))

    def set_playing(self, play):
        state = self.state
        if state is None or jam.current_song(state) is None or not self._allowed():
            return
        if bool(state.get("playing")) == play:
            return
        player = self.player
        here = player.position() if not player.stopped and player._resolving is None else jam.position_at(state, self.client.server_now)
        self._send("play" if play else "pause", pos=here)

    def next(self):
        if self._allowed():
            self._send("next")

    def previous(self):
        if self._allowed():
            self._send("prev")

    def seek(self, seconds):
        if self._allowed():
            self._send("seek", pos=seconds)


class JamPage:
    """Mixed into the main window: the Jam page (start or join; then the shared queue, people and controls)."""

    def init_jam(self):
        self.jam_widgets = None

    def jam_changed(self):
        """The Jam changed (state, status, joined or left): update the page if it is open."""
        if self.history and self.history[-1][0] in ("jam", "queue"):
            open_page = self.jam_widgets
            if open_page is None or open_page["active"] != self.app.jam.active or open_page.get("starting") != self.app.jam.starting:
                self._rebuild_top()
            else:
                self._jam_fill()
        self.update_playerbar()

    def _jam_page(self):
        session = self.app.jam
        self.jam_widgets = None
        if not session.active:
            return self._jam_start_page()
        return self._jam_room_page()

    def _jam_start_page(self):
        session = self.app.jam
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=10)
        box.set_halign(Gtk.Align.CENTER)
        box.set_valign(Gtk.Align.CENTER)
        box.set_size_request(440, -1)
        box.pack_start(label(t("jamEyebrow"), "gx-sidebar-heading"), False, False, 0)
        box.pack_start(label("Jam", "gx-root-title"), False, False, 0)
        box.pack_start(label(t("jamIntro"), "gx-muted", wrap=True), False, False, 6)
        name = Gtk.Entry()
        name.set_placeholder_text(t("jamYourName"))
        name.set_text(session.name())
        name.set_max_length(40)
        name.connect("changed", lambda entry: self.app.settings.__setitem__("jam_name", entry.get_text()))
        box.pack_start(label(t("jamYourName"), "gx-muted gx-small"), False, False, 0)
        box.pack_start(name, False, False, 0)
        start = text_button(t("jamStarting") if session.starting else t("jamStart"), session.start, "gx-accent-button",
                            "media-playback-start-symbolic")
        start.set_sensitive(not session.starting)
        name.connect("activate", lambda *_: session.start())
        box.pack_start(start, False, False, 4)
        box.pack_start(label(t("jamOr"), "gx-muted"), False, False, 10)
        row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        code = Gtk.Entry()
        code.set_placeholder_text(t("jamCodeHint"))
        code.connect("activate", lambda entry: session.join(entry.get_text()))
        row.pack_start(code, True, True, 0)
        row.pack_start(text_button(t("jamJoin"), lambda: session.join(code.get_text())), False, False, 0)
        box.pack_start(row, False, False, 0)
        box.pack_start(label(t("jamCredit"), "gx-muted gx-small", wrap=True), False, False, 14)
        self.jam_widgets = {"active": False, "starting": session.starting}
        outer = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        outer.pack_start(box, True, True, 0)
        return outer

    def _jam_room_page(self):
        session = self.app.jam
        heading = self._root_heading("Jam", "", [
            text_button(t("jamCopyLink"), self._jam_copy_link, "gx-accent-button", "edit-copy-symbolic"),
            text_button(t("jamLeave"), session.leave, None, "system-log-out-symbolic"),
        ] + ([text_button(t("jamEnd"), self._jam_confirm_end, None, "process-stop-symbolic")] if session.is_host else []))

        body = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=0)
        main = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=6)
        main.set_margin_start(24)
        main.set_margin_end(12)
        search = Gtk.SearchEntry()
        search.set_placeholder_text(t("jamSearchHint"))
        main.pack_start(search, False, False, 0)
        results_owner = type("Owner", (), {})()
        results_owner.activate = lambda tracks, index: session.add([tracks[index]], False)
        results_owner.menu_extra = lambda indexes: []
        results = SongTable(self, [], ("title", "artist", "time"), sortable=False, owner=results_owner)
        results.set_size_request(-1, 200)
        results.set_no_show_all(True)
        main.pack_start(results, False, True, 0)
        main.pack_start(label(t("jamQueue").upper(), "gx-sidebar-heading"), False, False, 4)
        queue_owner = type("Owner", (), {})()
        queue_owner.activate = lambda _tracks, index: self._jam_queue_action(index, "jump")
        queue_owner.delete = lambda indexes: [self._jam_queue_action(i, "remove") for i in indexes]
        queue_owner.playing_index = lambda: int((session.state or {}).get("index", -1))
        queue_owner.menu_extra = lambda indexes: [(t("jamRemove"), lambda: [self._jam_queue_action(i, "remove") for i in indexes])]
        queue = SongTable(self, [], ("title", "artist", "album", "time"), sortable=False, owner=queue_owner)
        main.pack_start(queue, True, True, 0)
        empty = label(t("jamEmpty"), "gx-muted", wrap=True)
        empty.set_no_show_all(True)
        main.pack_start(empty, False, False, 8)
        body.pack_start(main, True, True, 0)

        side = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=8)
        side.set_size_request(250, -1)
        side.set_margin_end(24)
        side.get_style_context().add_class("gx-card")
        side.pack_start(label(t("jamCode"), "gx-muted gx-small"), False, False, 0)
        code = label(session.code or "", "gx-root-title")
        code.set_selectable(True)
        side.pack_start(code, False, False, 0)
        status = label("", "gx-muted gx-small", wrap=True)
        side.pack_start(status, False, False, 0)
        side.pack_start(label(t("jamCredit"), "gx-muted gx-small", wrap=True), False, False, 0)
        members_heading = label("", "gx-sidebar-heading")
        side.pack_start(members_heading, False, False, 6)
        members = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=2)
        side.pack_start(members, False, False, 0)
        guests = None
        if session.is_host:
            row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
            row.pack_start(label(t("jamGuestsControl"), wrap=True), True, True, 0)
            guests = Gtk.Switch()
            guests.set_valign(Gtk.Align.CENTER)
            row.pack_start(guests, False, False, 0)
            side.pack_start(row, False, False, 10)
        body.pack_start(side, False, False, 0)

        self.jam_widgets = {"active": True, "starting": False, "queue": queue, "empty": empty, "status": status,
                            "members": members, "members_heading": members_heading, "guests": guests,
                            "results": results, "search_timer": 0}
        if guests is not None:
            guests.connect("state-set", lambda _switch, on: self._jam_guests(on))
        search.connect("search-changed", lambda entry: self._jam_search_soon(entry.get_text().strip()))
        self._jam_fill()
        return self._page(heading, body)

    def _jam_fill(self):
        widgets = self.jam_widgets
        session = self.app.jam
        if not widgets or not widgets.get("active"):
            return
        state = session.state or {}
        songs = state.get("queue") or []
        widgets["queue"].set_tracks([session.track_of(song) for song in songs])
        widgets["queue"].set_visible(bool(songs))
        widgets["empty"].set_visible(not songs)
        widgets["status"].set_text("" if session.status == "connected" else
                                   t("jamReconnecting") if session.status == "reconnecting" else t("jamConnecting"))
        members = state.get("members") or []
        widgets["members_heading"].set_text(tf("jamMembers", len(members)).upper())
        box = widgets["members"]
        for child in box.get_children():
            child.destroy()
        me = session.member()
        for member in members:
            row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=6)
            tags = [t("jamHostTag")] if member.get("host") else []
            if member.get("member") == me:
                tags.append(t("jamYouTag"))
            row.pack_start(label(member.get("name", "")), True, True, 0)
            if tags:
                row.pack_start(label(" · ".join(tags), "gx-muted gx-small"), False, False, 0)
            if session.is_host and not member.get("host") and member.get("member") != me:
                kick = Gtk.Button.new_from_icon_name("list-remove-symbolic", Gtk.IconSize.MENU)
                kick.set_relief(Gtk.ReliefStyle.NONE)
                kick.set_tooltip_text(t("jamKick"))
                kick.connect("clicked", lambda _b, m=member.get("member"): session.kick(m))
                row.pack_start(kick, False, False, 0)
            box.pack_start(row, False, False, 0)
        box.show_all()
        guests = widgets.get("guests")
        if guests is not None:
            on = bool((state.get("settings") or {}).get("guestsControl", True))
            if guests.get_active() != on:
                widgets["updating"] = True
                guests.set_active(on)
                widgets["updating"] = False

    def _jam_guests(self, on):
        if not (self.jam_widgets or {}).get("updating"):
            self.app.jam.set_guests_control(on)
        return False

    def _jam_queue_action(self, index, action):
        songs = (self.app.jam.state or {}).get("queue") or []
        if 0 <= index < len(songs):
            getattr(self.app.jam, action)(songs[index])

    def _jam_search_soon(self, query):
        widgets = self.jam_widgets
        if not widgets:
            return
        if widgets["search_timer"]:
            GLib.source_remove(widgets["search_timer"])
        widgets["search_timer"] = GLib.timeout_add(500, self._jam_search, widgets, query)

    def _jam_search(self, widgets, query):
        widgets["search_timer"] = 0
        results = widgets["results"]
        if not query:
            results.set_tracks([])
            results.hide()
            return False

        def done(found):
            tracks, _continuation = found
            if self.jam_widgets is widgets:
                results.set_tracks([self.app.remember_youtube(s) for s in tracks][:20])
                results.set_no_show_all(False)
                results.show_all()

        self.app.in_background(lambda: youtube.search(query), done, lambda error: self.toast(describe_error(error)))
        return False

    def _jam_copy_link(self):
        Gtk.Clipboard.get(Gdk.SELECTION_CLIPBOARD).set_text(self.app.jam.invite_link, -1)
        self.toast(t("jamLinkCopied"))

    def _jam_confirm_end(self):
        if confirm(self, t("jamEndConfirm"), t("jamEndMessage"), t("jamEnd")):
            self.app.jam.end()
