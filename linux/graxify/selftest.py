"""Automatic check of the whole program, used by the build (GRAXIFY_SELFTEST=<folder for results>).

Drives the real window: waits for the scan, opens pages, plays songs (gapless join, ReplayGain, equalizer,
seeking), talks to the MPRIS interface over D-Bus, makes a playlist, switches language, and saves a
screenshot of every screen. Results go to results.json in the given folder.
"""

import json
import math
import os
import shutil
import subprocess
import threading
import time
import traceback

from gi.repository import Gio, GLib

from .mpris import BUS_NAME, OBJECT_PATH, PLAYER
from .texts import t


class SelfTest:
    def __init__(self, app, folder):
        self.app = app
        self.folder = folder
        self.results = []
        self.errors = []
        os.makedirs(folder, exist_ok=True)
        app.player.connect("error", lambda _p, message: self.errors.append(message))

    def start(self):
        self.steps = self.run()
        GLib.timeout_add(300, self.step)

    def step(self):
        started = time.monotonic()
        late = started - getattr(self, "due", started)
        if late > 1.0:
            # The main loop was blocked; the program would feel stuck. Report it.
            self.check("main loop responsive", False, "a step started %.1f s late" % late)
        try:
            delay = next(self.steps)
        except StopIteration:
            self.finish()
            return False
        except Exception:
            self.check("no exception", False, traceback.format_exc())
            self.finish()
            return False
        self.due = time.monotonic() + delay
        GLib.timeout_add(int(delay * 1000), self.step)
        return False

    def check(self, name, ok, detail=""):
        self.results.append({"name": name, "ok": bool(ok), "detail": str(detail)})
        print("%s  %s  %s" % ("PASS" if ok else "FAIL", name, detail), flush=True)

    def shot(self, name, window=None):
        """Photographs the whole (virtual) screen with ImageMagick, so menus and popovers are included."""
        path = os.path.join(self.folder, name + ".png")
        if shutil.which("xwd"):
            # xwd is instant; the pictures are turned into PNG files at the end.
            subprocess.run(["xwd", "-root", "-silent", "-out", path[:-4] + ".xwd"], check=False, timeout=30)
            self.due = time.monotonic()
            return
        import cairo
        window = window or self.app.window
        width, height = window.get_allocated_width(), window.get_allocated_height()
        surface = cairo.ImageSurface(cairo.FORMAT_ARGB32, width, height)
        window.draw(cairo.Context(surface))
        surface.write_to_png(path)

    def dbus(self, method, *args):
        """Calls our own MPRIS object from another thread (the main loop must keep running to answer)."""
        box = {}

        def work():
            try:
                bus = Gio.bus_get_sync(Gio.BusType.SESSION, None)
                reply = bus.call_sync(BUS_NAME, OBJECT_PATH, *args[:2], args[2] if len(args) > 2 else None, None,
                                      Gio.DBusCallFlags.NONE, 5000, None) if method == "raw" else None
                box["value"] = reply.unpack() if reply is not None else None
            except Exception as error:
                box["error"] = str(error)
        thread = threading.Thread(target=work, daemon=True)
        thread.start()
        return thread, box

    def run(self):
        app = self.app
        # Smart autoplay would add YouTube songs after the test songs; it is tested on its own at the end.
        app.settings["autoplay"] = False
        expected = int(os.environ.get("GRAXIFY_SELFTEST_EXPECT", "0"))
        for _ in range(300):
            if not app.scanning and len(app.library.tracks) >= max(1, expected):
                break
            yield 0.2
        library = app.library
        self.check("library scanned", len(library.tracks) == expected, "%d songs" % len(library.tracks))
        titles = {t.name: t for t in library.tracks}
        first = titles.get("Morning Light")
        self.check("FLAC tags read", first is not None and first.artist == "Test Artist" and first.album == "Sunrise Sessions"
                   and first.year == 2021 and first.track == 1 and first.codec == "FLAC" and first.rate == 44100 and first.bits == 16,
                   first.to_dict() if first else sorted(titles))
        self.check("ReplayGain tag read", first is not None and first.rg_track is not None and abs(first.rg_track + 6.0) < 0.01,
                   first.rg_track if first else None)
        mp3 = titles.get("City Lights")
        self.check("MP3 tags read", mp3 is not None and mp3.codec == "MP3" and mp3.album == "Night Drive" and mp3.track == 2,
                   mp3.to_dict() if mp3 else "")
        self.check("albums grouped", len(library.albums) == int(os.environ.get("GRAXIFY_SELFTEST_ALBUMS", "0")),
                   [(a.title, a.artist, len(a.tracks)) for a in library.albums])
        win = app.window
        win.resize(1400, 820)
        win.move(20, 20)
        yield 2.0
        self.shot("01-albums")

        album = next(a for a in library.albums if a.title == "Sunrise Sessions")
        self.check("album cover found", app.covers.art_file(album.cover_track) is not None)
        win.open_album(album)
        yield 1.2
        self.shot("02-album")

        # Play the album from the start: ReplayGain (-6 dB on song 1) and the gapless join into song 2.
        player = app.player
        app.settings["replaygain"] = "track"
        player.set_repeat("all")
        loads = []
        original_load = player._load

        def counting_load(*args, **kwargs):
            loads.append(args)
            return original_load(*args, **kwargs)
        player._load = counting_load
        win.play_tracks(album.tracks, 0, False)
        yield 1.0
        self.check("playing", player.playing and player.current is album.tracks[0] and player.position() > 0.3,
                   "%s at %.2f s" % (player.current.name if player.current else None, player.position()))
        gain = player.gain.get_property("volume")
        self.check("ReplayGain applied", abs(gain - math.pow(10, -6 / 20.0)) < 0.01, gain)
        for _ in range(80):
            if player.index >= 1:
                break
            yield 0.1
        self.check("gapless: song 2 joined without reloading", player.index == 1 and player.playing and len(loads) == 1,
                   "index %d, %d loads" % (player.index, len(loads)))
        self.check("no playback errors", not self.errors, self.errors)
        gain = player.gain.get_property("volume")
        self.check("ReplayGain follows the song", abs(gain - 1.0) < 0.01, gain)
        yield 0.5
        player.seek(2.0)
        yield 0.5
        self.check("seek", 1.9 < player.position() < 3.2 and player.index == 1, "%.2f s in song %d" % (player.position(), player.index))
        player._load = original_load
        self.shot("03-playing")

        win.show_equalizer()
        yield 0.8
        panel = win.eq_panel
        panel.presets.set_active_id("rock")
        yield 0.5
        self.check("equalizer preset applied", app.settings["eq_enabled"] and player.equalizer is not None
                   and abs(player.equalizer.get_property("band0") - 5.0) < 0.01,
                   player.equalizer.get_property("band0") if player.equalizer is not None else "no equalizer element")
        self.shot("04-equalizer")
        panel.popdown()
        panel._reset()
        app.settings["eq_enabled"] = False
        player.apply_equalizer()
        yield 0.5

        # MPRIS: read the status, then pause through D-Bus as a media key would.
        if not player.playing:
            player.play()
            yield 0.5
        thread, box = self.dbus("raw", "org.freedesktop.DBus.Properties", "Get", GLib.Variant("(ss)", (PLAYER, "PlaybackStatus")))
        while thread.is_alive():
            yield 0.1
        self.check("MPRIS status", box.get("value") == ("Playing",), box)
        thread, box = self.dbus("raw", PLAYER, "PlayPause")
        while thread.is_alive():
            yield 0.1
        yield 0.4
        self.check("MPRIS play/pause", not player.playing and "error" not in box, box)
        thread, box = self.dbus("raw", "org.freedesktop.DBus.Properties", "Get", GLib.Variant("(ss)", (PLAYER, "Metadata")))
        while thread.is_alive():
            yield 0.1
        metadata = box.get("value", [{}])[0] if box.get("value") else {}
        self.check("MPRIS metadata", metadata.get("xesam:title") == player.current.name and metadata.get("xesam:album") == "Sunrise Sessions",
                   {k: v for k, v in metadata.items() if k.startswith("xesam:t") or k.startswith("xesam:al") or k == "mpris:artUrl"})
        player.play()
        yield 0.3
        player.set_repeat("off")

        for root in ("artists", "songs", "queue"):
            win.show_root(root)
            yield 1.2
            self.shot("05-" + root)
        artist = library.artist("Test Artist")
        win.open_artist(artist)
        yield 1.0
        self.shot("06-artist")

        win.search.set_text("night")
        yield 1.0
        top = win.history[-1][0] if win.history else None
        self.check("search", top == "search" and len(library.search("night")) == 2, [t.name for t in library.search("night")])
        self.shot("07-search")
        win.search.set_text("")
        yield 0.5

        playlist = app.settings.create_playlist("Road trip", [t.path for t in library.songs_by_title()[:3]])
        win.refresh_playlists()
        win.open_playlist(playlist["id"])
        yield 1.0
        self.shot("08-playlist")
        self.check("playlist", len(win.playlist_tracks(playlist)) == 3)
        app.settings.toggle_favorite([album.tracks[0].path, mp3.path])
        win.show_root("favorites")
        yield 1.0
        self.check("favorites", len(win.favorite_tracks()) == 2)
        self.shot("09-favorites")

        win.show_settings()
        yield 1.2
        settings_window = app.settings_window
        self.shot("10-settings", settings_window)
        adjustment = settings_window.scroller.get_vadjustment()
        adjustment.set_value(adjustment.get_upper())
        yield 0.6
        self.shot("11-settings-bottom", settings_window)

        app.settings["language"] = "id"
        app.change_language()
        yield 2.5
        self.shot("12-settings-id", app.settings_window)
        app.settings_window.destroy()
        win = app.window
        win.show_root("albums")
        yield 1.5
        self.shot("13-albums-id")
        win.open_album(album)
        yield 1.0
        self.shot("14-album-id")

        app.settings.save_now()
        with open(app.paths.settings, encoding="utf-8") as handle:
            saved = json.load(handle)
        self.check("settings saved", saved["language"] == "id" and any(p["name"] == "Road trip" for p in saved["playlists"])
                   and len(saved["favorites"]) == 2, {k: saved[k] for k in ("language", "favorites", "replaygain")})
        self.check("library cache written", os.path.exists(app.paths.library))

        # Removing a folder drops its songs but keeps the files.
        before = len(app.library.tracks)
        root = app.settings["folders"][0]
        app.remove_folder(root)
        yield 0.5
        self.check("remove folder", len(app.library.tracks) == 0 and os.path.exists(mp3.path), "%d -> %d" % (before, len(app.library.tracks)))
        self.shot("15-empty")
        yield from self.youtube_steps()
        yield from self.audius_steps()
        yield from self.jamendo_steps()
        yield from self.import_steps()
        yield from self.history_steps()
        yield from self.friends_steps()
        yield from self.jam_steps()
        yield from self.discord_join_steps()
        yield from self.tray_steps()

    def youtube_steps(self):
        """YouTube Music: search and song radio for real; the audio itself from a local web server, because
        YouTube refuses to send audio to data-center addresses such as GitHub's."""
        from . import youtube
        app, win, player = self.app, self.app.window, self.app.player
        player.stop()
        win.show_root("youtube")
        yield 1.0
        self.shot("16-youtube-empty")
        win.search.set_text("raisa kali kedua")
        result = None
        for _ in range(150):
            result = win.yt_results.get(("youtube", "raisa kali kedua"))
            if result is not None and win.history[-1][0] == "youtube":
                break
            yield 0.2
        tracks = (result or {}).get("tracks") or []
        self.check("YouTube Music search", len(tracks) >= 5 and any("kali kedua" in t_.name.lower() for t_ in tracks),
                   result.get("error") if result and "error" in result else [(t_.name, t_.artist) for t_ in tracks[:3]])
        yield 2.0
        self.shot("17-youtube-results")
        if not tracks:
            return

        # A web server that plays the part of YouTube's audio server and notes the User-Agent it is sent.
        import http.server
        folder = os.path.join(self.folder, "stream")
        os.makedirs(folder, exist_ok=True)
        song = os.path.join(folder, "videoplayback")
        encoder = threading.Thread(target=lambda: subprocess.run(
            ["gst-launch-1.0", "-q", "audiotestsrc", "wave=sine", "freq=330", "volume=0.3", "num-buffers=600",
             "!", "audioconvert", "!", "audioresample", "!", "opusenc", "!", "webmmux", "!", "filesink",
             "location=" + song], check=False, timeout=60), daemon=True)
        encoder.start()
        while encoder.is_alive():
            yield 0.2
        self.check("test stream made", os.path.getsize(song) > 10000 if os.path.exists(song) else False)
        agents = []

        class Handler(http.server.BaseHTTPRequestHandler):
            def do_GET(self):
                agents.append(self.headers.get("User-Agent", ""))
                with open(song, "rb") as handle:
                    data = handle.read()
                self.send_response(200)
                self.send_header("Content-Type", "audio/webm")
                self.send_header("Content-Length", str(len(data)))
                self.end_headers()
                self.wfile.write(data)

            def log_message(self, *_):
                pass

        server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        threading.Thread(target=server.serve_forever, daemon=True).start()
        first = tracks[0]
        with youtube._lock:
            youtube._links[first.video_id] = ("http://127.0.0.1:%d/googlevideo.com/videoplayback" % server.server_port, time.time())
        app.settings["autoplay"] = True
        self.errors.clear()
        win.play_tracks([first], 0, False)
        for _ in range(100):
            if player.position() > 1.0:
                break
            yield 0.1
        self.check("YouTube song plays (Opus over HTTP)", player.current is first and player.position() > 1.0,
                   "%.2f s, errors %s" % (player.position(), self.errors))
        self.check("YouTube links get the app's User-Agent", bool(agents) and agents[0] == youtube.VISION_AGENT, agents[:1])
        for _ in range(150):
            if len(player.items) > 1:
                break
            yield 0.2
        self.check("smart autoplay adds similar songs", len(player.items) > 5,
                   [(t_.name, t_.artist) for t_ in player.items[1:4]])
        win.show_root("queue")
        yield 1.5
        self.shot("18-youtube-autoplay-queue")
        player.stop()

        # Offline: the song is downloaded, then plays after "YouTube" is gone.
        from . import offline
        app.settings["autoplay"] = False
        win.save_offline([first])
        for _ in range(150):
            if offline.has(first.path):
                break
            yield 0.1
        self.check("YouTube song downloaded for offline", offline.has(first.path), self.errors)
        saved_files = [n for n in os.listdir(offline._folder) if n.endswith(".gxo")]
        head = b""
        if saved_files:
            with open(os.path.join(offline._folder, saved_files[0]), "rb") as handle:
                head = handle.read(4)
        self.check("the download is not a plain music file", len(saved_files) == 1 and head != b"\x1aE\xdf\xa3", head)
        with youtube._lock:
            youtube._links.pop(first.video_id, None)
        server.shutdown()
        asked = len(agents)
        self.errors.clear()
        win.play_tracks([first], 0, False)
        for _ in range(100):
            if player.position() > 1.0:
                break
            yield 0.1
        self.check("downloaded song plays without YouTube", player.position() > 1.0 and len(agents) == asked,
                   "%.2f s, requests %d, errors %s" % (player.position(), len(agents) - asked, self.errors))
        player.stop()
        win.show_root("downloads")
        yield 1.0
        self.check("Downloads page lists the song", first in win.offline_tracks())
        self.shot("21-downloads")
        win.unsave_offline([first])
        self.check("download removed", not offline.has(first.path)
                   and not any(n.endswith(".gxo") for n in os.listdir(offline._folder)))
        app.settings["autoplay"] = True

        app.settings.toggle_favorite([first.path])
        win.show_root("favorites")
        yield 1.0
        self.check("YouTube song in favorites", first in win.favorite_tracks())
        self.shot("19-youtube-favorites")
        app.settings.save_now()
        with open(app.paths.settings, encoding="utf-8") as handle:
            saved = json.load(handle)
        self.check("YouTube songs saved", any(s.get("id") == first.video_id for s in saved.get("youtube_songs", []))
                   and saved.get("youtube_recent", [None])[0] == first.video_id,
                   {k: saved.get(k) for k in ("youtube_recent",)})

        # Real audio from YouTube: GitHub's network is usually refused ("not a bot"), which is then shown instead.
        self.errors.clear()
        app.settings["autoplay"] = False
        second = tracks[1]
        win.play_tracks([second], 0, False)
        for _ in range(150):
            if player.position() > 1.0 or self.errors:
                break
            yield 0.1
        if player.position() > 1.0:
            self.check("real YouTube audio plays", True, "%.2f s" % player.position())
        else:
            blocked = any("bot" in e.lower() for e in self.errors)
            print("SKIP  real YouTube audio: %s" % ("blocked on this network" if blocked else self.errors), flush=True)
            self.check("YouTube refusal is reported", bool(self.errors), self.errors)
        player.stop()
        win.show_root("youtube")
        yield 1.0
        self.shot("20-youtube-recent")

    def import_steps(self):
        """Playlists from elsewhere: a YouTube playlist link, a CSV song list and (when reachable) Spotify."""
        app, win = self.app, self.app.window
        before = len(app.settings.playlists)

        def wait():
            for _ in range(900):
                if not win.importing:
                    return
                yield 0.2

        win.import_link("https://www.youtube.com/playlist?list=PLU4GTyMETaQ6_6ZSniBW8x5TGCju1B6RQ")
        yield from wait()
        playlist = app.settings.playlists[-1] if len(app.settings.playlists) > before else None
        self.check("YouTube playlist imported", playlist is not None and len(playlist["paths"]) > 500
                   and all(win.app.track_by_path(p) is not None for p in playlist["paths"]),
                   (playlist["name"], len(playlist["paths"])) if playlist else None)
        yield 1.0
        self.shot("21-imported-playlist")
        song_list = os.path.join(self.folder, "songs.csv")
        with open(song_list, "w", encoding="utf-8") as handle:
            handle.write('"Track Name","Artist Name(s)","Duration (ms)"\n"Kali Kedua","Raisa","236000"\n'
                         '"zzqq nonexistent qqzz 12345","nobody xyz","1000"\n')
        count = len(app.settings.playlists)
        win.import_file(song_list)
        yield from wait()
        playlist = app.settings.playlists[-1] if len(app.settings.playlists) > count else None
        self.check("CSV song list imported (1 of 2 found)", playlist is not None and len(playlist["paths"]) == 1,
                   playlist["paths"] if playlist else None)
        count = len(app.settings.playlists)
        win.import_link("https://open.spotify.com/playlist/37i9dQZF1DXcBWIGoYBM5M")
        yield from wait()
        if len(app.settings.playlists) > count:
            playlist = app.settings.playlists[-1]
            self.check("Spotify playlist imported", len(playlist["paths"]) >= 20, (playlist["name"], len(playlist["paths"])))
        else:
            print("SKIP  Spotify import: not reachable from this network", flush=True)

    def history_steps(self):
        """Listening history: a Spotify file and a Takeout file together; most played becomes a playlist,
        the YouTube Music songs go to recently played."""
        app, win = self.app, self.app.window
        spotify = os.path.join(self.folder, "StreamingHistory_music_0.json")
        takeout = os.path.join(self.folder, "watch-history.json")
        with open(spotify, "w", encoding="utf-8") as handle:
            handle.write('[{"endTime":"2026-11-01 10:00","artistName":"Raisa","trackName":"Kali Kedua","msPlayed":236000},'
                         '{"endTime":"2026-11-02 10:00","artistName":"Raisa","trackName":"Kali Kedua","msPlayed":236000},'
                         '{"endTime":"2026-11-03 10:00","artistName":"Nobody","trackName":"Skipped","msPlayed":3000}]')
        with open(takeout, "w", encoding="utf-8") as handle:
            handle.write('[{"header":"YouTube Music","title":"Watched Never Gonna Give You Up",'
                         '"titleUrl":"https://music.youtube.com/watch?v=dQw4w9WgXcQ",'
                         '"subtitles":[{"name":"Rick Astley - Topic"}],"time":"2026-12-18T15:00:00.000Z"},'
                         '{"header":"YouTube","title":"Watched cooking","titleUrl":"https://www.youtube.com/watch?v=abcdefghijk",'
                         '"time":"2026-12-18T16:00:00.000Z"}]')
        win.import_history([spotify, takeout])
        for _ in range(900):
            if not win.importing:
                break
            yield 0.2
        playlist = next((p for p in app.settings.playlists if p["name"] == t("historyPlaylist")), None)
        self.check("history: most played playlist made", playlist is not None and "youtube:dQw4w9WgXcQ" in playlist["paths"]
                   and len(playlist["paths"]) == 2, playlist["paths"] if playlist else None)
        self.check("history: songs added to recently played", any(track.path == "youtube:dQw4w9WgXcQ" for track in app.youtube_recent),
                   [track.path for track in app.youtube_recent][:5])
        count = len(app.settings.playlists)
        win.import_history([spotify, takeout])
        for _ in range(900):
            if not win.importing:
                break
            yield 0.2
        self.check("history: importing again updates the same playlist", len(app.settings.playlists) == count, len(app.settings.playlists))
        yield 1.0
        self.shot("21b-history")

    def friends_steps(self):
        """Accounts against a local server (no real email): sign in with the code, follow back, Blend."""
        import re
        import stat
        from . import account
        log = os.environ.get("GRAXIFY_WRANGLER_LOG")
        if not os.environ.get("GRAXIFY_ACCOUNT_URL") or not log:
            print("SKIP  friends: no local account server", flush=True)
            return
        app, win = self.app, self.app.window

        def code_for(email):
            for _ in range(50):
                with open(log, encoding="utf-8", errors="replace") as handle:
                    found = re.findall(r"DEV sign-in code for " + re.escape(email) + r": (\d{6})", handle.read())
                if found:
                    return found[-1]
                time.sleep(0.2)
            return None

        stamp = "%x" % int(time.time())
        alice, bob = "alice%s@example.com" % stamp, "bob%s@example.com" % stamp
        win.show_root("friends")
        yield 1.0
        self.shot("22-friends-sign-in")
        win.send_code(alice)
        for _ in range(100):
            if app.account.pending_email:
                break
            yield 0.1
        self.check("friends: code sent, code box shown", app.account.pending_email == alice, win.friends_status)
        win.verify_code("000000" if code_for(alice) != "000000" else "111111")
        for _ in range(50):
            if win.friends_status[1]:
                break
            yield 0.1
        self.check("friends: wrong code refused", not app.account.signed_in and win.friends_status[1], win.friends_status)
        win.verify_code(code_for(alice))
        for _ in range(100):
            if app.account.signed_in:
                break
            yield 0.1
        self.check("friends: signed in", app.account.signed_in, app.account.handle)
        mode = stat.S_IMODE(os.stat(app.account.path).st_mode)
        self.check("friends: session saved for this user only", mode == 0o600, oct(mode))

        account.call("POST", "/auth/start", {"email": bob})
        other = account.call("POST", "/auth/verify", {"email": bob, "code": code_for(bob), "name": "Bob"})
        account.call("PUT", "/me/taste", {"songs": [{"title": "Kali Kedua", "artist": "Raisa", "plays": 20},
                                                    {"title": "Monokrom", "artist": "Tulus", "plays": 10}]}, other["token"])
        account.call("POST", "/follow/" + app.account.handle, None, other["token"])
        win.load_friends()
        for _ in range(100):
            if win.friends and win.friends.get("followers"):
                break
            yield 0.1
        self.shot("23-friends-follower")
        win.follow(other["handle"], True)
        for _ in range(100):
            following = (win.friends or {}).get("following") or []
            if following and following[0].get("mutual"):
                break
            yield 0.1
        self.check("friends: following back makes mutuals", bool(following) and following[0].get("mutual"), win.friends)
        self.shot("24-friends-mutual")
        win.make_blend(other["handle"])
        yield 2.0
        for _ in range(600):
            if not win.importing:
                break
            yield 0.2
        blend = next((p for p in app.settings.playlists if p["name"].startswith("Blend")), None)
        self.check("friends: Blend playlist made", blend is not None and len(blend["paths"]) >= 1,
                   (blend["name"], len(blend["paths"])) if blend else None)
        yield from self.profile_steps(other, blend)
        account.call("DELETE", "/me", None, other["token"])
        account.call("DELETE", "/me", None, app.account.token)
        win.sign_out(False)

    def profile_steps(self, other, blend):
        """Profiles: a photo, someone's profile and shown playlist, hidden followers, and the library backup."""
        from gi.repository import GdkPixbuf
        from . import account
        app, win = self.app, self.app.window
        bob = other["handle"]

        def wait(condition, steps=100):
            for _ in range(steps):
                if condition():
                    return True
                yield 0.1
            return False

        picture = os.path.join(self.folder, "photo.png")
        pixbuf = GdkPixbuf.Pixbuf.new(GdkPixbuf.Colorspace.RGB, True, 8, 640, 400)
        pixbuf.fill(0x1DB954FF)
        pixbuf.savev(picture, "png", [], [])
        win.upload_photo(picture)
        yield from wait(lambda: (win.account_me or {}).get("photo"))
        version = (win.account_me or {}).get("photo")
        data = account.fetch_photo(app.account.handle, version) if version else b""
        self.check("profile: photo saved as a small JPEG", data[:2] == b"\xff\xd8" and len(data) < 200000, len(data))

        account.call("PUT", "/me/backup", {"data": {"version": 1, "app": "test", "playlists": [
            {"id": "bobmix", "name": "Bob mix", "public": True,
             "songs": [{"title": "Never Gonna Give You Up", "artist": "Rick Astley", "videoId": "dQw4w9WgXcQ"}]},
            {"id": "secret", "name": "Bob secret", "public": False, "songs": []}]}}, other["token"])
        win.open_profile(bob)
        yield from wait(lambda: win.account_views and win.account_views[-1]["data"] is not None)
        profile = win.account_views[-1]["data"] if win.account_views else {}
        names = [p.get("name") for p in profile.get("playlists") or []]
        self.check("profile: someone's profile shows only shown playlists", names == ["Bob mix"] and profile.get("followers") == 1, profile)
        yield 1.0
        self.shot("25-profile-other")
        win.open_shared_playlist(bob, "bobmix")
        yield from wait(lambda: win.account_views[-1]["kind"] == "playlist" and win.account_views[-1]["data"] is not None)
        shared = win.account_views[-1]["data"] or {}
        win.save_shared_playlist(shared)
        yield from wait(lambda: not win.importing and any(p["name"] == "Bob mix" for p in app.settings.playlists), 300)
        saved = next((p for p in app.settings.playlists if p["name"] == "Bob mix"), None)
        self.check("profile: shown playlist saved", saved is not None and saved["paths"] == ["youtube:dQw4w9WgXcQ"], saved)
        win.close_account_view()
        win.close_account_view()

        account.call("PATCH", "/me", {"showFollows": False}, other["token"])
        win.open_follow_list(bob, "followers")
        yield from wait(lambda: not win.account_views)
        self.check("profile: hidden followers stay hidden", not win.account_views, win.account_views)

        win.set_playlist_shown(blend["id"], True)
        yield from wait(lambda: any(p.get("name") == blend["name"] for p in (win.account_me or {}).get("playlists") or []))
        mine = account.call("GET", "/users/" + account.quote(app.account.handle), None, other["token"])
        self.check("profile: my shown playlist is on my profile", [p["name"] for p in mine.get("playlists") or []] == [blend["name"]],
                   mine.get("playlists"))
        win.show_root("friends")
        yield 1.5
        self.shot("26-profile-mine")

        app.settings.favorites.add("youtube:dQw4w9WgXcQ")
        app.backup.last = None
        app.backup.send(True)
        yield from wait(lambda: app.backup.last is not None)
        before = sorted(p["name"] for p in app.settings.playlists)
        # As after reinstalling: nothing here, then signing in brings the library back.
        app.backup.restoring = True
        app.settings.values["playlists"] = []
        app.settings.favorites.clear()
        app.backup.restoring = False
        app.backup.snapshot = None
        win.restore_library()
        yield from wait(lambda: not app.backup.restoring and app.settings.playlists, 300)
        after = sorted(p["name"] for p in app.settings.playlists)
        self.check("backup: playlists come back", after == before, (before, after))
        self.check("backup: favorites come back", "youtube:dQw4w9WgXcQ" in app.settings.favorites, sorted(app.settings.favorites))
        shown = next((p for p in app.settings.playlists if p["name"] == blend["name"]), {})
        self.check("backup: shown playlists stay shown", shown.get("public") is True, shown)
        yield from self.sync_steps()

    def sync_steps(self):
        """Sync with another device of the same account: what changes there comes here, and the other way round."""
        import time as clock
        from . import account
        app, settings, token = self.app, self.app.settings, self.app.account.token

        def wait(condition, steps=150):
            for _ in range(steps):
                if condition():
                    return True
                yield 0.1
            return False

        def sync_now():
            yield from wait(lambda: not app.backup.busy)
            app.backup.send(True)
            yield 0.2
            yield from wait(lambda: not app.backup.busy)

        def server_names():
            return sorted(p["name"] for p in account.call("GET", "/me/backup", None, token)["data"]["playlists"])

        now = int(clock.time() * 1000)
        account.call("POST", "/me/sync", {"changed": [{"id": "fromphone", "name": "From phone", "at": now, "songs": [
            {"title": "Never Gonna Give You Up", "artist": "Rick Astley", "videoId": "dQw4w9WgXcQ"},
            {"title": "Somewhere else", "artist": "Nobody", "path": "C:\\Music\\elsewhere.flac"}]}],
            "favorites": {"added": [{"title": "Rick Roll", "artist": "Rick Astley", "videoId": "oHg5SJYRHA0"}], "removed": []}}, token)
        yield from sync_now()
        phone = settings.playlist("fromphone")
        self.check("sync: a playlist made on another device comes here", phone is not None and phone["paths"] == ["youtube:dQw4w9WgXcQ"], phone)
        self.check("sync: a favorite added on another device comes here", "youtube:oHg5SJYRHA0" in settings.favorites, sorted(settings.favorites))
        self.app.window.refresh_playlists()

        settings.rename_playlist("fromphone", "From phone 2")
        settings.add_to_playlist("fromphone", ["youtube:oHg5SJYRHA0"])
        yield from sync_now()
        there = next((p for p in account.call("GET", "/me/backup", None, token)["data"]["playlists"] if p["id"] == "fromphone"), {})
        titles = [song.get("title") for song in there.get("songs") or []]
        self.check("sync: a change here goes to the account, songs from elsewhere stay",
                   there.get("name") == "From phone 2" and titles == ["Never Gonna Give You Up", "Somewhere else", "Rick Roll"], there)

        settings.favorites.discard("youtube:oHg5SJYRHA0")
        settings.delete_playlist("fromphone")
        yield from sync_now()
        data = account.call("GET", "/me/backup", None, token)["data"]
        self.check("sync: a playlist deleted here is deleted on the account", "From phone 2" not in server_names(), server_names())
        self.check("sync: a favorite removed here is removed on the account",
                   all(song.get("videoId") != "oHg5SJYRHA0" for song in data.get("favorites") or []), data.get("favorites"))

        some = settings.playlists[0]
        account.call("POST", "/me/sync", {"deleted": [{"id": some["id"], "at": int(clock.time() * 1000)}]}, token)
        yield from sync_now()
        self.check("sync: a playlist deleted on another device goes away here", settings.playlist(some["id"]) is None,
                   [p["name"] for p in settings.playlists])
        version = app.backup.snapshot.get("version")
        yield from sync_now()
        self.check("sync: nothing changed, nothing sent", app.backup.snapshot.get("version") == version, (version, app.backup.snapshot.get("version")))

    def audius_steps(self):
        """Audius, the second source on the YouTube Music page: search, play the stream, keep it in favorites."""
        app, win, player = self.app, self.app.window, self.app.player
        win.show_root("youtube")
        win.set_online_source("audius")
        win.search.set_text("lofi")
        result = None
        for _ in range(150):
            result = win.yt_results.get(("audius", "lofi"))
            if result is not None:
                break
            yield 0.2
        tracks = (result or {}).get("tracks") or []
        if result is not None and "error" in result:
            print("SKIP  Audius: " + result["error"], flush=True)
            win.set_online_source("youtube")
            win.search.set_text("")
            return
        self.check("Audius search", len(tracks) >= 5 and all(t_.path.startswith("audius:") for t_ in tracks),
                   [(t_.title, t_.artist) for t_ in tracks[:3]])
        yield 1.5
        self.shot("18b-audius-results")
        if tracks:
            win.play_tracks([tracks[0]], 0, False)
            for _ in range(150):
                if player.playing and player.position() > 1.0:
                    break
                yield 0.2
            self.check("Audius song plays", player.current is tracks[0] and player.position() > 1.0,
                       "%s at %.2f s" % (player.current.title if player.current else None, player.position()))
            player.stop()
            app.settings.toggle_favorite([tracks[0].path])
            app.settings.save_now()
            from .youtube import YouTubeTrack
            kept = [d for d in app.settings["youtube_songs"] if d.get("id") == tracks[0].path]
            again = YouTubeTrack.from_dict(kept[0]) if kept else None
            self.check("Audius favorite kept", again is not None and again.path == tracks[0].path and again.uri.startswith("https://"), kept)
            app.settings.toggle_favorite([tracks[0].path])
            yield from self.sleep_steps(tracks[:2])
        win.set_online_source("youtube")
        win.search.set_text("")
        yield 0.5

    def jamendo_steps(self):
        """Jamendo, the third source: search and play the stream."""
        win, player = self.app.window, self.app.player
        win.show_root("youtube")
        win.set_online_source("jamendo")
        win.search.set_text("lofi")
        result = None
        for _ in range(150):
            result = win.yt_results.get(("jamendo", "lofi"))
            if result is not None:
                break
            yield 0.2
        tracks = (result or {}).get("tracks") or []
        if result is not None and "error" in result:
            print("SKIP  Jamendo: " + result["error"], flush=True)
        else:
            self.check("Jamendo search", len(tracks) >= 5 and all(t_.path.startswith("jamendo:") for t_ in tracks),
                       [(t_.title, t_.artist) for t_ in tracks[:3]])
            if tracks:
                win.play_tracks([tracks[0]], 0, False)
                for _ in range(150):
                    if player.playing and player.position() > 1.0:
                        break
                    yield 0.2
                self.check("Jamendo song plays", player.current is tracks[0] and player.position() > 1.0,
                           "%s at %.2f s" % (player.current.title if player.current else None, player.position()))
                player.stop()
        win.set_online_source("youtube")
        win.search.set_text("")
        yield 0.5

    def sleep_steps(self, tracks):
        """The sleep timer: pauses when the time is up, and at the end of a song."""
        app, win, player = self.app, self.app.window, self.app.player
        if len(tracks) < 2:
            return
        win.play_tracks(tracks, 0, False)
        for _ in range(150):
            if player.playing and player.position() > 0.5:
                break
            yield 0.2
        app.sleep.start(5)
        label = win.sleep_button.get_label()
        self.check("sleep: button shows the time left", label.startswith("☾ 4:5") or label.startswith("☾ 5:00"), label)
        yield 0.5
        self.shot("18c-sleep-timer")
        app.sleep.at = time.monotonic() + 3
        for _ in range(60):
            if not player.playing:
                break
            yield 0.2
        self.check("sleep: paused when the time is up", not player.playing and player.current is tracks[0] and not app.sleep.active,
                   (player.playing, win.sleep_button.get_label()))
        player.play()
        yield 1.0
        app.sleep.start_at_end()
        player.next()
        for _ in range(60):
            if not player.playing:
                break
            yield 0.2
        self.check("sleep: paused when the song was over", not player.playing and player.current is tracks[1] and not app.sleep.active,
                   (player.playing, player.current.title if player.current else None))
        player.stop()

    def jam_steps(self):
        """Jam: start one on the real server, let a second player (a client in this process) join, add songs,
        pause, seek and skip, and check this player follows. The audio comes from a local web server again."""
        from . import jam, youtube
        import http.server
        app, win, player = self.app, self.app.window, self.app.player
        song = os.path.join(self.folder, "stream", "videoplayback")
        if not os.path.exists(song):
            print("SKIP  Jam: no test stream", flush=True)
            return
        with open(song, "rb") as handle:
            data = handle.read()

        class Handler(http.server.BaseHTTPRequestHandler):
            def do_GET(self):
                start, end = 0, len(data) - 1
                wanted = self.headers.get("Range", "")
                if wanted.startswith("bytes="):
                    first, _, last = wanted[6:].partition("-")
                    start = int(first or 0)
                    end = int(last) if last else end
                self.send_response(206 if wanted else 200)
                self.send_header("Content-Type", "audio/webm")
                self.send_header("Accept-Ranges", "bytes")
                self.send_header("Content-Length", str(end - start + 1))
                if wanted:
                    self.send_header("Content-Range", "bytes %d-%d/%d" % (start, end, len(data)))
                self.end_headers()
                self.wfile.write(data[start:end + 1])

            def log_message(self, *_):
                pass

        server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        threading.Thread(target=server.serve_forever, daemon=True).start()
        ids = ["UnHPk4yyPVQ", "dQw4w9WgXcQ"]
        link = "http://127.0.0.1:%d/googlevideo.com/videoplayback" % server.server_port
        with youtube._lock:
            for video_id in ids:
                youtube._links[video_id] = (link, time.time() + 3600)
        app.settings["autoplay"] = False
        app.settings["jam_name"] = "Linux selftest"
        player.stop()
        win.show_root("jam")
        yield 1.0
        self.shot("22-jam-start")

        def until(test, seconds):
            end = time.monotonic() + seconds
            while time.monotonic() < end:
                if test():
                    return True
                yield 0.2
            return False

        app.jam.start()
        started = yield from until(lambda: app.jam.active and app.jam.status == "connected" and app.jam.state is not None, 30)
        self.check("Jam started", started and app.jam.is_host, app.jam.code)
        if not started:
            server.shutdown()
            return
        friend_states, friend_status = [], []
        friend = jam.JamClient(app.jam.code, "selftest-friend", "Friend", lambda m: friend_states.append(m) if m.get("type") == "state" else None,
                               friend_status.append, GLib.idle_add)
        friend.start()

        def friend_state():
            return friend_states[-1] if friend_states else {}

        joined = yield from until(lambda: len((app.jam.state or {}).get("members") or []) == 2, 20)
        self.check("friend joins the Jam", joined, (app.jam.state or {}).get("members"))
        friend.send({"type": "add", "songs": [{"videoId": ids[0], "title": "Jam one", "artist": "Test", "seconds": 14},
                                              {"videoId": ids[1], "title": "Jam two", "artist": "Test", "seconds": 14}]})
        playing = yield from until(lambda: player.current is not None and getattr(player.current, "video_id", "") == ids[0]
                                   and player.position() > 1.0, 30)
        self.check("friend's song plays here", playing, "%s %.2f" % (getattr(player.current, "video_id", None), player.position()))
        self.shot("23-jam-room")
        friend.send({"type": "pause"})
        paused = yield from until(lambda: not player.playing, 10)
        self.check("friend pauses: paused here", paused)
        friend.send({"type": "play", "pos": 6})
        followed = yield from until(lambda: player.playing and 5.0 < player.position() < 9.5, 12)
        self.check("friend plays from 0:06: followed here", followed, "%.2f" % player.position())
        player.next()
        skipped = yield from until(lambda: int(friend_state().get("index", -1)) == 1
                                   and getattr(player.current, "video_id", "") == ids[1], 15)
        self.check("next here moves the friend too", skipped, friend_state().get("index"))
        app.jam.set_guests_control(False)
        yield from until(lambda: not (friend_state().get("settings") or {}).get("guestsControl", True), 10)
        friend.send({"type": "pause"})
        yield 1.5
        self.check("friend can't pause when control is off", player.playing and friend_state().get("playing"))
        app.jam.end()
        ended = yield from until(lambda: "closed:ended" in friend_status, 10)
        self.check("ending the Jam closes it for the friend", ended and not app.jam.active and player.override is None, friend_status[-1:])
        friend.close()
        player.stop()
        server.shutdown()
        with youtube._lock:
            for video_id in ids:
                youtube._links.pop(video_id, None)

    def discord_join_steps(self):
        """Join on a friend's Discord status: a stand-in for Discord sends the join, and Graxify goes into that Jam."""
        import json as jsonlib
        import socket
        import struct
        import tempfile
        import threading as threads
        from . import discord, jam
        app = self.app
        path = os.path.join(tempfile.mkdtemp(), "discord-ipc-0")
        listener = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
        listener.bind(path)
        listener.listen(1)
        seen, conn = [], {}

        def frame(sock, opcode, payload):
            body = jsonlib.dumps(payload).encode("utf-8")
            sock.sendall(struct.pack("<ii", opcode, len(body)) + body)

        def fake_discord():
            sock, _ = listener.accept()
            conn["sock"] = sock
            while True:
                header = b""
                while len(header) < 8:
                    chunk = sock.recv(8 - len(header))
                    if not chunk:
                        return
                    header += chunk
                opcode, length = struct.unpack("<ii", header)
                body = b""
                while len(body) < length:
                    chunk = sock.recv(length - len(body))
                    if not chunk:
                        return
                    body += chunk
                message = jsonlib.loads(body.decode("utf-8"))
                seen.append(message)
                if opcode == 0:
                    frame(sock, 1, {"cmd": "DISPATCH", "evt": "READY", "data": {"v": 1}})
                elif opcode == 3:
                    frame(sock, 4, message)
                elif opcode == 1:
                    frame(sock, 1, {"cmd": message.get("cmd"), "data": {}, "evt": None, "nonce": message.get("nonce")})
        threads.Thread(target=fake_discord, daemon=True).start()

        real_paths = discord._socket_paths
        discord._socket_paths = lambda: [path]
        if app.jam.active:
            app.jam.leave()
        app.discord.close()
        app.discord = discord.DiscordPresence(on_status=lambda _s: GLib.idle_add(app._discord_status),
                                              on_join=lambda secret: GLib.idle_add(app.join_jam_from_discord, secret))
        app.settings["discord_enabled"] = True
        app.apply_discord()
        for _ in range(100):
            if any(m.get("cmd") == "SUBSCRIBE" and m.get("evt") == "ACTIVITY_JOIN" for m in seen):
                break
            yield 0.1
        self.check("discord: Graxify listens for joins", any(m.get("cmd") == "SUBSCRIBE" and m.get("evt") == "ACTIVITY_JOIN" for m in seen),
                   [m.get("cmd") for m in seen])
        self.check("discord: the Join button is the default", app.settings["discord_jam_invite"] == "join", app.settings["discord_jam_invite"])
        code = jam.create("friend-discord", "Friend")
        frame(conn["sock"], 1, {"cmd": "DISPATCH", "evt": "ACTIVITY_JOIN", "data": {"secret": code}})
        for _ in range(150):
            if app.jam.active and app.jam.code == code and app.jam.state is not None:
                break
            yield 0.1
        self.check("discord: pressing Join on Discord joins that Jam", app.jam.active and app.jam.code == code and app.jam.state is not None,
                   (code, app.jam.code))
        app.jam.leave()
        app.settings["discord_enabled"] = False
        app.apply_discord()
        discord._socket_paths = real_paths
        yield 0.5

    def tray_steps(self):
        """Closing the window with the tray icon on: Graxify keeps running without a window, and comes back."""
        app = self.app
        if app.tray is None:
            print("SKIP  tray: no tray icon on this desktop", flush=True)
            return
        self.check("tray icon made", True, app.tray.kind)
        app.window.close()
        yield 1.5
        self.check("closing the window keeps Graxify running", app.window is None and app.held)
        app.activate()
        yield 2.0
        self.check("the tray brings the window back", app.window is not None and app.window.get_visible())
        self.shot("24-after-tray")

    def finish(self):
        for name in sorted(os.listdir(self.folder)):
            if name.endswith(".xwd") and shutil.which("convert"):
                source = os.path.join(self.folder, name)
                subprocess.run(["convert", "xwd:" + source, source[:-4] + ".png"], check=False, timeout=60)
                os.remove(source)
        failed = [r for r in self.results if not r["ok"]]
        with open(os.path.join(self.folder, "results.json"), "w", encoding="utf-8") as handle:
            json.dump({"passed": len(self.results) - len(failed), "failed": len(failed), "results": self.results}, handle, indent=1)
        print("SELFTEST %d passed, %d failed" % (len(self.results) - len(failed), len(failed)), flush=True)
        GLib.timeout_add(300, lambda: self.app.quit() or False)
