"""YouTube Music in the Linux version: the songs kept between runs, song radio, smart autoplay, and the
YouTube Music page of the main window."""

import threading

from gi.repository import GLib, Gtk

from . import audius, jamendo, offline, youtube
from .texts import t, tf
from .views import SongTable, empty_state, label, text_button

RECENT_LIMIT = 100
AUTOPLAY_SONGS = 25


def describe_error(error):
    text = str(error) or error.__class__.__name__
    if isinstance(error, youtube.YouTubeBlocked) or "not a bot" in text.lower():
        return t("ytBlocked")
    if isinstance(error, OSError) and ("urlopen" in text or "Name or service" in text or "timed out" in text):
        return t("ytOffline")
    return text


class YouTubeApp:
    """Mixed into the application."""

    def start_youtube(self):
        self.youtube_tracks = {}
        self.youtube_recent = []
        self.autoplay_for = None
        for data in self.settings["youtube_songs"] or []:
            try:
                self.remember_youtube(youtube.YouTubeTrack.from_dict(data))
            except (TypeError, ValueError, AttributeError):
                pass
        for video_id in self.settings["youtube_recent"] or []:
            video_id = str(video_id)
            track = self.youtube_tracks.get(video_id if video_id.startswith((audius.PREFIX, jamendo.PREFIX)) else youtube.PREFIX + video_id)
            if track is not None and track not in self.youtube_recent:
                self.youtube_recent.append(track)
        self.settings.before_save = self._save_youtube

    def remember_youtube(self, track):
        """The one Track object for this song, so it is the same in lists, the queue, favorites and playlists."""
        known = self.youtube_tracks.get(track.path)
        if known is not None:
            if not known.album and track.album:
                known.album = track.album
                known.year = known.year or track.year
            if known.duration <= 0 < track.duration:
                known.duration = track.duration
            return known
        self.youtube_tracks[track.path] = track
        return track

    def track_by_path(self, path):
        return self.library.by_path.get(path) or self.youtube_tracks.get(path)

    def _save_youtube(self):
        """Keeps only the YouTube songs that are still used: favorites, playlists and recently played."""
        kept = (youtube.PREFIX, audius.PREFIX, jamendo.PREFIX)
        used = {p for p in self.settings.favorites if p.startswith(kept)}
        for playlist in self.settings.playlists:
            used.update(p for p in playlist["paths"] if p.startswith(kept))
        used.update(track.path for track in self.youtube_recent)
        used.update(path for path in offline.saved() if path.startswith(youtube.PREFIX))
        self.settings.values["youtube_songs"] = [track.to_dict() for path, track in self.youtube_tracks.items() if path in used]
        self.settings.values["youtube_recent"] = [track.video_id if youtube.is_youtube(track) else track.path
                                                  for track in self.youtube_recent]

    def youtube_started(self, track):
        if not youtube.is_kept(track) or (self.youtube_recent and self.youtube_recent[0] is track):
            return
        if track in self.youtube_recent:
            self.youtube_recent.remove(track)
        self.youtube_recent.insert(0, track)
        del self.youtube_recent[RECENT_LIMIT:]
        self.settings.save_soon()

    def in_background(self, work, done, failed):
        def run():
            try:
                result = work()
            except Exception as error:  # network problems, YouTube changes
                # Bound now: Python forgets "error" when the except block ends, before the idle call runs.
                GLib.idle_add(lambda problem=error: failed(problem) and False)
                return
            GLib.idle_add(lambda: done(result) and False)
        threading.Thread(target=run, name="youtube", daemon=True).start()

    # ── Song radio and smart autoplay ──

    def song_radio(self, track):
        """Plays songs like this one. If it is playing, it goes on into them without starting over."""
        if self.window is not None:
            self.window.toast(t("songRadioLoading"))

        def done(found):
            songs = [self.remember_youtube(s) for s in found]
            if not songs:
                if self.window is not None:
                    self.window.toast(t("songRadioEmpty"))
                return
            player = self.player
            if player.current is track and not player.stopped:
                player.clear_upcoming()
                player.add_to_queue(songs)
            else:
                player.play_list([track] + songs, 0, shuffle=False)

        self.in_background(lambda: youtube.similar_to(track), done,
                           lambda error: self.window is not None and self.window.toast(t("songRadioError") + ": " + describe_error(error)))

    def check_autoplay(self):
        """When the last song of the queue starts, similar songs from YouTube Music are added after it."""
        player = self.player
        track = player.current
        if (track is None or not self.settings["autoplay"] or player.repeat != "off"
                or player.index != len(player.items) - 1 or self.autoplay_for == track.path):
            return
        self.autoplay_for = track.path
        known = {t_.path for t_ in player.items} | {youtube.simplify(t_.name) for t_ in player.items}

        def done(found):
            if player.current is not track or player.index != len(player.items) - 1:
                return
            added = []
            for song in found:
                song = self.remember_youtube(song)
                if song.path in known or youtube.simplify(song.name) in known:
                    continue
                known.add(song.path)
                added.append(song)
                if len(added) >= AUTOPLAY_SONGS:
                    break
            if not added:
                return
            ended = player.stopped
            player.add_to_queue(added)
            if self.window is not None:
                self.window.toast(tf("autoplayAdded", len(added)))
            if ended:
                player.jump(player.index + 1)

        def failed(_error):
            if self.autoplay_for == track.path:
                self.autoplay_for = None

        self.in_background(lambda: youtube.similar_to(track), done, failed)


class YouTubePage:
    """Mixed into the main window: the YouTube Music page, searched with the box at the top."""

    def init_youtube(self):
        self.yt_results = {}
        self.yt_searching = set()
        self.yt_timer = 0
        self.yt_table = None

    def youtube_search_changed(self):
        if self.yt_timer:
            GLib.source_remove(self.yt_timer)
        self.yt_timer = GLib.timeout_add(500, self._youtube_search_due)

    def _youtube_search_due(self):
        self.yt_timer = 0
        if self.history and self.history[-1][0] == "youtube":
            self._rebuild_top()
        return False

    def is_youtube_root(self):
        return bool(self.history) and self.history[0][0] == "youtube"

    def _autoplay_button(self):
        on = bool(self.settings["autoplay"])
        button = text_button(t("autoplayOn") if on else t("autoplayOff"), self.toggle_autoplay,
                             "gx-accent-button" if on else None, "media-playlist-repeat-symbolic")
        button.set_tooltip_text(t("autoplayHint"))
        return button

    def toggle_autoplay(self):
        self.settings["autoplay"] = not self.settings["autoplay"]
        self.toast(t("autoplayOn") if self.settings["autoplay"] else t("autoplayOff"))
        self.app.refresh_settings()
        if self.history and self.history[-1][0] == "youtube":
            self._rebuild_top()
        if self.settings["autoplay"]:
            self.app.autoplay_for = None
            self.app.check_autoplay()

    def _youtube_page(self):
        app = self.app
        query = self.search.get_text().strip()
        self.yt_table = None
        source = self.settings["online_source"]
        footer = label(t({"audius": "audiusCredit", "jamendo": "jamendoCredit"}.get(source, "ytCredit")), "gx-muted gx-small", xalign=0.0)
        footer.set_margin_start(24)
        footer.set_margin_bottom(8)
        if not query:
            tracks = list(app.youtube_recent)
            heading = self._root_heading("YouTube Music", t("ytRecent") if tracks else "",
                                         self._source_buttons() + [self._autoplay_button()])
            body = self._youtube_table(tracks) if tracks else empty_state("web-browser-symbolic", t("ytEmptyTitle"), t("ytEmpty"))
            return self._youtube_box(heading, body, footer)
        heading = self._root_heading(tf("resultsFor", query), "", self._source_buttons() + [self._autoplay_button()])
        result = self.yt_results.get((source, query))
        if result is None:
            self._youtube_search(query)
            box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=12)
            box.set_valign(Gtk.Align.CENTER)
            spinner = Gtk.Spinner()
            spinner.set_size_request(36, 36)
            spinner.start()
            box.pack_start(spinner, False, False, 0)
            box.pack_start(label(t("ytSearching"), "gx-muted", xalign=0.5), False, False, 0)
            return self._youtube_box(heading, box, footer)
        if "error" in result:
            retry = text_button(t("retry"), lambda: self._youtube_retry(query), None, "view-refresh-symbolic")
            body = empty_state("network-error-symbolic", t("ytError"), result["error"], [retry])
            return self._youtube_box(heading, body, footer)
        if not result["tracks"]:
            return self._youtube_box(heading, empty_state("edit-find-symbolic", t("noResults"), ""), footer)
        body = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=6)
        body.pack_start(self._youtube_table(result["tracks"]), True, True, 0)
        if result["continuation"]:
            more = text_button(t("ytMore"), lambda: self._youtube_more(query, more), None, "go-down-symbolic")
            more.set_halign(Gtk.Align.CENTER)
            body.pack_start(more, False, False, 0)
        return self._youtube_box(heading, body, footer)

    def _youtube_box(self, heading, body, footer):
        box = self._page(heading, body)
        box.pack_start(footer, False, False, 0)
        return box

    def _youtube_table(self, tracks):
        owner = type("Owner", (), {})()
        owner.menu_extra = lambda indexes: []
        table = SongTable(self, tracks, ("title", "artist", "album", "time"), sortable=False, owner=owner)
        self.yt_table = table
        return table

    def _source_buttons(self):
        """Where to search: YouTube Music, or Audius (free, full songs uploaded by the artists themselves)."""
        buttons = []
        for key, name in (("youtube", "YouTube Music"), ("audius", "Audius"), ("jamendo", "Jamendo")):
            active = self.settings["online_source"] == key
            button = text_button(name, lambda key=key: self.set_online_source(key), "gx-accent-button" if active else None)
            if key != "youtube":
                button.set_tooltip_text(t(key + "Tip"))
            buttons.append(button)
        return buttons

    def set_online_source(self, source):
        if self.settings["online_source"] == source:
            return
        self.settings["online_source"] = source
        if self.history and self.history[-1][0] == "youtube":
            self._rebuild_top()

    def _youtube_search(self, query):
        source = self.settings["online_source"]
        if (source, query) in self.yt_searching:
            return
        self.yt_searching.add((source, query))

        def done(result):
            tracks, continuation = result
            self.yt_searching.discard((source, query))
            self.yt_results[(source, query)] = {"tracks": [self.app.remember_youtube(s) for s in tracks], "continuation": continuation}
            self._youtube_refresh(query)

        def failed(error):
            self.yt_searching.discard((source, query))
            self.yt_results[(source, query)] = {"error": describe_error(error)}
            self._youtube_refresh(query)

        search = {"audius": audius.search, "jamendo": jamendo.search}.get(source, youtube.search)
        self.app.in_background(lambda: search(query), done, failed)

    def _youtube_refresh(self, query):
        if self.history and self.history[-1][0] == "youtube" and self.search.get_text().strip() == query:
            self._rebuild_top()

    def _youtube_retry(self, query):
        self.yt_results.pop((self.settings["online_source"], query), None)
        self._rebuild_top()

    def _youtube_more(self, query, button):
        result = self.yt_results.get((self.settings["online_source"], query))
        if not result or not result.get("continuation"):
            return
        button.set_sensitive(False)
        table = self.yt_table

        def done(found):
            tracks, continuation = found
            known = {s.path for s in result["tracks"]}
            result["tracks"] += [self.app.remember_youtube(s) for s in tracks if s.path not in known]
            result["continuation"] = continuation
            if table is not None and self.yt_table is table:
                table.set_tracks(result["tracks"])
                button.set_sensitive(bool(continuation))
                button.set_visible(bool(continuation))

        def failed(_error):
            result["continuation"] = None
            button.set_visible(False)

        self.app.in_background(lambda: youtube.more(result["continuation"]), done, failed)
