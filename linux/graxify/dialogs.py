"""Settings window, equalizer panel and small question dialogs."""

import os

import gi

gi.require_version("Gtk", "3.0")
from gi.repository import Gdk, Gio, GLib, Gtk  # noqa: E402

from . import DISCORD_APP_ID, PROJECT_URL, VERSION  # noqa: E402
from .discord import valid_client_id  # noqa: E402
from .library import in_folder  # noqa: E402
from .player import EQ_FREQUENCIES, EQ_PRESETS, PRESET_VALUES  # noqa: E402
from .texts import t, tf  # noqa: E402
from .views import label, text_button  # noqa: E402


def ask_text(parent, title, message, initial, confirm):
    """Returns the entered text, or None when cancelled."""
    dialog = Gtk.Dialog(title=title, transient_for=parent, modal=True, use_header_bar=False)
    dialog.add_button(t("cancel"), Gtk.ResponseType.CANCEL)
    ok = dialog.add_button(confirm, Gtk.ResponseType.OK)
    ok.get_style_context().add_class("suggested-action")
    dialog.set_default_response(Gtk.ResponseType.OK)
    box = dialog.get_content_area()
    box.set_spacing(10)
    box.set_border_width(16)
    if message:
        box.pack_start(label(message, wrap=True), False, False, 0)
    entry = Gtk.Entry()
    entry.set_text(initial or "")
    entry.set_activates_default(True)
    entry.set_width_chars(36)
    box.pack_start(entry, False, False, 0)

    def changed(*_):
        ok.set_sensitive(bool(entry.get_text().strip()))
    entry.connect("changed", changed)
    changed()
    dialog.show_all()
    entry.grab_focus()
    response = dialog.run()
    text = entry.get_text().strip()
    dialog.destroy()
    return text if response == Gtk.ResponseType.OK and text else None


def confirm(parent, title, message, action, destructive=True, check=None):
    """Asks a yes/no question. With check (a label), returns (answer, checked)."""
    dialog = Gtk.MessageDialog(transient_for=parent, modal=True, message_type=Gtk.MessageType.QUESTION,
                               buttons=Gtk.ButtonsType.NONE, text=title)
    dialog.format_secondary_text(message)
    dialog.add_button(t("cancel"), Gtk.ResponseType.CANCEL)
    button = dialog.add_button(action, Gtk.ResponseType.OK)
    button.get_style_context().add_class("destructive-action" if destructive else "suggested-action")
    box = None
    if check:
        box = Gtk.CheckButton(label=check)
        dialog.get_message_area().pack_start(box, False, False, 0)
        box.show()
    answer = dialog.run() == Gtk.ResponseType.OK
    checked = box.get_active() if box is not None else False
    dialog.destroy()
    return (answer, checked) if check else answer


def open_location(path_or_url):
    uri = path_or_url if "://" in path_or_url else GLib.filename_to_uri(path_or_url, None)
    try:
        Gio.AppInfo.launch_default_for_uri(uri, None)
    except GLib.Error:
        pass


# ───────────────────────────── Equalizer ─────────────────────────────

class EqualizerPanel(Gtk.Popover):
    def __init__(self, win, relative_to):
        super().__init__(relative_to=relative_to)
        self.win = win
        self.settings = win.settings
        self.updating = False
        self.get_style_context().add_class("gx-eq")
        outer = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=12)
        outer.set_border_width(16)

        top = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=10)
        top.pack_start(label(t("equalizer"), "gx-section-title"), False, False, 0)
        self.switch = Gtk.Switch()
        self.switch.set_valign(Gtk.Align.CENTER)
        self.switch.set_active(bool(self.settings["eq_enabled"]))
        self.switch.connect("notify::active", self._toggled)
        top.pack_start(self.switch, False, False, 0)
        top.pack_start(Gtk.Box(), True, True, 0)
        self.presets = Gtk.ComboBoxText()
        self.presets.append("custom", t("presetCustom"))
        for key, _values in EQ_PRESETS:
            self.presets.append(key, t("preset_" + key))
        self.presets.connect("changed", self._preset)
        top.pack_start(self.presets, False, False, 0)
        top.pack_start(text_button(t("eqReset"), self._reset), False, False, 0)
        outer.pack_start(top, False, False, 0)

        if not win.player.has_equalizer:
            outer.pack_start(label(t("eqMissing"), "gx-muted", wrap=True), False, False, 0)

        bands = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=4)
        self.scales = []
        self.values = []
        names = [t("preamp")] + [("%d kHz" % (f // 1000)) if f >= 1000 else ("%d Hz" % f) for f in EQ_FREQUENCIES]
        for number, name in enumerate(names):
            column = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=4)
            value = label("", "gx-small", xalign=0.5, ellipsize=False)
            scale = Gtk.Scale.new_with_range(Gtk.Orientation.VERTICAL, -12, 12, 0.5)
            scale.set_inverted(True)
            scale.set_draw_value(False)
            scale.set_size_request(-1, 190)
            scale.add_mark(0, Gtk.PositionType.LEFT, None)
            scale.connect("value-changed", self._moved, number)
            column.pack_start(value, False, False, 0)
            column.pack_start(scale, True, True, 0)
            column.pack_start(label(name, "gx-small gx-muted", xalign=0.5, ellipsize=False), False, False, 0)
            column.set_size_request(52, -1)
            bands.pack_start(column, False, False, 0)
            if number == 0:
                bands.pack_start(Gtk.Separator(orientation=Gtk.Orientation.VERTICAL), False, False, 6)
            self.scales.append(scale)
            self.values.append(value)
        outer.pack_start(bands, False, False, 0)
        outer.pack_start(label(t("eqHint"), "gx-small gx-muted", wrap=True), False, False, 0)
        self.add(outer)
        self.load()

    def load(self):
        self.updating = True
        self.switch.set_active(bool(self.settings["eq_enabled"]))
        values = [float(self.settings["eq_preamp"])] + [float(v) for v in self.settings["eq_bands"]]
        for scale, value_label, value in zip(self.scales, self.values, values):
            scale.set_value(value)
            value_label.set_text("%+.1f" % value if value else "0")
        preset = self.settings["eq_preset"]
        self.presets.set_active_id(preset if preset in PRESET_VALUES else "custom")
        self.updating = False

    def _apply(self):
        self.win.player.apply_equalizer()
        self.win.update_eq_button()

    def _toggled(self, switch, _param):
        if self.updating:
            return
        self.settings["eq_enabled"] = switch.get_active()
        self._apply()

    def _preset(self, combo):
        if self.updating:
            return
        key = combo.get_active_id()
        if key not in PRESET_VALUES:
            return
        self.settings["eq_preset"] = key
        self.settings["eq_bands"] = [float(v) for v in PRESET_VALUES[key]]
        self.settings["eq_enabled"] = True
        self.load()
        self._apply()

    def _moved(self, scale, number):
        value = round(scale.get_value() * 2) / 2.0
        self.values[number].set_text("%+.1f" % value if value else "0")
        if self.updating:
            return
        if number == 0:
            self.settings["eq_preamp"] = value
        else:
            bands = list(self.settings["eq_bands"])
            bands[number - 1] = value
            self.settings["eq_bands"] = bands
            self.settings["eq_preset"] = "custom"
            self.updating = True
            self.presets.set_active_id("custom")
            self.updating = False
        if not self.settings["eq_enabled"]:
            self.settings["eq_enabled"] = True
            self.updating = True
            self.switch.set_active(True)
            self.updating = False
        self._apply()

    def _reset(self):
        self.settings["eq_bands"] = [0.0] * 10
        self.settings["eq_preamp"] = 0.0
        self.settings["eq_preset"] = "flat"
        self.load()
        self._apply()


# ───────────────────────────── Settings ─────────────────────────────

class SettingsWindow(Gtk.Window):
    def __init__(self, win):
        super().__init__(title=t("settings"), transient_for=win, destroy_with_parent=True)
        self.win = win
        self.app = win.app
        self.settings = win.settings
        self.set_default_size(760, 720)
        self.set_type_hint(Gdk.WindowTypeHint.DIALOG)
        self.get_style_context().add_class("gx-settings")
        header = Gtk.HeaderBar(title=t("settings"), show_close_button=True)
        self.set_titlebar(header)
        self.scroller = Gtk.ScrolledWindow()
        self.scroller.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        self.add(self.scroller)
        self.connect("key-press-event", self._key)
        self.refresh()

    def _key(self, _widget, event):
        if event.keyval == Gdk.KEY_Escape:
            self.close()
            return True
        if event.keyval == Gdk.KEY_comma and event.state & Gdk.ModifierType.CONTROL_MASK:
            self.close()
            return True
        return False

    def refresh(self):
        adjustment = self.scroller.get_vadjustment()
        position = adjustment.get_value()
        child = self.scroller.get_child()
        if child is not None:
            child.destroy()
        page = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=6)
        page.set_border_width(22)
        self._general(page)
        self._folders(page)
        self._playback(page)
        self._discord(page)
        self._about(page)
        self.scroller.add(page)
        page.show_all()
        GLib.idle_add(lambda: adjustment.set_value(position) and False)

    # Helpers

    def _heading(self, page, text):
        heading = label(text, "gx-settings-heading")
        heading.set_margin_top(14)
        page.pack_start(heading, False, False, 0)

    def _row(self, page, title, hint=None, control=None, below=None):
        card = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=14)
        card.get_style_context().add_class("gx-card")
        text = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=3)
        text.pack_start(label(title, wrap=True), False, False, 0)
        if hint:
            text.pack_start(label(hint, "gx-small gx-muted", wrap=True), False, False, 0)
        if below is not None:
            text.pack_start(below, False, False, 4)
        card.pack_start(text, True, True, 0)
        if control is not None:
            control.set_valign(Gtk.Align.CENTER)
            card.pack_start(control, False, False, 0)
        page.pack_start(card, False, False, 0)
        return card

    def _close_to_tray(self, value):
        self.settings["close_to_tray"] = value
        self.app.apply_tray()

    def _switch(self, active, callback):
        switch = Gtk.Switch()
        switch.set_active(bool(active))
        switch.connect("notify::active", lambda s, _p: callback(s.get_active()))
        return switch

    def _combo(self, options, active, callback):
        combo = Gtk.ComboBoxText()
        for key, text in options:
            combo.append(key, text)
        combo.set_active_id(active)
        combo.connect("changed", lambda c: callback(c.get_active_id()))
        return combo

    # Sections

    def _general(self, page):
        self._heading(page, t("settingsGeneral"))
        self._row(page, t("settingsLanguage"), t("settingsLanguageHint"),
                  self._combo([("en", "English"), ("id", "Bahasa Indonesia")], self.settings["language"], self._language))

    def _language(self, value):
        if value and value != self.settings["language"]:
            self.settings["language"] = value
            GLib.idle_add(self.app.change_language)

    def _folders(self, page):
        self._heading(page, t("settingsFolders"))
        folders = self.settings["folders"]
        tracks = self.app.library.tracks
        if not folders:
            self._row(page, t("settingsNoFolders"), t("settingsFoldersHint"))
        for folder in folders:
            count = sum(1 for track in tracks if in_folder(track.path, folder))
            buttons = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=6)
            buttons.pack_start(text_button(t("open"), lambda f=folder: open_location(f)), False, False, 0)
            buttons.pack_start(text_button(t("remove"), lambda f=folder: self.win.confirm_remove_folder(f, self)), False, False, 0)
            exists = os.path.isdir(folder)
            hint = tf("songCount", count) if exists else t("folderMissing")
            self._row(page, folder, hint, buttons)
        actions = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        actions.set_margin_top(4)
        actions.pack_start(text_button(t("addFolder"), lambda: self.win.choose_folder(self), "suggested-action", "folder-new-symbolic"), False, False, 0)
        rescan = text_button(t("scanning") if self.app.scanning else t("rescan"), self.app.rescan, icon="view-refresh-symbolic")
        rescan.set_sensitive(not self.app.scanning and bool(folders))
        actions.pack_start(rescan, False, False, 0)
        page.pack_start(actions, False, False, 0)

    def _playback(self, page):
        self._heading(page, t("settingsPlayback"))
        self._row(page, t("settingsOutput"), t("settingsOutputHint"))
        self._row(page, "ReplayGain", t("settingsReplayGainHint"),
                  self._combo([("off", t("rgOff")), ("track", t("rgTrack")), ("album", t("rgAlbum"))],
                              self.settings["replaygain"], self._replaygain))
        self._row(page, t("settingsGapless"), t("settingsGaplessHint"),
                  self._switch(self.settings["gapless"], lambda v: self.settings.__setitem__("gapless", v)))
        self._row(page, t("equalizer"), t("settingsEqHint"), text_button(t("settingsOpenEq"), self._open_eq))
        self._row(page, t("autoplay"), t("autoplayHint"),
                  self._switch(self.settings["autoplay"], lambda v: self.settings.__setitem__("autoplay", v)))
        self._row(page, t("settingsCloseToTray"), t("settingsCloseToTrayHint"),
                  self._switch(self.settings["close_to_tray"], self._close_to_tray))

    def _replaygain(self, value):
        self.settings["replaygain"] = value
        self.win.player.apply_equalizer()

    def _open_eq(self):
        self.close()
        GLib.idle_add(lambda: self.win.show_equalizer() and False)

    def _discord(self, page):
        self._heading(page, "DISCORD")
        status = self.app.discord_status_text()
        self._row(page, t("settingsDiscordShow"), status,
                  self._switch(self.settings["discord_enabled"], self._discord_enabled))
        self._row(page, t("settingsCovers"), t("settingsCoversHint"),
                  self._switch(self.settings["discord_covers"], lambda v: self._discord_setting("discord_covers", v)))
        self._row(page, t("settingsDiscordButtons"), t("settingsDiscordButtonsHint"),
                  self._switch(self.settings["discord_buttons"], lambda v: self._discord_setting("discord_buttons", v)))
        self._row(page, t("jamDiscordInvite"), t("jamDiscordInviteHint"),
                  self._combo([("join", t("jamDiscordButton")), ("link", t("jamDiscordLink")), ("off", t("rgOff"))],
                              self.settings["discord_jam_invite"], lambda v: self._discord_setting("discord_jam_invite", v)))
        custom = self.settings["discord_app_id"]
        buttons = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=6)
        buttons.pack_start(text_button(t("change"), self._change_app_id), False, False, 0)
        if custom:
            buttons.pack_start(text_button(t("useBuiltIn"), lambda: self._set_app_id("")), False, False, 0)
        self._row(page, t("settingsAppId"), (custom or DISCORD_APP_ID) + ("" if custom else "  (" + t("builtIn") + ")"), buttons)

    def _discord_enabled(self, value):
        self.settings["discord_enabled"] = value
        self.app.apply_discord()

    def _discord_setting(self, key, value):
        self.settings[key] = value
        self.app.update_discord(force=True)

    def _change_app_id(self):
        while True:
            text = ask_text(self, t("settingsAppId"), t("appIdPrompt"), self.settings["discord_app_id"] or DISCORD_APP_ID, t("save"))
            if text is None:
                return
            if valid_client_id(text):
                self._set_app_id("" if text == DISCORD_APP_ID else text)
                return
            self.win.toast(t("appIdInvalid"))

    def _set_app_id(self, value):
        self.settings["discord_app_id"] = value
        self.app.apply_discord()
        self.refresh()

    def _about(self, page):
        self._heading(page, t("settingsAbout"))
        self._row(page, "Graxify " + VERSION + " " + t("forLinux"), t("aboutHint"),
                  text_button("GitHub", lambda: open_location(PROJECT_URL), icon="web-browser-symbolic"))
        where = self.app.paths.data + ("  (" + t("portable") + ")" if self.app.paths.portable else "")
        self._row(page, t("settingsData"), where, text_button(t("open"), lambda: open_location(self.app.paths.data)))
