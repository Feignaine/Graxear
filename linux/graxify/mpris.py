"""MPRIS: lets the desktop (media keys, GNOME / KDE media controls, headset buttons, playerctl) control Graxify."""

import threading

from gi.repository import Gio, GLib

BUS_NAME = "org.mpris.MediaPlayer2.graxify"
OBJECT_PATH = "/org/mpris/MediaPlayer2"

INTERFACE_XML = """
<node>
  <interface name="org.mpris.MediaPlayer2">
    <method name="Raise"/>
    <method name="Quit"/>
    <property name="CanQuit" type="b" access="read"/>
    <property name="CanRaise" type="b" access="read"/>
    <property name="HasTrackList" type="b" access="read"/>
    <property name="Identity" type="s" access="read"/>
    <property name="DesktopEntry" type="s" access="read"/>
    <property name="SupportedUriSchemes" type="as" access="read"/>
    <property name="SupportedMimeTypes" type="as" access="read"/>
  </interface>
  <interface name="org.mpris.MediaPlayer2.Player">
    <method name="Next"/>
    <method name="Previous"/>
    <method name="Pause"/>
    <method name="PlayPause"/>
    <method name="Stop"/>
    <method name="Play"/>
    <method name="Seek"><arg direction="in" name="Offset" type="x"/></method>
    <method name="SetPosition"><arg direction="in" name="TrackId" type="o"/><arg direction="in" name="Position" type="x"/></method>
    <method name="OpenUri"><arg direction="in" name="Uri" type="s"/></method>
    <signal name="Seeked"><arg name="Position" type="x"/></signal>
    <property name="PlaybackStatus" type="s" access="read"/>
    <property name="LoopStatus" type="s" access="readwrite"/>
    <property name="Rate" type="d" access="readwrite"/>
    <property name="Shuffle" type="b" access="readwrite"/>
    <property name="Metadata" type="a{sv}" access="read"/>
    <property name="Volume" type="d" access="readwrite"/>
    <property name="Position" type="x" access="read"/>
    <property name="MinimumRate" type="d" access="read"/>
    <property name="MaximumRate" type="d" access="read"/>
    <property name="CanGoNext" type="b" access="read"/>
    <property name="CanGoPrevious" type="b" access="read"/>
    <property name="CanPlay" type="b" access="read"/>
    <property name="CanPause" type="b" access="read"/>
    <property name="CanSeek" type="b" access="read"/>
    <property name="CanControl" type="b" access="read"/>
  </interface>
</node>
"""

ROOT = "org.mpris.MediaPlayer2"
PLAYER = "org.mpris.MediaPlayer2.Player"


class Mpris:
    def __init__(self, app, player, covers, desktop_id):
        self.app = app
        self.player = player
        self.covers = covers
        self.desktop_id = desktop_id
        self.connection = None
        self.registrations = []
        self.art = {}
        self.last = {}
        self.owner = Gio.bus_own_name(Gio.BusType.SESSION, BUS_NAME, Gio.BusNameOwnerFlags.DO_NOT_QUEUE,
                                      self._on_bus, None, None)
        player.connect("track-changed", lambda *_: self.changed())
        player.connect("state-changed", lambda *_: self.changed())
        player.connect("queue-changed", lambda *_: self.changed())
        player.connect("seeked", self._on_seeked)

    def _on_bus(self, connection, _name):
        self.connection = connection
        info = Gio.DBusNodeInfo.new_for_xml(INTERFACE_XML)
        for interface in info.interfaces:
            self.registrations.append(connection.register_object(
                OBJECT_PATH, interface, self._on_call, self._on_get, self._on_set))

    def close(self):
        if self.connection is not None:
            for registration in self.registrations:
                self.connection.unregister_object(registration)
        Gio.bus_unown_name(self.owner)

    # ── Values ──

    def _track_id(self):
        return "/io/github/feignaine/graxify/track/%d" % max(self.player.index, 0)

    def _metadata(self):
        track = self.player.current
        if track is None:
            return {"mpris:trackid": GLib.Variant("o", "/org/mpris/MediaPlayer2/TrackList/NoTrack")}
        album_artist = track.album_artist or track.artist
        data = {
            "mpris:trackid": GLib.Variant("o", self._track_id()),
            "mpris:length": GLib.Variant("x", int(self.player.duration() * 1000000)),
            "xesam:title": GLib.Variant("s", track.name),
            "xesam:album": GLib.Variant("s", track.album or ""),
            "xesam:artist": GLib.Variant("as", [track.artist] if track.artist else []),
            "xesam:albumArtist": GLib.Variant("as", [album_artist] if album_artist else []),
            "xesam:url": GLib.Variant("s", track.uri),
        }
        if track.track:
            data["xesam:trackNumber"] = GLib.Variant("i", track.track)
        if track.genre:
            data["xesam:genre"] = GLib.Variant("as", [track.genre])
        art = self.art.get(track.path)
        if art is None and track.path not in self.art:
            self.art[track.path] = ""
            threading.Thread(target=self._find_art, args=(track,), daemon=True).start()
        elif art:
            data["mpris:artUrl"] = GLib.Variant("s", GLib.filename_to_uri(art, None))
        return data

    def _find_art(self, track):
        path = self.covers.art_file(track) or ""
        self.art[track.path] = path
        if path:
            GLib.idle_add(self.changed)

    def _status(self):
        if self.player.current is None:
            return "Stopped"
        return "Playing" if self.player.playing else "Paused"

    def _loop(self):
        return {"off": "None", "all": "Playlist", "one": "Track"}[self.player.repeat]

    def _property(self, interface, name):
        player = self.player
        has = player.current is not None
        if interface == ROOT:
            return {
                "CanQuit": GLib.Variant("b", True),
                "CanRaise": GLib.Variant("b", True),
                "HasTrackList": GLib.Variant("b", False),
                "Identity": GLib.Variant("s", "Graxify"),
                "DesktopEntry": GLib.Variant("s", self.desktop_id),
                "SupportedUriSchemes": GLib.Variant("as", ["file"]),
                "SupportedMimeTypes": GLib.Variant("as", ["audio/flac", "audio/mpeg", "audio/mp4", "audio/ogg", "audio/x-wav", "audio/opus"]),
            }.get(name)
        return {
            "PlaybackStatus": GLib.Variant("s", self._status()),
            "LoopStatus": GLib.Variant("s", self._loop()),
            "Rate": GLib.Variant("d", 1.0),
            "Shuffle": GLib.Variant("b", player.shuffle),
            "Metadata": GLib.Variant("a{sv}", self._metadata()),
            "Volume": GLib.Variant("d", float(player.settings["volume"])),
            "Position": GLib.Variant("x", int(player.position() * 1000000)),
            "MinimumRate": GLib.Variant("d", 1.0),
            "MaximumRate": GLib.Variant("d", 1.0),
            "CanGoNext": GLib.Variant("b", has),
            "CanGoPrevious": GLib.Variant("b", has),
            "CanPlay": GLib.Variant("b", has),
            "CanPause": GLib.Variant("b", has),
            "CanSeek": GLib.Variant("b", has),
            "CanControl": GLib.Variant("b", True),
        }.get(name)

    # ── D-Bus callbacks ──

    def _on_get(self, _connection, _sender, _path, interface, name):
        return self._property(interface, name)

    def _on_set(self, _connection, _sender, _path, _interface, name, value):
        value = value.unpack()
        if name == "LoopStatus":
            self.player.set_repeat({"None": "off", "Playlist": "all", "Track": "one"}.get(value, "off"))
        elif name == "Shuffle":
            self.player.set_shuffle(bool(value))
        elif name == "Volume":
            self.app.set_volume(max(0.0, min(1.0, float(value))))
        self.changed()
        return True

    def _on_call(self, _connection, _sender, _path, _interface, method, parameters, invocation):
        player = self.player
        if method == "Raise":
            self.app.present()
        elif method == "Quit":
            self.app.quit()
        elif method == "Next":
            player.next()
        elif method == "Previous":
            player.previous()
        elif method == "Pause":
            player.pause()
        elif method == "Play":
            player.play()
        elif method == "PlayPause":
            player.toggle()
        elif method == "Stop":
            player.pause()
            player.seek(0)
        elif method == "Seek":
            offset = parameters.unpack()[0] / 1000000.0
            target = player.position() + offset
            if target > player.duration():
                player.next()
            else:
                player.seek(max(0.0, target))
        elif method == "SetPosition":
            track_id, position = parameters.unpack()
            if track_id == self._track_id() and 0 <= position <= player.duration() * 1000000:
                player.seek(position / 1000000.0)
        elif method == "OpenUri":
            self.app.open_uri(parameters.unpack()[0])
        invocation.return_value(None)

    def _on_seeked(self, _player, seconds):
        if self.connection is not None:
            self.connection.emit_signal(None, OBJECT_PATH, PLAYER, "Seeked", GLib.Variant("(x)", (int(seconds * 1000000),)))

    def changed(self):
        if self.connection is None:
            return False
        changes = {}
        for name in ("PlaybackStatus", "LoopStatus", "Shuffle", "Metadata", "Volume", "CanGoNext", "CanGoPrevious",
                     "CanPlay", "CanPause", "CanSeek"):
            value = self._property(PLAYER, name)
            if self.last.get(name) != value:
                self.last[name] = value
                changes[name] = value
        if changes:
            self.connection.emit_signal(
                None, OBJECT_PATH, "org.freedesktop.DBus.Properties", "PropertiesChanged",
                GLib.Variant("(sa{sv}as)", (PLAYER, changes, [])))
        return False
