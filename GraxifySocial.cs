using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

// ───── With friends: what mutuals listen to now, top artists of the month on profiles, and playlists made together ─────

internal static class SocialTexts
{
    private static readonly Dictionary<string, string> English = new Dictionary<string, string>
    {
        { "friendsListening", "Friends listening" }, { "liveNow", "now" }, { "minutesAgo", "{0} min ago" }, { "hoursAgo", "{0} h ago" },
        { "notFound", "\"{0}\" could not be found." }, { "finding", "Finding \"{0}\"…" },
        { "shareActivity", "Show mutuals what I listen to" },
        { "shareActivityInfo", "Mutuals see the song you play now, and your top artists of the month on your profile." },
        { "topThisMonth", "TOP ARTISTS THIS MONTH" }, { "monthMinutes", "{0} minutes listened this month" }, { "plays", "{0} plays" },
        { "makeCollab", "Make collaborative" }, { "makeCollabTip", "Make this a playlist you and your mutuals add songs to" },
        { "invite", "Invite" }, { "inviteTitle", "Invite to \"{0}\"" }, { "inviteNone", "Only mutuals can be invited: follow each other first." },
        { "invited", "@{0} can now add songs to \"{1}\"" }, { "collabMade", "\"{0}\" is now collaborative: invite your mutuals" },
        { "collabWith", "Made together · {0}" }, { "collabOwner", "by @{0}" }, { "collabLeave", "Leave playlist" },
        { "collabLeft", "You left \"{0}\"" }, { "collabSignIn", "Sign in to make playlists with friends." },
        { "err-not-mutual", "Only mutuals can be invited." }, { "err-not-owner", "Only who made it can do that." },
        { "err-no-collab", "That playlist is gone." }, { "err-too-many", "That is the most there can be." },
    };

    private static readonly Dictionary<string, string> Indonesian = new Dictionary<string, string>
    {
        { "friendsListening", "Teman lagi dengerin" }, { "liveNow", "sekarang" }, { "minutesAgo", "{0} mnt lalu" }, { "hoursAgo", "{0} jam lalu" },
        { "notFound", "\"{0}\" tidak ditemukan." }, { "finding", "Mencari \"{0}\"…" },
        { "shareActivity", "Tampilkan yang kudengar ke mutual" },
        { "shareActivityInfo", "Mutual bisa lihat lagu yang sedang kamu putar, dan artis teratasmu bulan ini di profilmu." },
        { "topThisMonth", "ARTIS TERATAS BULAN INI" }, { "monthMinutes", "{0} menit didengar bulan ini" }, { "plays", "{0} putaran" },
        { "makeCollab", "Jadikan kolaborasi" }, { "makeCollabTip", "Jadikan playlist yang bisa ditambah lagu oleh kamu dan mutualmu" },
        { "invite", "Undang" }, { "inviteTitle", "Undang ke \"{0}\"" }, { "inviteNone", "Hanya mutual yang bisa diundang: saling ikuti dulu." },
        { "invited", "@{0} sekarang bisa menambah lagu ke \"{1}\"" }, { "collabMade", "\"{0}\" sekarang kolaborasi: undang mutualmu" },
        { "collabWith", "Dibuat bareng · {0}" }, { "collabOwner", "oleh @{0}" }, { "collabLeave", "Keluar dari playlist" },
        { "collabLeft", "Kamu keluar dari \"{0}\"" }, { "collabSignIn", "Masuk dulu untuk bikin playlist bareng teman." },
        { "err-not-mutual", "Hanya mutual yang bisa diundang." }, { "err-not-owner", "Hanya pembuatnya yang bisa." },
        { "err-no-collab", "Playlist itu sudah tidak ada." }, { "err-too-many", "Sudah mencapai batas." },
    };

    public static string Get(string language, string key)
    {
        string text;
        if ((language == "id" ? Indonesian : English).TryGetValue(key, out text)) return text;
        return English.TryGetValue(key, out text) ? text : null;
    }
}

internal sealed class CollabMirror
{
    public string Id;
    public object View;                                   // as the server sent it last
    public Dictionary<string, string> KeyByPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    public bool Busy, Again;
}

internal sealed partial class PlayerWindow
{
    public const string CollabPrefix = "collab:";

    private Track nowSentTrack;
    private DateTime nowSentAt = DateTime.MinValue, statsSentAt = DateTime.MinValue;
    private List<object> friendsNow = new List<object>();
    private DateTime friendsAt = DateTime.MinValue;
    private bool friendsBusy, collabPulling;
    private readonly Dictionary<string, CollabMirror> collabs = new Dictionary<string, CollabMirror>();
    // Songs of a playlist made together that are not here, found on YouTube Music once (null: not found).
    private readonly Dictionary<string, Track> collabFound = new Dictionary<string, Track>();
    private readonly HashSet<string> collabSearching = new HashSet<string>();

    private string TF(string key)
    {
        return SocialTexts.Get(language, key) ?? key;
    }

    private string SocialError(Exception error)
    {
        AccountException refused = error as AccountException;
        if (refused != null && SocialTexts.Get(language, "err-" + refused.Code) != null) return SocialTexts.Get(language, "err-" + refused.Code);
        return ProfileError(error);
    }

    private bool SharesActivity
    {
        get { return accountMe == null || Web.Text(accountMe, "showActivity") != "False"; }
    }

    // ── Listening now and stats: called while a song plays ──

    private void SocialTick()
    {
        if (!SignedIn || currentTrack == null) return;
        DateTime now = DateTime.UtcNow;
        if (SharesActivity && listenTrack == currentTrack && listenSeconds >= 8
            && (nowSentTrack != currentTrack || (now - nowSentAt).TotalMinutes >= 5))
        {
            nowSentTrack = currentTrack;
            nowSentAt = now;
            AccountCall("PUT", "/me/now", new Dictionary<string, object> { { "song", SongFor(currentTrack) } }, delegate(object reply) { }, delegate(Exception error) { });
        }
        if ((now - statsSentAt).TotalHours >= 6)
        {
            statsSentAt = now;
            SendStats();
        }
    }

    private void SendStats()
    {
        DateTime start = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        List<PlayRecord> month = PlayLog.All.Where(r => r.When >= start).ToList();
        if (month.Count == 0) return;
        List<object> top = month.Where(r => r.Artist.Length > 0)
            .GroupBy(r => r.Artist, StringComparer.CurrentCultureIgnoreCase)
            .OrderByDescending(g => g.Count()).Take(10)
            .Select(g => (object)new Dictionary<string, object> { { "name", g.First().Artist }, { "plays", g.Count() } }).ToList();
        Dictionary<string, object> body = new Dictionary<string, object>
        {
            { "month", start.ToString("yyyy-MM", CultureInfo.InvariantCulture) },
            { "minutes", (int)(month.Sum(r => (long)r.Seconds) / 60) }, { "topArtists", top },
        };
        AccountCall("PUT", "/me/stats", body, delegate(object reply) { }, delegate(Exception error) { });
    }

    private void SetShowActivity(bool show)
    {
        AccountCall("PATCH", "/me", new Dictionary<string, object> { { "showActivity", show } }, delegate(object reply)
        {
            nowSentTrack = null;
            if (show) statsSentAt = DateTime.MinValue;
            LoadMe();
        }, null);
    }

    // ── Friends listening, on Home ──

    private void LoadFriendsActivity()
    {
        if (!SignedIn || friendsBusy || (DateTime.UtcNow - friendsAt).TotalSeconds < 60) return;
        friendsBusy = true;
        AccountCall("GET", "/friends/activity", null, delegate(object reply)
        {
            friendsBusy = false;
            friendsAt = DateTime.UtcNow;
            List<object> next = Web.Items(Web.Child(reply, "friends")).ToList();
            bool changed = FriendsState(next) != FriendsState(friendsNow);
            friendsNow = next;
            if (changed && IsHomeMode) RenderHome();
        }, delegate(Exception error)
        {
            friendsBusy = false;
            friendsAt = DateTime.UtcNow;
        });
    }

    private static string FriendsState(List<object> list)
    {
        return String.Join("\n", list.Select(f => Web.Text(f, "handle") + "\t" + SongKey(Web.Child(f, "song")) + "\t" + Web.Text(f, "live")));
    }

    private void AddFriendsShelf()
    {
        LoadFriendsActivity();
        if (!SignedIn || friendsNow.Count == 0) return;
        AddShelf(TF("friendsListening"), friendsNow.Select(FriendCard).ToList());
    }

    private FrameworkElement FriendCard(object friend)
    {
        object song = Web.Child(friend, "song");
        string handle = Web.Text(friend, "handle"), name = Web.Text(friend, "name");
        Track cover = WantedFrom(song).Found ?? ResolveBackupSong(song);
        string when = Web.Text(friend, "live") == "True" ? TF("liveNow") : Ago(Web.Long(friend, "at"));
        string artist = Web.Text(song, "artist");
        Action play = delegate { PlayFriendSong(song); };
        FrameworkElement card = Card(Web.Text(song, "title"), (artist.Length > 0 ? artist + " · " : "") + (name.Length > 0 ? name : "@" + handle) + " · " + when,
            cover == null ? null : CoverKey(cover), cover, false, null, Avatar(handle, name, null, 90), play, play);
        // Who listens, as a small round picture on the cover.
        Grid art = ((card as Border).Child as StackPanel).Children[0] as Grid;
        FrameworkElement face = Avatar(handle, name, Web.Child(friend, "photo"), 38);
        Border ring = new Border
        {
            Child = face, CornerRadius = new CornerRadius(21), BorderThickness = new Thickness(2), BorderBrush = MakeBrush("#0F0E17"),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8),
            Cursor = System.Windows.Input.Cursors.Hand, ToolTip = "@" + handle,
        };
        ring.MouseLeftButtonUp += delegate(object sender, System.Windows.Input.MouseButtonEventArgs args)
        {
            args.Handled = true;
            SetLibraryMode("Account");
            OpenProfile(handle);
        };
        if (Web.Text(friend, "live") == "True")
        {
            Border dot = new Border
            {
                Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = MakeBrush("#7FD4A0"),
                BorderThickness = new Thickness(2), BorderBrush = MakeBrush("#0F0E17"),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(38, 38, 0, 0),
            };
            art.Children.Add(ring);
            art.Children.Add(dot);
        }
        else art.Children.Add(ring);
        return card;
    }

    private string Ago(long at)
    {
        double minutes = (DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(at)).TotalMinutes;
        if (minutes < 60) return String.Format(TF("minutesAgo"), Math.Max(1, (int)minutes));
        return String.Format(TF("hoursAgo"), (int)(minutes / 60));
    }

    // A friend's song: from the library when it is here, otherwise found on YouTube Music.
    private void PlayFriendSong(object song)
    {
        Track track = ResolveBackupSong(song);
        if (track != null)
        {
            StartPlayback(new List<Track> { track }, track);
            return;
        }
        WantedSong wanted = WantedFrom(song);
        string title = Web.Text(song, "title");
        ShowMessage(String.Format(TF("finding"), title));
        RunInBackground(delegate { return FindOnYouTube(wanted); }, delegate(Track found)
        {
            if (found == null)
            {
                ShowMessage(String.Format(TF("notFound"), title));
                return;
            }
            Track kept = RememberYouTube(found);
            StartPlayback(new List<Track> { kept }, kept);
        }, delegate(Exception error) { ShowMessage(String.Format(TF("notFound"), title)); });
    }

    // ── Stats on profiles ──

    private void AddStats(StackPanel target, object stats)
    {
        if (stats == null) return;
        List<object> artists = Web.Items(Web.Child(stats, "topArtists")).ToList();
        if (artists.Count == 0) return;
        target.Children.Add(Heading(TF("topThisMonth")));
        int minutes = Web.Int(stats, "minutes");
        if (minutes > 0) target.Children.Add(Faint(String.Format(TF("monthMinutes"), minutes.ToString("N0", CultureInfo.CurrentCulture))));
        int rank = 0;
        foreach (object artist in artists.Take(5))
        {
            rank++;
            Grid row = new Grid { Margin = new Thickness(0, 5, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(MakeText(rank.ToString(CultureInfo.InvariantCulture), 13, rank == 1 ? "#AFA2EC" : "#85838E", FontWeights.Bold));
            TextBlock name = MakeText(Web.Text(artist, "name"), 13, "#E9E9EC", rank == 1 ? FontWeights.SemiBold : FontWeights.Normal);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(name, 1);
            row.Children.Add(name);
            TextBlock plays = MakeText(String.Format(TF("plays"), Web.Int(artist, "plays")), 11.5, "#85838E", null);
            plays.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetColumn(plays, 2);
            row.Children.Add(plays);
            target.Children.Add(row);
        }
    }

    private void AddActivitySwitch()
    {
        if (accountMe == null) return;
        bool on = SharesActivity;
        accountSide.Children.Add(SwitchRow(TF("shareActivity"), on, delegate { SetShowActivity(!on); }));
        accountSide.Children.Add(Faint(TF("shareActivityInfo")));
        AddStats(accountSide, Web.Child(accountMe, "stats"));
    }

    // ── Playlists made together ──
    // Each is kept here as a playlist with the id "collab:<id>" (not part of the library sync). What the account sent
    // last is remembered per song, so changes here go back as songs added and removed.

    private static bool IsCollab(PlaylistData playlist)
    {
        return playlist != null && playlist.Id != null && playlist.Id.StartsWith(CollabPrefix, StringComparison.Ordinal);
    }

    private static string CollabIdOf(PlaylistData playlist)
    {
        return playlist.Id.Substring(CollabPrefix.Length);
    }

    // The key the server gives a song (it keeps no file paths).
    private static string CollabKey(object song)
    {
        string video = Web.Text(song, "videoId");
        if (video.Length == 11) return "v:" + video;
        string path = Web.Text(song, "path");
        if (path.StartsWith(Track.AudiusPrefix, StringComparison.Ordinal) || path.StartsWith(Track.JamendoPrefix, StringComparison.Ordinal)) return "p:" + path;
        return "t:" + Web.Text(song, "artist").ToLowerInvariant() + "|" + Web.Text(song, "title").ToLowerInvariant();
    }

    internal void PullCollabs()
    {
        if (!SignedIn || collabPulling) return;
        collabPulling = true;
        string token = accountToken;
        AccountCall("GET", "/collabs", null, delegate(object reply)
        {
            collabPulling = false;
            if (token != accountToken) return;
            HashSet<string> ids = new HashSet<string>();
            bool changed = false;
            foreach (object view in Web.Items(Web.Child(reply, "collabs")))
            {
                string id = Web.Text(view, "id");
                if (id.Length == 0) continue;
                ids.Add(id);
                CollabMirror mirror;
                if (collabs.TryGetValue(id, out mirror) && mirror.Busy) continue;
                PlaylistData local = playlists.FirstOrDefault(p => p.Id == CollabPrefix + id);
                // Changed here since the last look: those go first, and the answer is shown after.
                if (mirror != null && local != null && CollabChanges(local, mirror) != null)
                {
                    PushCollab(local);
                    continue;
                }
                changed |= ApplyCollab(view);
            }
            foreach (PlaylistData gone in playlists.Where(p => IsCollab(p) && !ids.Contains(CollabIdOf(p))).ToList())
            {
                playlists.Remove(gone);
                collabs.Remove(CollabIdOf(gone));
                changed = true;
                if (currentPlaylist == gone) SetLibraryMode("Home");
            }
            if (changed) CollabsChanged();
        }, delegate(Exception error) { collabPulling = false; });
    }

    // Makes the playlist here what the account has. True when something changed.
    private bool ApplyCollab(object view)
    {
        string id = Web.Text(view, "id");
        CollabMirror mirror;
        if (!collabs.TryGetValue(id, out mirror)) collabs[id] = mirror = new CollabMirror { Id = id };
        mirror.View = view;
        PlaylistData local = playlists.FirstOrDefault(p => p.Id == CollabPrefix + id);
        string before = local == null ? null : (local.Name ?? "") + "\u0001" + String.Join("\u0002", local.Paths ?? new List<string>());
        if (local == null)
        {
            local = new PlaylistData { Id = CollabPrefix + id, Paths = new List<string>() };
            playlists.Add(local);
        }
        local.Name = Web.Text(view, "name").Length > 0 ? Web.Text(view, "name") : "Playlist";
        local.Public = false;
        local.ChangedAt = 0;
        List<string> paths = new List<string>();
        mirror.KeyByPath.Clear();
        List<object> missing = new List<object>();
        foreach (object song in Web.Items(Web.Child(view, "songs")))
        {
            string key = CollabKey(song);
            Track track = ResolveBackupSong(song);
            if (track == null && !collabFound.TryGetValue(key, out track))
            {
                missing.Add(song);
                continue;
            }
            if (track == null || mirror.KeyByPath.ContainsKey(track.Path)) continue;
            if (track.IsYouTube) track = RememberYouTube(track);
            mirror.KeyByPath[track.Path] = key;
            paths.Add(track.Path);
        }
        local.Paths = paths;
        if (missing.Count > 0) FindCollabSongs(missing);
        return before != local.Name + "\u0001" + String.Join("\u0002", paths);
    }

    // Songs others added that are not in this library: looked for on YouTube Music once, a few at a time.
    private void FindCollabSongs(List<object> songs)
    {
        List<object> wanted = songs.Where(s => collabSearching.Add(CollabKey(s))).Take(60).ToList();
        if (wanted.Count == 0) return;
        ThreadPool.QueueUserWorkItem(delegate
        {
            Dictionary<string, Track> found = new Dictionary<string, Track>();
            int next = -1;
            ThreadStart worker = delegate
            {
                while (true)
                {
                    int index = Interlocked.Increment(ref next);
                    if (index >= wanted.Count) return;
                    object song = wanted[index];
                    Track match = null;
                    try { match = FindOnYouTube(new WantedSong { Title = Web.Text(song, "title"), Artist = Web.Text(song, "artist"), Seconds = Web.Int(song, "duration") }); }
                    catch (Exception) { }
                    lock (found) found[CollabKey(song)] = match;
                }
            };
            List<Thread> threads = new List<Thread>();
            for (int t = 0; t < 3; t++)
            {
                Thread thread = new Thread(worker) { IsBackground = true };
                thread.Start();
                threads.Add(thread);
            }
            foreach (Thread thread in threads) thread.Join();
            Dispatcher.BeginInvoke(new Action(delegate
            {
                foreach (KeyValuePair<string, Track> pair in found) collabFound[pair.Key] = pair.Value;
                bool changed = false;
                foreach (CollabMirror mirror in collabs.Values.ToList())
                    if (!mirror.Busy && mirror.View != null) changed |= ApplyCollab(mirror.View);
                if (changed) CollabsChanged();
            }));
        });
    }

    private void CollabsChanged()
    {
        restoringBackup = true;
        try { SaveState(); }
        finally { restoringBackup = false; }
        RebuildPlaylistButtons();
        if (IsPlaylistMode() && IsCollab(currentPlaylist))
        {
            ApplyPageLanguage();
            RefreshTracks();
        }
    }

    // What changed here since the account's version: null when nothing.
    private Dictionary<string, object> CollabChanges(PlaylistData playlist, CollabMirror mirror)
    {
        HashSet<string> here = new HashSet<string>(playlist.Paths ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
        List<object> added = (playlist.Paths ?? new List<string>()).Where(p => !mirror.KeyByPath.ContainsKey(p)).Select(p => (object)SongForPath(p)).ToList();
        List<object> removed = mirror.KeyByPath.Where(pair => !here.Contains(pair.Key)).Select(pair => (object)pair.Value).ToList();
        if (added.Count == 0 && removed.Count == 0) return null;
        return new Dictionary<string, object> { { "add", added }, { "remove", removed } };
    }

    // Called whenever the library is saved.
    private void PushCollabsSoon()
    {
        foreach (PlaylistData playlist in playlists.Where(IsCollab).ToList()) PushCollab(playlist);
    }

    private void PushCollab(PlaylistData playlist)
    {
        CollabMirror mirror;
        if (!collabs.TryGetValue(CollabIdOf(playlist), out mirror)) return;
        if (mirror.Busy)
        {
            mirror.Again = true;
            return;
        }
        Dictionary<string, object> changes = CollabChanges(playlist, mirror);
        if (changes == null) return;
        mirror.Busy = true;
        string sent = String.Join("\u0002", playlist.Paths);
        AccountCall("POST", "/collabs/" + mirror.Id + "/songs", changes, delegate(object reply)
        {
            mirror.Busy = false;
            PlaylistData local = playlists.FirstOrDefault(p => p.Id == CollabPrefix + mirror.Id);
            if (local == null) return;
            if (String.Join("\u0002", local.Paths) != sent || mirror.Again)
            {
                // Changed again meanwhile: send that too (songs already added are not added twice).
                mirror.Again = false;
                foreach (object song in Web.Items(Web.Child(reply, "songs")))
                {
                    Track track = ResolveBackupSong(song);
                    if (track != null && !mirror.KeyByPath.ContainsKey(track.Path)) mirror.KeyByPath[track.Path] = CollabKey(song);
                }
                HashSet<string> kept = new HashSet<string>(Web.Items(Web.Child(reply, "songs")).Select(CollabKey));
                foreach (string path in mirror.KeyByPath.Where(pair => !kept.Contains(pair.Value)).Select(pair => pair.Key).ToList()) mirror.KeyByPath.Remove(path);
                PushCollab(local);
                return;
            }
            if (ApplyCollab(reply)) CollabsChanged();
        }, delegate(Exception error)
        {
            mirror.Busy = false;
            mirror.Again = false;
            ShowMessage(SocialError(error));
        });
    }

    // A playlist here becomes one made together: it moves from the library sync to the account's shared playlists.
    private void MakeCollaborative(PlaylistData playlist)
    {
        if (!SignedIn)
        {
            ShowMessage(TF("collabSignIn"));
            return;
        }
        Dictionary<string, object> body = new Dictionary<string, object>
        {
            { "name", playlist.Name ?? "Playlist" }, { "songs", (playlist.Paths ?? new List<string>()).Select(p => (object)SongForPath(p)).ToList() },
        };
        AccountCall("POST", "/collabs", body, delegate(object reply)
        {
            string id = Web.Text(reply, "id");
            if (id.Length == 0) return;
            playlist.Id = CollabPrefix + id;
            ApplyCollab(reply);
            SaveState();
            CollabsChanged();
            ShowMessage(String.Format(TF("collabMade"), playlist.Name));
        }, delegate(Exception error) { ShowMessage(SocialError(error)); });
    }

    private void CollabRenamed(PlaylistData playlist)
    {
        CollabMirror mirror;
        if (!collabs.TryGetValue(CollabIdOf(playlist), out mirror)) return;
        AccountCall("PATCH", "/collabs/" + mirror.Id, new Dictionary<string, object> { { "name", playlist.Name } }, delegate(object reply)
        {
            if (ApplyCollab(reply)) CollabsChanged();
        }, delegate(Exception error)
        {
            ShowMessage(SocialError(error));
            if (mirror.View != null && ApplyCollab(mirror.View)) CollabsChanged();
        });
    }

    // The maker deletes it for everyone; others leave it.
    private void CollabRemoved(PlaylistData playlist)
    {
        string id = CollabIdOf(playlist);
        collabs.Remove(id);
        AccountCall("DELETE", "/collabs/" + id, null, delegate(object reply) { }, delegate(Exception error) { });
    }

    private bool OwnsCollab(PlaylistData playlist)
    {
        CollabMirror mirror;
        if (!IsCollab(playlist) || !collabs.TryGetValue(CollabIdOf(playlist), out mirror) || mirror.View == null) return true;
        return Web.Text(mirror.View, "owner") == (accountHandle ?? "");
    }

    private void ForgetCollabs()
    {
        playlists.RemoveAll(IsCollab);
        collabs.Clear();
        friendsNow = new List<object>();
        friendsAt = DateTime.MinValue;
        nowSentTrack = null;
        statsSentAt = DateTime.MinValue;
    }

    // Mutuals to invite, as a menu under the button.
    private void ShowInviteMenu(PlaylistData playlist, FrameworkElement anchor)
    {
        CollabMirror mirror;
        if (!collabs.TryGetValue(CollabIdOf(playlist), out mirror)) return;
        HashSet<string> members = new HashSet<string>(Web.Items(Web.Child(mirror.View, "members")).Select(m => Web.Text(m, "handle")));
        Action open = delegate
        {
            List<object> mutuals = Web.Items(Web.Child(accountFriends, "following")).Where(f => Web.Text(f, "mutual") == "True").ToList();
            ContextMenu menu = new ContextMenu { PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            menu.Items.Add(new MenuItem { Header = String.Format(TF("inviteTitle"), playlist.Name), IsEnabled = false });
            menu.Items.Add(new Separator());
            int count = 0;
            foreach (object friend in mutuals)
            {
                string handle = Web.Text(friend, "handle");
                if (members.Contains(handle)) continue;
                count++;
                MenuItem item = new MenuItem { Header = Web.Text(friend, "name") + "  @" + handle };
                item.Click += delegate
                {
                    AccountCall("POST", "/collabs/" + mirror.Id + "/members", new Dictionary<string, object> { { "handle", handle } }, delegate(object reply)
                    {
                        mirror.View = reply;
                        ShowMessage(String.Format(TF("invited"), handle, playlist.Name));
                        if (IsPlaylistMode() && currentPlaylist == playlist) ApplyPageLanguage();
                    }, delegate(Exception error) { ShowMessage(SocialError(error)); });
                };
                menu.Items.Add(item);
            }
            if (count == 0) menu.Items.Add(new MenuItem { Header = TF("inviteNone"), IsEnabled = false });
            menu.IsOpen = true;
        };
        if (accountFriends != null) open();
        else AccountCall("GET", "/friends", null, delegate(object reply)
        {
            accountFriends = reply;
            open();
        }, null);
    }

    // The playlist page: who it is made with, and the buttons for it.
    private Button collabButton;
    private TextBlock collabLine;

    private void BuildCollabHeader(Panel actions, StackPanel titleStack)
    {
        collabButton = MakeButton("", "#211F29", "#D4CCF5", new Thickness(14, 7, 14, 7));
        collabButton.Margin = new Thickness(0, 0, 8, 8);
        collabButton.Click += delegate
        {
            if (currentPlaylist == null) return;
            if (IsCollab(currentPlaylist)) ShowInviteMenu(currentPlaylist, collabButton);
            else MakeCollaborative(currentPlaylist);
        };
        actions.Children.Insert(Math.Min(3, actions.Children.Count), collabButton);
        collabLine = MakeText("", 12, "#A29EB6", null);
        collabLine.Margin = new Thickness(0, 4, 0, 0);
        collabLine.TextTrimming = TextTrimming.CharacterEllipsis;
        collabLine.Visibility = Visibility.Collapsed;
        titleStack.Children.Insert(titleStack.Children.IndexOf(actions), collabLine);
    }

    private void UpdateCollabHeader()
    {
        if (collabButton == null) return;
        bool playlistMode = IsPlaylistMode() && currentPlaylist != null;
        bool collab = playlistMode && IsCollab(currentPlaylist);
        collabButton.Visibility = playlistMode && SignedIn ? Visibility.Visible : Visibility.Collapsed;
        collabButton.Content = collab ? "+  " + TF("invite") : TF("makeCollab");
        collabButton.ToolTip = collab ? null : TF("makeCollabTip");
        CollabMirror mirror;
        if (collab && collabs.TryGetValue(CollabIdOf(currentPlaylist), out mirror) && mirror.View != null)
        {
            List<string> names = Web.Items(Web.Child(mirror.View, "members"))
                .Select(m => Web.Text(m, "handle") == (accountHandle ?? "") ? TP("prYou") : (Web.Text(m, "name").Length > 0 ? Web.Text(m, "name") : "@" + Web.Text(m, "handle"))).ToList();
            collabLine.Text = String.Format(TF("collabWith"), String.Join(", ", names)) + "  ·  " + String.Format(TF("collabOwner"), Web.Text(mirror.View, "owner"));
            collabLine.Visibility = Visibility.Visible;
        }
        else collabLine.Visibility = Visibility.Collapsed;
        bool owner = OwnsCollab(currentPlaylist);
        playlistRenameButton.Visibility = owner ? Visibility.Visible : Visibility.Collapsed;
        playlistDeleteButton.Content = collab && !owner ? TF("collabLeave") : T("deletePlaylist");
    }

    private Inline PlaylistGlyph(PlaylistData playlist)
    {
        if (!IsCollab(playlist)) return new Run("≡    ");
        return new Run("\uE716    ") { FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 11 };
    }
}
