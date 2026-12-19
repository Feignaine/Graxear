"""With friends: the song you play now (mutuals see it), top artists of the month on profiles, and playlists made
together. Lives on the application, so it goes on while the window is closed to the tray.

A playlist made together is kept here as a playlist with the id "collab:<id>", outside the library sync; what the
account sent last is remembered per song, so changes here go back as songs added and removed."""

import time

from . import account, imports, youtube

COLLAB = "collab:"


def is_collab(playlist):
    return str(playlist.get("id", "")).startswith(COLLAB)


def collab_key(song):
    """The key the server gives a song (it keeps no file paths)."""
    video = str(song.get("videoId") or "")
    if len(video) == 11:
        return "v:" + video
    path = str(song.get("path") or "")
    if path.startswith(("audius:", "jamendo:")):
        return "p:" + path
    return "t:%s|%s" % (str(song.get("artist") or "").lower(), str(song.get("title") or "").lower())


class Mirror:
    def __init__(self, collab_id):
        self.id = collab_id
        self.view = None
        self.key_by_path = {}
        self.busy = False
        self.again = False


class Social:
    def __init__(self, app):
        self.app = app
        self.friends_now = []
        self.friends_at = 0.0
        self.friends_busy = False
        self.now_sent = None
        self.now_sent_at = 0.0
        self.stats_sent_at = 0.0
        self.mirrors = {}
        self.found = {}
        self.searching = set()
        self.pulling = False
        self.on_change = None        # the window redraws what shows friends or playlists made together
        from gi.repository import GLib
        GLib.timeout_add_seconds(60, self._minute)
        if app.account.signed_in:
            GLib.timeout_add_seconds(12, lambda: self.pull() and False)

    def _call(self, method, path, body, done, failed=None):
        session = self.app.account
        token = session.token
        self.app.in_background(lambda: account.call(method, path, body, token), done,
                               failed or (lambda _error: None))

    def _changed(self, what):
        if self.on_change is not None:
            try:
                self.on_change(what)
            except Exception:
                pass

    def _minute(self):
        self.pull()
        return True

    @property
    def me(self):
        window = getattr(self.app, "window", None)
        return getattr(window, "account_me", None) or {}

    @property
    def shares_activity(self):
        return bool(self.me.get("showActivity", True))

    # ── Listening now and stats ──

    def playing(self, track, heard):
        """Called every few seconds while a song plays, with how long it was heard."""
        if not self.app.account.signed_in:
            return
        now = time.time()
        if self.shares_activity and heard >= 8 and (self.now_sent != track.path or now - self.now_sent_at > 300):
            self.now_sent = track.path
            self.now_sent_at = now
            self._call("PUT", "/me/now", {"song": account.song_for(track)}, lambda _r: None)
        if now - self.stats_sent_at > 6 * 3600:
            self.stats_sent_at = now
            self.send_stats()

    def send_stats(self):
        start = time.gmtime()
        month = "%04d-%02d" % (start.tm_year, start.tm_mon)
        since = time.mktime((start.tm_year, start.tm_mon, 1, 0, 0, 0, 0, 0, 0)) - time.timezone
        plays = [r for r in self.app.plays.all() if r.at >= since]
        if not plays:
            return
        counts = {}
        for record in plays:
            if record.artist:
                entry = counts.setdefault(record.artist.lower(), [record.artist, 0])
                entry[1] += 1
        top = sorted(counts.values(), key=lambda e: -e[1])[:10]
        body = {"month": month, "minutes": sum(r.seconds for r in plays) // 60,
                "topArtists": [{"name": name, "plays": count} for name, count in top]}
        self._call("PUT", "/me/stats", body, lambda _r: None)

    def set_show_activity(self, on, done):
        def saved(_reply):
            self.now_sent = None
            if on:
                self.stats_sent_at = 0
            done()
        self._call("PATCH", "/me", {"showActivity": on}, saved)

    # ── Friends listening ──

    def load_activity(self, force=False):
        if not self.app.account.signed_in or self.friends_busy or (not force and time.time() - self.friends_at < 60):
            return
        self.friends_busy = True

        def done(reply):
            self.friends_busy = False
            self.friends_at = time.time()
            friends = [f for f in reply.get("friends") or [] if isinstance(f, dict)]
            changed = [(f.get("handle"), account.song_key(f.get("song") or {}), f.get("live")) for f in friends] != \
                [(f.get("handle"), account.song_key(f.get("song") or {}), f.get("live")) for f in self.friends_now]
            self.friends_now = friends
            if changed:
                self._changed("friends")

        def failed(_error):
            self.friends_busy = False
            self.friends_at = time.time()
        self._call("GET", "/friends/activity", None, done, failed)

    def play(self, song, play_tracks, toast):
        """A friend's song: from this computer when it is here, otherwise found on YouTube Music."""
        track = account.resolve_song(self.app, song)
        if track is not None:
            play_tracks([track])
            return
        title = str(song.get("title") or "")
        wanted = imports.Wanted(title, str(song.get("artist") or ""), float(song.get("duration") or 0))

        def found(result):
            if result is None:
                toast(_t("soNotFound") % title)
            else:
                play_tracks([self.app.remember_youtube(result)])
        toast(_t("soFinding") % title)
        self.app.in_background(lambda: imports.find_on_youtube(wanted), found, lambda _e: toast(_t("soNotFound") % title))

    # ── Playlists made together ──

    def pull(self):
        if not self.app.account.signed_in or self.pulling:
            return
        self.pulling = True
        handle = self.app.account.handle

        def done(reply):
            self.pulling = False
            if handle != self.app.account.handle:
                return
            ids = set()
            changed = False
            for view in reply.get("collabs") or []:
                if not isinstance(view, dict) or not view.get("id"):
                    continue
                cid = str(view["id"])
                ids.add(cid)
                mirror = self.mirrors.get(cid)
                if mirror is not None and mirror.busy:
                    continue
                local = self.app.settings.playlist(COLLAB + cid)
                if mirror is not None and local is not None and self._changes(local, mirror) is not None:
                    self._push(local)
                    continue
                changed |= self._apply(view)
            settings = self.app.settings
            kept = [p for p in settings.playlists if not is_collab(p) or p["id"][len(COLLAB):] in ids]
            if len(kept) != len(settings.playlists):
                settings.values["playlists"] = kept
                changed = True
            for cid in list(self.mirrors):
                if cid not in ids:
                    del self.mirrors[cid]
            if changed:
                self._saved()

        def failed(_error):
            self.pulling = False
        self._call("GET", "/collabs", None, done, failed)

    def _saved(self):
        backup = self.app.backup
        backup.restoring = True
        try:
            self.app.settings.save_now()
        finally:
            backup.restoring = False
        self._changed("collabs")

    def _apply(self, view):
        """Makes the playlist here what the account has. True when something changed."""
        cid = str(view["id"])
        mirror = self.mirrors.setdefault(cid, Mirror(cid))
        mirror.view = view
        mirror.key_by_path = {}
        paths, missing = [], []
        for song in view.get("songs") or []:
            if not isinstance(song, dict):
                continue
            key = collab_key(song)
            track = account.resolve_song(self.app, song)
            if track is None:
                if key in self.found:
                    track = self.found[key]
                else:
                    missing.append(song)
            if track is None or track.path in mirror.key_by_path:
                continue
            if youtube.is_kept(track):
                track = self.app.remember_youtube(track)
            mirror.key_by_path[track.path] = key
            paths.append(track.path)
        if missing:
            self._find(missing)
        settings = self.app.settings
        local = settings.playlist(COLLAB + cid)
        name = str(view.get("name") or "Playlist")
        if local is None:
            settings.playlists.append({"id": COLLAB + cid, "name": name, "paths": paths})
            return True
        before = (local["name"], list(local["paths"]))
        local["name"] = name
        local["paths"] = paths
        local.pop("public", None)
        local.pop("changed_at", None)
        return before != (name, paths)

    def _find(self, songs):
        wanted = [s for s in songs if collab_key(s) not in self.searching][:60]
        for song in wanted:
            self.searching.add(collab_key(song))
        if not wanted:
            return

        def work():
            results = {}
            for song in wanted:
                try:
                    results[collab_key(song)] = imports.find_on_youtube(
                        imports.Wanted(str(song.get("title") or ""), str(song.get("artist") or ""), float(song.get("duration") or 0)))
                except Exception:
                    results[collab_key(song)] = None
            return results

        def done(results):
            self.found.update(results)
            changed = False
            for mirror in list(self.mirrors.values()):
                if not mirror.busy and mirror.view is not None:
                    changed |= self._apply(mirror.view)
            if changed:
                self._saved()
        self.app.in_background(work, done, lambda _e: None)

    def _changes(self, playlist, mirror):
        here = set(playlist["paths"])
        added = [account.song_for(self.app.track_by_path(p), p) for p in playlist["paths"] if p not in mirror.key_by_path]
        removed = [key for path, key in mirror.key_by_path.items() if path not in here]
        if not added and not removed:
            return None
        return {"add": added, "remove": removed}

    def push_all(self):
        """Called whenever the settings are saved."""
        if not self.app.account.signed_in:
            return
        for playlist in list(self.app.settings.playlists):
            if is_collab(playlist):
                self._push(playlist)

    def _push(self, playlist):
        mirror = self.mirrors.get(playlist["id"][len(COLLAB):])
        if mirror is None:
            return
        if mirror.busy:
            mirror.again = True
            return
        body = self._changes(playlist, mirror)
        if body is None:
            return
        mirror.busy = True
        sent = list(playlist["paths"])

        def done(reply):
            mirror.busy = False
            local = self.app.settings.playlist(playlist["id"])
            if local is None:
                return
            if local["paths"] != sent or mirror.again:
                # Changed again meanwhile: send that too (songs already added are not added twice).
                mirror.again = False
                kept = set()
                for song in reply.get("songs") or []:
                    kept.add(collab_key(song))
                    track = account.resolve_song(self.app, song)
                    if track is not None and track.path not in mirror.key_by_path:
                        mirror.key_by_path[track.path] = collab_key(song)
                mirror.key_by_path = {p: k for p, k in mirror.key_by_path.items() if k in kept}
                self._push(local)
                return
            if self._apply(reply):
                self._saved()

        def failed(error):
            mirror.busy = False
            mirror.again = False
            self._changed(("error", error))
        self._call("POST", "/collabs/%s/songs" % mirror.id, body, done, failed)

    def make_collaborative(self, playlist_id, done, failed):
        playlist = self.app.settings.playlist(playlist_id)
        if playlist is None:
            return
        body = {"name": playlist["name"], "songs": [account.song_for(self.app.track_by_path(p), p) for p in playlist["paths"]]}

        def made(reply):
            if not reply.get("id"):
                return
            playlist["id"] = COLLAB + str(reply["id"])
            playlist.pop("public", None)
            playlist.pop("changed_at", None)
            self._apply(reply)
            self._saved()
            done(playlist["id"])
        self._call("POST", "/collabs", body, made, failed)

    def rename(self, playlist_id, name, failed):
        mirror = self.mirrors.get(playlist_id[len(COLLAB):])
        if mirror is None:
            return

        def done(reply):
            if self._apply(reply):
                self._saved()
        self._call("PATCH", "/collabs/" + mirror.id, {"name": name}, done, failed)

    def remove(self, playlist_id):
        """The maker deletes it for everyone; others leave it."""
        cid = playlist_id[len(COLLAB):]
        self.mirrors.pop(cid, None)
        self._call("DELETE", "/collabs/" + cid, None, lambda _r: None)

    def invite(self, playlist_id, handle, done, failed):
        mirror = self.mirrors.get(playlist_id[len(COLLAB):])
        if mirror is None:
            return

        def invited(reply):
            mirror.view = reply
            done()
        self._call("POST", "/collabs/%s/members" % mirror.id, {"handle": handle}, invited, failed)

    def view(self, playlist_id):
        mirror = self.mirrors.get(playlist_id[len(COLLAB):])
        return mirror.view if mirror is not None else None

    def owns(self, playlist_id):
        view = self.view(playlist_id) if playlist_id.startswith(COLLAB) else None
        return view is None or view.get("owner") == self.app.account.handle

    def forget(self):
        self.mirrors = {}
        self.friends_now = []
        self.friends_at = 0.0
        self.now_sent = None
        self.stats_sent_at = 0.0
        settings = self.app.settings
        settings.values["playlists"] = [p for p in settings.playlists if not is_collab(p)]
        settings.save_soon()


def _t(key):
    from .texts import t
    return t(key)
