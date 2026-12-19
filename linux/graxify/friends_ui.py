"""The Friends page of the Linux version: sign in with an emailed code, follow people, mutuals, Blend."""

import time

from gi.repository import GLib, Gtk

from . import account, imports, youtube
from .dialogs import confirm
from .profile_ui import _clickable
from .texts import t, tf
from .views import label, text_button

TASTE_EVERY = 20 * 3600


class FriendsPage:
    """Mixed into the main window."""

    def init_friends(self):
        self.friends = None          # {"following": [...], "followers": [...]}
        self.friends_results = None  # search results, or None
        self.friends_status = ("", False)
        self.friends_search_timer = 0
        self.friends_query = ""
        if self.app.account.signed_in:
            GLib.timeout_add_seconds(3, lambda: self.share_taste(False) and False)

    # ── Talking to the server ──

    def _account_error(self, error):
        if isinstance(error, account.AccountError):
            text = t("err-" + error.code)
            return text if text != "err-" + error.code else t("err-server")
        return t("err-offline")

    def _account_call(self, method, path, body, done, failed=None):
        session = self.app.account
        token = session.token

        def lost(error):
            if isinstance(error, account.AccountError) and error.code == "signed-out" and session.token == token:
                self.sign_out(False)
            if failed is not None:
                failed(error)
            else:
                self.toast(self._account_error(error))
        self.app.in_background(lambda: account.call(method, path, body, token), done, lost)

    def _friends_refresh(self):
        if self.history and self.history[-1][0] == "friends":
            self._rebuild_top()

    def _set_friends_status(self, text, problem=False):
        self.friends_status = (text, problem)
        self._friends_refresh()

    # ── Signing in ──

    def send_code(self, email):
        email = (email or "").strip().lower()
        if not email:
            return
        self._set_friends_status(t("accSending"))
        language = self.app.settings["language"]

        def done(_reply):
            self.app.account.pending_email = email
            self._set_friends_status(tf("accCodeSent", email))
        self.app.in_background(lambda: account.call("POST", "/auth/start", {"email": email, "language": language}),
                               done, lambda error: self._set_friends_status(self._account_error(error), True))

    def verify_code(self, code):
        session = self.app.account
        email = session.pending_email
        if not email:
            return
        self._set_friends_status(t("accChecking"))

        def done(reply):
            session.signed(reply, email)
            self.friends = None
            self.account_me = None
            self.account_views = []
            self.app.backup.last = None
            self.friends_status = ("", False)
            self._friends_refresh()
            self.toast(tf("accWelcome" if reply.get("created") else "accSignedIn", session.handle))
            self.restore_library()
            self.share_taste(True)
        self.app.in_background(lambda: account.call("POST", "/auth/verify", {"email": email, "code": code or ""}),
                               done, lambda error: self._set_friends_status(self._account_error(error), True))

    def sign_out(self, tell_server=True):
        session = self.app.account
        token = session.token
        if tell_server and token:
            self.app.in_background(lambda: account.call("POST", "/auth/logout", None, token), lambda _r: None, lambda _e: None)
        session.forget()
        self.app.backup.last = None
        self.app.backup.updated = None
        self.account_me = None
        self.account_views = []
        self.friends = None
        self.friends_results = None
        self._friends_refresh()

    # ── People ──

    def load_friends(self):
        def done(reply):
            self.friends = reply
            self._friends_refresh()
        self._account_call("GET", "/friends", None, done, lambda error: self._set_friends_status(self._account_error(error), True))

    def _friends_search_soon(self, query):
        self.friends_query = query
        if self.friends_search_timer:
            GLib.source_remove(self.friends_search_timer)
        self.friends_search_timer = GLib.timeout_add(450, self._friends_search)

    def _friends_search(self):
        self.friends_search_timer = 0
        query = self.friends_query.lstrip("@")
        if len(query) < 2:
            self.friends_results = None
            self._friends_refresh()
            return False

        def done(reply):
            if self.friends_query.lstrip("@") == query:
                self.friends_results = reply.get("users") or []
                self._friends_refresh()
        self._account_call("GET", "/users?q=" + account.quote(query), None, done)
        return False

    def follow(self, handle, on):
        def done(_reply):
            self.friends_results = None
            self.friends_query = ""
            self.load_friends()
        self._account_call("POST" if on else "DELETE", "/follow/" + account.quote(handle), None, done)

    def save_profile(self, name, handle):
        session = self.app.account

        def done(reply):
            session.name, session.handle = reply.get("name", ""), reply.get("handle", "")
            session.save()
            self._friends_refresh()
            self.toast(t("accSaved"))
        self._account_call("PATCH", "/me", {"name": name, "handle": handle.lstrip("@")}, done)

    def delete_account(self):
        if not confirm(self, t("accDeleteTitle"), t("accDeleteMessage"), t("accDelete")):
            return

        def done(_reply):
            self.app.account.email = ""
            self.sign_out(False)
            self.toast(t("accDeleted"))
        self._account_call("DELETE", "/me", None, done)

    # ── Taste and Blend ──

    def share_taste(self, now):
        session = self.app.account
        if not session.signed_in or (not now and time.time() - session.taste_shared < TASTE_EVERY):
            return
        songs = account.taste_songs(self.app)
        if not songs and not now:
            return
        session.taste_shared = time.time()

        def done(reply):
            if now:
                self.toast(tf("accTasteShared", reply.get("songs", 0)))
        self._account_call("PUT", "/me/taste", {"songs": songs}, done,
                           (lambda error: self.toast(self._account_error(error))) if now else (lambda _e: None))

    def make_blend(self, handle):
        if self.importing:
            self.toast(t("importBusy"))
            return
        session = self.app.account
        token = session.token
        mine = account.taste_songs(self.app)
        self.toast(tf("accBlendMaking", "@" + handle))

        def work():
            if mine:
                account.call("PUT", "/me/taste", {"songs": mine}, token)
            return account.call("GET", "/blend/" + account.quote(handle), None, token)

        def done(reply):
            session.taste_shared = time.time()
            them = (reply.get("with") or {}).get("name", handle)
            wanted = account.blend_wanted(reply)
            if not wanted:
                self.toast(tf("accBlendEmpty", them))
                return
            name = tf("accBlendName", session.name, them)
            self.importing = True
            library_tracks = list(self.app.library.tracks)

            def made(results):
                self.importing = False
                paths = []
                for track in results:
                    if track is None:
                        continue
                    if youtube.is_youtube(track):
                        track = self.app.remember_youtube(track)
                    if track.path not in paths:
                        paths.append(track.path)
                if not paths:
                    self.toast(t("importNothing"))
                    return
                playlist = next((p for p in self.settings.playlists if p["name"] == name), None)
                if playlist is None:
                    playlist = self.settings.create_playlist(name, paths)
                else:
                    self.settings.set_playlist_paths(playlist["id"], paths)
                self.refresh_playlists()
                self.open_playlist(playlist["id"])
                self.toast(tf("accBlendDone", them, reply.get("score", 0)))
            self.app.in_background(lambda: imports.match(wanted, library_tracks), made, self._import_failed)

        def failed(error):
            if isinstance(error, account.AccountError) and error.code == "signed-out":
                self.sign_out(False)
            self.toast(self._account_error(error))
        self.app.in_background(work, done, failed)

    # ── The page ──

    def _friends_page(self):
        session = self.app.account
        if not session.signed_in:
            return self._friends_sign_in()
        if self.friends is None:
            self.load_friends()
        if self.account_me is None:
            self.load_me()
        heading = self._root_heading(t("accPage"), tf("accSignedIn", session.handle))
        if self.account_views:
            return self._page(heading, self._account_view_page())
        body = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=0)
        main = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=6)
        main.set_margin_start(24)
        main.set_margin_end(12)
        search = Gtk.SearchEntry()
        search.set_placeholder_text(t("accSearchHint"))
        search.set_text(self.friends_query)
        search.connect("search-changed", lambda entry: self._friends_search_soon(entry.get_text().strip()))
        main.pack_start(search, False, False, 0)
        status, problem = self.friends_status
        if status:
            main.pack_start(label(status, "gx-muted" + (" gx-error" if problem else ""), wrap=True), False, False, 4)
        people = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=2)
        if self.friends_results is not None:
            people.pack_start(label(t("accResults"), "gx-sidebar-heading"), False, False, 8)
            if not self.friends_results:
                people.pack_start(label(t("accNobody"), "gx-muted"), False, False, 0)
            for user in self.friends_results:
                people.pack_start(self._person_row(user, None), False, False, 0)
        following = (self.friends or {}).get("following") or []
        followers = (self.friends or {}).get("followers") or []
        people.pack_start(label(tf("accFollowing", len(following)), "gx-sidebar-heading"), False, False, 8)
        if not following:
            people.pack_start(label(t("accNoneYet"), "gx-muted", wrap=True), False, False, 0)
        for user in following:
            people.pack_start(self._person_row(user, True), False, False, 0)
        people.pack_start(label(tf("accFollowers", len(followers)), "gx-sidebar-heading"), False, False, 8)
        for user in followers:
            people.pack_start(self._person_row(user, False), False, False, 0)
        scroller = Gtk.ScrolledWindow()
        scroller.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        scroller.add(people)
        scroller.set_hexpand(True)
        main.set_hexpand(True)
        main.pack_start(scroller, True, True, 0)
        body.pack_start(main, True, True, 0)
        body.pack_start(self._friends_profile(), False, False, 0)
        page = self._page(heading, body)
        GLib.idle_add(lambda: search.grab_focus_without_selecting() and False if self.friends_query else False)
        return page

    def _person_row(self, user, following, self_row=False, in_view=False):
        handle = user.get("handle", "")
        mutual = bool(user.get("mutual"))
        follow = self.follow_from_view if in_view else self.follow
        row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        row.get_style_context().add_class("gx-card")
        who = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=10)
        who.pack_start(self.avatar(handle, user.get("name", ""), user.get("photo"), 36), False, False, 0)
        names = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=0)
        top = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        top.pack_start(label(user.get("name", "")), False, False, 0)
        if mutual:
            top.pack_start(label(t("accMutual"), "gx-tag"), False, False, 0)
        names.pack_start(top, False, False, 0)
        names.pack_start(label("@" + handle + (" · " + t("prYou") if self_row else ""), "gx-muted gx-small"), False, False, 0)
        who.pack_start(names, True, True, 0)
        row.pack_start(_clickable(who, lambda: self.open_profile(handle)), True, True, 0)
        if self_row:
            return row
        if mutual:
            row.pack_start(text_button(t("accBlend"), lambda: self.make_blend(handle), "gx-accent-button"), False, False, 0)
        if following is None:
            row.pack_start(text_button(t("accFollow"), lambda: follow(handle, True)), False, False, 0)
        elif following or mutual:
            row.pack_start(text_button(t("accUnfollow"), lambda: follow(handle, False)), False, False, 0)
        else:
            row.pack_start(text_button(t("accFollowBack"), lambda: follow(handle, True)), False, False, 0)
        return row

    @staticmethod
    def _narrow(widget, chars=34):
        """A wrapping text asks for its whole line's width unless told otherwise; this keeps columns narrow."""
        widget.set_max_width_chars(chars)
        widget.set_width_chars(min(chars, 20))
        return widget

    def _friends_profile(self):
        session = self.app.account
        side = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=6)
        side.set_size_request(280, -1)
        side.set_hexpand(False)
        side.set_margin_end(24)
        side.get_style_context().add_class("gx-card")
        side.pack_start(self._my_profile_top(), False, False, 0)
        side.pack_start(label(t("accProfile"), "gx-sidebar-heading"), False, False, 8)
        side.pack_start(label(t("accName"), "gx-muted gx-small"), False, False, 0)
        name = Gtk.Entry()
        name.set_max_length(40)
        name.set_text(session.name)
        side.pack_start(name, False, False, 0)
        side.pack_start(label(t("accHandle"), "gx-muted gx-small"), False, False, 0)
        handle = Gtk.Entry()
        handle.set_max_length(20)
        handle.set_text(session.handle)
        side.pack_start(handle, False, False, 0)
        save = text_button(t("accSave"), lambda: self.save_profile(name.get_text().strip(), handle.get_text().strip()))
        save.set_halign(Gtk.Align.START)
        side.pack_start(save, False, False, 0)
        side.pack_start(label(session.email, "gx-small"), False, False, 8)
        side.pack_start(self._narrow(label(t("accOnlyYou"), "gx-muted gx-small", wrap=True)), False, False, 0)
        side.pack_start(self._my_profile_library(), False, False, 0)
        side.pack_start(label(t("accTaste"), "gx-sidebar-heading"), False, False, 8)
        side.pack_start(self._narrow(label(t("accTasteInfo"), "gx-muted gx-small", wrap=True)), False, False, 0)
        share = text_button(t("accTasteShare"), lambda: self.share_taste(True))
        share.set_halign(Gtk.Align.START)
        side.pack_start(share, False, False, 0)
        end = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        end.pack_start(text_button(t("accSignOut"), lambda: self.sign_out(True)), False, False, 0)
        end.pack_start(text_button(t("accDelete"), self.delete_account), False, False, 0)
        side.pack_start(end, False, False, 14)
        scroller = Gtk.ScrolledWindow()
        scroller.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        scroller.set_propagate_natural_width(True)
        scroller.set_margin_end(24)
        side.set_margin_end(0)
        scroller.add(side)
        return scroller

    def _friends_sign_in(self):
        session = self.app.account
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=10)
        box.set_halign(Gtk.Align.CENTER)
        box.set_valign(Gtk.Align.CENTER)
        box.set_size_request(440, -1)
        box.pack_start(label(t("accEyebrow"), "gx-sidebar-heading"), False, False, 0)
        box.pack_start(label(t("accPage"), "gx-root-title"), False, False, 0)
        box.pack_start(self._narrow(label(t("accIntro"), "gx-muted", wrap=True), 56), False, False, 6)
        box.pack_start(label(t("accEmail"), "gx-muted gx-small"), False, False, 0)
        email = Gtk.Entry()
        email.set_input_purpose(Gtk.InputPurpose.EMAIL)
        email.set_text(session.pending_email or session.email)
        email.set_sensitive(session.pending_email is None)
        box.pack_start(email, False, False, 0)
        if session.pending_email is None:
            email.connect("activate", lambda entry: self.send_code(entry.get_text()))
            box.pack_start(text_button(t("accSendCode"), lambda: self.send_code(email.get_text()), "gx-accent-button",
                                       "mail-send-symbolic"), False, False, 4)
        else:
            box.pack_start(label(t("accCode"), "gx-muted gx-small"), False, False, 0)
            row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
            code = Gtk.Entry()
            code.set_max_length(6)
            code.set_input_purpose(Gtk.InputPurpose.DIGITS)
            code.connect("activate", lambda entry: self.verify_code(entry.get_text()))
            row.pack_start(code, True, True, 0)
            row.pack_start(text_button(t("accSignIn"), lambda: self.verify_code(code.get_text()), "gx-accent-button"), False, False, 0)
            box.pack_start(row, False, False, 0)
            links = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
            links.pack_start(text_button(t("accResend"), lambda: self.send_code(session.pending_email)), False, False, 0)

            def other():
                session.pending_email = None
                self._set_friends_status("")
            links.pack_start(text_button(t("accOtherEmail"), other), False, False, 0)
            box.pack_start(links, False, False, 0)
            GLib.idle_add(lambda: code.grab_focus() and False)
        status, problem = self.friends_status
        if status:
            box.pack_start(label(status, "gx-muted" + (" gx-error" if problem else ""), wrap=True), False, False, 8)
        outer = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        outer.pack_start(box, True, True, 0)
        return outer
