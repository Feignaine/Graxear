"""The Downloads page of the Linux version: YouTube Music songs saved to play without internet."""

import threading

from gi.repository import GLib

from . import offline
from .dialogs import confirm
from .texts import t, tf
from .views import SongTable, empty_state, page_header, text_button


def _size_text(size):
    if size >= 1 << 30:
        return "%.1f GB" % (size / float(1 << 30))
    return "%d MB" % round(size / float(1 << 20))


class OfflinePage:
    """Mixed into the main window."""

    def init_offline(self):
        self.offline_queue = []
        self.offline_current = None
        self.offline_cancel = False
        self.offline_worker = None
        self.offline_lock = threading.Lock()

    def offline_tracks(self):
        tracks = [self.app.track_by_path(path) for path in offline.saved()]
        tracks = [track for track in tracks if track is not None]
        tracks.sort(key=lambda track: (track.artist.casefold(), track.title.casefold()))
        return tracks

    def offline_busy(self, track):
        with self.offline_lock:
            return track is self.offline_current or track in self.offline_queue

    def offline_menu_item(self, tracks):
        """(text, action) for the song menu, or None when none of the songs can be downloaded."""
        tracks = [track for track in tracks if offline.can_save(track)]
        if not tracks:
            return None
        if all(offline.has(track.path) for track in tracks):
            return t("offRemove"), lambda: self.unsave_offline(tracks)
        if all(offline.has(track.path) or self.offline_busy(track) for track in tracks):
            return t("offCancel"), lambda: self.unsave_offline(tracks)
        return t("offSave"), lambda: self.save_offline(tracks)

    def save_offline(self, tracks):
        wanted = []
        for track in tracks:
            if not offline.can_save(track):
                continue
            track = self.app.remember_youtube(track)
            if offline.has(track.path) or self.offline_busy(track) or track in wanted:
                continue
            wanted.append(track)
        if not wanted:
            return
        self.settings.save_soon()  # the YouTube songs are remembered with the downloads
        with self.offline_lock:
            self.offline_queue.extend(wanted)
            if self.offline_worker is not None:
                return
            self.offline_worker = threading.Thread(target=self._offline_work, name="downloads", daemon=True)
            self.offline_worker.start()
        self.toast(tf("offStarted", len(wanted)))
        self._offline_changed()

    def _offline_work(self):
        ready = failed = 0
        problem = ""
        while True:
            with self.offline_lock:
                if not self.offline_queue:
                    self.offline_worker = None
                    self.offline_current = None
                    break
                track = self.offline_queue.pop(0)
                self.offline_current = track
                self.offline_cancel = False
            try:
                offline.save(track, cancelled=lambda: self.offline_cancel)
                if offline.has(track.path):
                    ready += 1
            except Exception as error:  # network, YouTube refusing the song
                failed += 1
                problem = str(error) or error.__class__.__name__
            GLib.idle_add(lambda: self._offline_changed() and False)

        def finished():
            if failed:
                self.toast(tf("offFailed", failed, problem))
            elif ready:
                self.toast(tf("offDone", ready))
            self._offline_changed()
            return False

        GLib.idle_add(finished)

    def unsave_offline(self, tracks):
        tracks = list(tracks)
        with self.offline_lock:
            self.offline_queue = [track for track in self.offline_queue if track not in tracks]
            if self.offline_current in tracks:
                self.offline_cancel = True
        offline.remove(track.path for track in tracks)
        self.toast(t("offRemoved"))
        self._offline_changed()

    def remove_all_offline(self):
        count = len(offline.saved())
        if not count or not confirm(self, t("offRemoveAll"), tf("offRemoveAllAsk", count, _size_text(offline.size())), t("delete")):
            return
        with self.offline_lock:
            self.offline_queue = []
            self.offline_cancel = True
        offline.remove_all()
        self.toast(t("offRemoved"))
        self._offline_changed()

    def _offline_changed(self):
        top = self.history[-1] if self.history else None
        if top is not None and top[0] == "downloads":
            self._rebuild_top()

    def _downloads_page(self):
        tracks = self.offline_tracks()
        with self.offline_lock:
            waiting = len(self.offline_queue) + (1 if self.offline_current is not None else 0)
        detail = tf("offSummary", tf("songCount", len(tracks)), _size_text(offline.size())) if tracks else ""
        if waiting:
            detail = (detail + " · " if detail else "") + tf("offWaiting", waiting)
        buttons = (self._play_buttons(tracks) if tracks else []) + (
            [text_button(t("offRemoveAll"), self.remove_all_offline, None, "user-trash-symbolic")] if tracks or waiting else [])
        header = page_header(self, False, t("offKicker"), t("offPage"), None, None, detail, buttons)
        if not tracks:
            return self._page(header, empty_state("folder-download-symbolic", t("offEmptyTitle"), t("offEmptyHint")))
        return self._page(header, SongTable(self, tracks))
