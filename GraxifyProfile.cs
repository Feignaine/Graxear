using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

// ───── Profiles: a photo, followers and following (which can be hidden), playlists shown on the profile, and a
// backup of the library (playlists, favorites, listening history) that comes back after signing in on a new device ─────

internal static class ProfileTexts
{
    private static readonly Dictionary<string, string> English = new Dictionary<string, string>
    {
        { "prBack", "←  Back" }, { "prFollowers", "{0} followers" }, { "prFollowing", "{0} following" },
        { "prFollowersHidden", "Followers and following are hidden" }, { "prPlaylists", "PLAYLISTS" },
        { "prNoPlaylists", "No playlists on this profile." }, { "prSongs", "{0} songs" }, { "prBy", "Playlist by @{0}" },
        { "prSave", "Save to my playlists" }, { "prSaved", "Saved to your playlists: {0}" },
        { "prFollowersOf", "FOLLOWERS OF @{0}" }, { "prFollowingOf", "@{0} FOLLOWS" }, { "prYou", "you" },
        { "prPhoto", "Change photo" }, { "prPhotoRemove", "Remove photo" }, { "prPhotoSaved", "Photo saved" },
        { "prPhotoFilter", "Pictures" }, { "prPhotoBad", "That picture could not be opened." },
        { "prShowFollows", "Show my followers and following" }, { "prOn", "On" }, { "prOff", "Off" },
        { "prShownPlaylists", "PLAYLISTS ON YOUR PROFILE" },
        { "prShownInfo", "Turn on the playlists others may see on your profile." },
        { "prBackup", "SYNC & BACKUP" },
        { "prBackupInfo", "Your playlists, favorites and listening history are kept with your account and stay the same on every device you sign in on. Change a playlist here and it changes there too, and after reinstalling Graxify it all comes back." },
        { "prBackedUp", "Synced {0}" }, { "prNotBackedUp", "Not synced yet" }, { "prBackupNow", "Sync now" },
        { "prBackupDone", "Library synced" }, { "prRestoring", "Bringing back your library…" },
        { "prRestored", "Your library is back: {0} playlists, {1} favorites" },
        { "err-hidden", "This person hides their followers and following." }, { "err-no-playlist", "That playlist is no longer shown." },
        { "err-bad-photo", "Use a JPEG or PNG picture." }, { "err-too-large", "That is too large." },
    };

    private static readonly Dictionary<string, string> Indonesian = new Dictionary<string, string>
    {
        { "prBack", "←  Kembali" }, { "prFollowers", "{0} pengikut" }, { "prFollowing", "{0} mengikuti" },
        { "prFollowersHidden", "Pengikut dan yang diikuti disembunyikan" }, { "prPlaylists", "PLAYLIST" },
        { "prNoPlaylists", "Tidak ada playlist di profil ini." }, { "prSongs", "{0} lagu" }, { "prBy", "Playlist dari @{0}" },
        { "prSave", "Simpan ke playlistku" }, { "prSaved", "Disimpan ke playlistmu: {0}" },
        { "prFollowersOf", "PENGIKUT @{0}" }, { "prFollowingOf", "DIIKUTI @{0}" }, { "prYou", "kamu" },
        { "prPhoto", "Ganti foto" }, { "prPhotoRemove", "Hapus foto" }, { "prPhotoSaved", "Foto disimpan" },
        { "prPhotoFilter", "Gambar" }, { "prPhotoBad", "Gambar itu tidak bisa dibuka." },
        { "prShowFollows", "Tampilkan pengikut dan yang kuikuti" }, { "prOn", "Aktif" }, { "prOff", "Mati" },
        { "prShownPlaylists", "PLAYLIST DI PROFILMU" },
        { "prShownInfo", "Aktifkan playlist yang boleh dilihat orang lain di profilmu." },
        { "prBackup", "SINKRON & CADANGAN" },
        { "prBackupInfo", "Playlist, favorit dan riwayat dengarmu disimpan di akunmu dan sama di setiap perangkat tempat kamu masuk. Ubah playlist di sini, di perangkat lain ikut berubah, dan setelah memasang ulang Graxify semuanya kembali." },
        { "prBackedUp", "Disinkronkan {0}" }, { "prNotBackedUp", "Belum disinkronkan" }, { "prBackupNow", "Sinkronkan sekarang" },
        { "prBackupDone", "Pustaka disinkronkan" }, { "prRestoring", "Mengembalikan pustakamu…" },
        { "prRestored", "Pustakamu kembali: {0} playlist, {1} favorit" },
        { "err-hidden", "Orang ini menyembunyikan pengikut dan yang diikutinya." }, { "err-no-playlist", "Playlist itu sudah tidak ditampilkan." },
        { "err-bad-photo", "Pakai gambar JPEG atau PNG." }, { "err-too-large", "Terlalu besar." },
    };

    public static string Get(string language, string key)
    {
        string value;
        return (language == "en" ? English : Indonesian).TryGetValue(key, out value) ? value : null;
    }
}

internal sealed partial class PlayerWindow
{
    private object accountMe;                  // GET /me: photo, counts, showFollows, backedUp, playlists
    private object accountView;                // someone's profile, a follower list or a playlist, shown on the left
    private string accountViewKind;            // "profile", "followers", "following", "playlist"
    private string accountViewHandle;
    private bool restoringBackup;
    private readonly System.Windows.Threading.DispatcherTimer backupTimer =
        new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };

    private string TP(string key)
    {
        return ProfileTexts.Get(language, key) ?? TA(key);
    }

    private string ProfileError(Exception error)
    {
        AccountException refused = error as AccountException;
        if (refused != null && ProfileTexts.Get(language, "err-" + refused.Code) != null) return ProfileTexts.Get(language, "err-" + refused.Code);
        return AccountError(error);
    }

    // ── Pictures ──

    // A round picture of someone: their photo, or the first letter of their name.
    private FrameworkElement Avatar(string handle, string name, object photo, double size)
    {
        Grid box = new Grid { Width = size, Height = size };
        Ellipse circle = new Ellipse { Fill = MakeBrush("#26223A") };
        box.Children.Add(circle);
        string letter = String.IsNullOrWhiteSpace(name) ? "?" : name.Trim().Substring(0, 1).ToUpper(CultureInfo.CurrentCulture);
        TextBlock initial = MakeText(letter, size * 0.42, "#D4CCF5", FontWeights.Bold);
        initial.HorizontalAlignment = HorizontalAlignment.Center;
        initial.VerticalAlignment = VerticalAlignment.Center;
        box.Children.Add(initial);
        string version = photo == null ? "" : Convert.ToString(photo, CultureInfo.InvariantCulture);
        if (version.Length > 0 && version != "0")
        {
            try
            {
                BitmapImage image = new BitmapImage();
                image.BeginInit();
                image.UriSource = new Uri(JamClient.Server + "/photo/" + Uri.EscapeDataString(handle) + "?v=" + version);
                image.DecodePixelWidth = (int)Math.Ceiling(size * 2);
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.EndInit();
                Ellipse picture = new Ellipse { Fill = new ImageBrush(image) { Stretch = Stretch.UniformToFill } };
                box.Children.Add(picture);
            }
            catch (Exception) { }
        }
        return box;
    }

    // Any picture becomes a square JPEG of 320 pixels, small enough for the server.
    internal static byte[] SquarePhoto(string file)
    {
        BitmapImage source = new BitmapImage();
        using (FileStream stream = File.OpenRead(file))
        {
            source.BeginInit();
            source.CacheOption = BitmapCacheOption.OnLoad;
            source.StreamSource = stream;
            source.EndInit();
        }
        int side = Math.Min(source.PixelWidth, source.PixelHeight);
        CroppedBitmap square = new CroppedBitmap(source, new Int32Rect((source.PixelWidth - side) / 2, (source.PixelHeight - side) / 2, side, side));
        double scale = 320.0 / side;
        TransformedBitmap small = new TransformedBitmap(square, new ScaleTransform(scale, scale));
        JpegBitmapEncoder encoder = new JpegBitmapEncoder { QualityLevel = 85 };
        encoder.Frames.Add(BitmapFrame.Create(small));
        using (MemoryStream output = new MemoryStream())
        {
            encoder.Save(output);
            return output.ToArray();
        }
    }

    private void ChooseProfilePhoto()
    {
        Microsoft.Win32.OpenFileDialog dialog = new Microsoft.Win32.OpenFileDialog
        {
            Filter = TP("prPhotoFilter") + "|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp",
        };
        if (dialog.ShowDialog(this) != true) return;
        UploadProfilePhoto(dialog.FileName);
    }

    internal void UploadProfilePhoto(string file)
    {
        byte[] data;
        try { data = SquarePhoto(file); }
        catch (Exception)
        {
            ShowMessage(TP("prPhotoBad"));
            return;
        }
        AccountCall("PUT", "/me/photo", new Dictionary<string, object> { { "data", Convert.ToBase64String(data) } }, delegate(object reply)
        {
            ShowMessage(TP("prPhotoSaved"));
            LoadMe();
        }, delegate(Exception error) { ShowMessage(ProfileError(error)); });
    }

    // ── Me ──

    internal void LoadMe()
    {
        AccountCall("GET", "/me", null, delegate(object reply)
        {
            accountMe = reply;
            if (IsAccountMode) RenderAccount();
        }, delegate(Exception error) { });
    }

    private void SetShowFollows(bool show)
    {
        AccountCall("PATCH", "/me", new Dictionary<string, object> { { "showFollows", show } }, delegate(object reply) { LoadMe(); }, null);
    }

    private Button SwitchButton(bool on, Action toggle)
    {
        Button button = MakeButton(TP(on ? "prOn" : "prOff"), on ? "#AFA2EC" : "#26223A", on ? "#1B1730" : "#B0ADB9", new Thickness(12, 4, 12, 4));
        button.FontWeight = FontWeights.SemiBold;
        button.MinWidth = 58;
        button.Click += delegate { toggle(); };
        return button;
    }

    private Grid SwitchRow(string text, bool on, Action toggle)
    {
        Grid row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        TextBlock label = MakeText(text, 12.5, "#DEDDE3", null);
        label.TextWrapping = TextWrapping.Wrap;
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Margin = new Thickness(0, 0, 8, 0);
        row.Children.Add(label);
        Button button = SwitchButton(on, toggle);
        Grid.SetColumn(button, 1);
        row.Children.Add(button);
        return row;
    }

    // The top of "Your profile": photo, counts and who may see what.
    private void RenderMyProfileTop()
    {
        object photo = accountMe == null ? null : Web.Child(accountMe, "photo");
        StackPanel top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 10) };
        top.Children.Add(Avatar(accountHandle, accountName, photo, 72));
        StackPanel actions = new StackPanel { Margin = new Thickness(12, 4, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Button change = MakeButton(TP("prPhoto"), "#26223A", "#D4CCF5", new Thickness(12, 5, 12, 5));
        change.HorizontalAlignment = HorizontalAlignment.Left;
        change.Click += delegate { ChooseProfilePhoto(); };
        actions.Children.Add(change);
        if (photo != null)
        {
            Button remove = MakeButton(TP("prPhotoRemove"), "Transparent", "#B0ADB9", new Thickness(12, 5, 12, 5));
            remove.HorizontalAlignment = HorizontalAlignment.Left;
            remove.Margin = new Thickness(0, 4, 0, 0);
            remove.Click += delegate { AccountCall("DELETE", "/me/photo", null, delegate(object reply) { LoadMe(); }, null); };
            actions.Children.Add(remove);
        }
        top.Children.Add(actions);
        accountSide.Children.Add(top);
        if (accountMe != null)
        {
            accountSide.Children.Add(CountsRow(accountHandle, Web.Int(accountMe, "followers"), Web.Int(accountMe, "followingCount")));
            bool show = Web.Text(accountMe, "showFollows") == "True";
            accountSide.Children.Add(SwitchRow(TP("prShowFollows"), show, delegate { SetShowFollows(!show); }));
            AddActivitySwitch();
        }
    }

    private StackPanel CountsRow(string handle, int followers, int following)
    {
        StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 6) };
        Button a = MakeButton(String.Format(TP("prFollowers"), followers), "Transparent", "#DEDDE3", new Thickness(0, 2, 12, 2));
        a.Click += delegate { OpenFollowList(handle, "followers"); };
        Button b = MakeButton(String.Format(TP("prFollowing"), following), "Transparent", "#DEDDE3", new Thickness(0, 2, 0, 2));
        b.Click += delegate { OpenFollowList(handle, "following"); };
        row.Children.Add(a);
        row.Children.Add(b);
        return row;
    }

    // Playlists shown on your profile, and the backup.
    private void RenderMyProfileLibrary()
    {
        accountSide.Children.Add(Heading(TP("prShownPlaylists")));
        accountSide.Children.Add(Faint(TP("prShownInfo")));
        foreach (PlaylistData playlist in playlists.Where(p => !IsCollab(p)))
        {
            PlaylistData captured = playlist;
            accountSide.Children.Add(SwitchRow(playlist.Name, playlist.Public, delegate
            {
                captured.Public = !captured.Public;
                captured.ChangedAt = NowMs();
                SaveState();
                RenderAccount();
                BackupLibrary(false);
            }));
        }
        accountSide.Children.Add(Heading(TP("prBackup")));
        accountSide.Children.Add(Faint(TP("prBackupInfo")));
        long when = accountMe == null ? 0 : Web.Long(accountMe, "backedUp");
        accountSide.Children.Add(Faint(when > 0
            ? String.Format(TP("prBackedUp"), new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(when).ToLocalTime().ToString("g", CultureInfo.CurrentCulture))
            : TP("prNotBackedUp")));
        Button now = MakeButton(TP("prBackupNow"), "#26223A", "#D4CCF5", new Thickness(14, 6, 14, 6));
        now.HorizontalAlignment = HorizontalAlignment.Left;
        now.Click += delegate { BackupLibrary(true); };
        accountSide.Children.Add(now);
    }

    // ── Someone's profile, their followers, a playlist they show ──

    internal void OpenProfile(string handle)
    {
        AccountCall("GET", "/users/" + Uri.EscapeDataString(handle), null, delegate(object reply)
        {
            accountView = reply;
            accountViewKind = "profile";
            accountViewHandle = handle;
            if (IsAccountMode) RenderAccount();
        }, delegate(Exception error) { SetAccountStatus(ProfileError(error), true); });
    }

    internal void OpenFollowList(string handle, string which)
    {
        AccountCall("GET", "/users/" + Uri.EscapeDataString(handle) + "/" + which, null, delegate(object reply)
        {
            accountView = reply;
            accountViewKind = which;
            accountViewHandle = handle;
            if (IsAccountMode) RenderAccount();
        }, delegate(Exception error) { SetAccountStatus(ProfileError(error), true); });
    }

    internal void OpenSharedPlaylist(string handle, string id)
    {
        AccountCall("GET", "/users/" + Uri.EscapeDataString(handle) + "/playlists/" + Uri.EscapeDataString(id), null, delegate(object reply)
        {
            accountView = reply;
            accountViewKind = "playlist";
            accountViewHandle = handle;
            if (IsAccountMode) RenderAccount();
        }, delegate(Exception error) { SetAccountStatus(ProfileError(error), true); });
    }

    private void CloseAccountView()
    {
        accountView = null;
        accountViewKind = null;
        RenderAccount();
    }

    // Shown instead of the people lists while someone's profile, a list or a playlist is open.
    private bool RenderAccountView()
    {
        if (accountView == null) return false;
        Button back = MakeButton(TP("prBack"), "Transparent", "#D4CCF5", new Thickness(0, 2, 12, 2));
        back.HorizontalAlignment = HorizontalAlignment.Left;
        back.Click += delegate { CloseAccountView(); };
        accountLeft.Children.Add(back);
        accountStatus.Margin = new Thickness(0, 4, 0, 6);
        accountLeft.Children.Add(accountStatus);
        if (accountViewKind == "profile") RenderOtherProfile(accountView);
        else if (accountViewKind == "playlist") RenderSharedPlaylist(accountView);
        else
        {
            accountLeft.Children.Add(Heading(String.Format(TP(accountViewKind == "followers" ? "prFollowersOf" : "prFollowingOf"), accountViewHandle)));
            List<object> users = Web.Items(Web.Child(accountView, "users")).ToList();
            if (users.Count == 0) accountLeft.Children.Add(Faint(TA("accNobody")));
            foreach (object user in users)
            {
                bool self = Web.Text(user, "self") == "True";
                accountLeft.Children.Add(PersonRow(user, !self && Web.Text(user, "following") == "True" ? (bool?)true : null, self));
            }
        }
        return true;
    }

    private void RenderOtherProfile(object profile)
    {
        string handle = Web.Text(profile, "handle");
        string name = Web.Text(profile, "name");
        Grid head = new Grid { Margin = new Thickness(0, 6, 0, 8) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.Children.Add(Avatar(handle, name, Web.Child(profile, "photo"), 112));
        StackPanel text = new StackPanel { Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(text, 1);
        TextBlock title = MakeText(name, 28, "#F3F3F4", FontWeights.Bold);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(title);
        text.Children.Add(MakeText("@" + handle, 13, "#85838E", null));
        if (Web.Child(profile, "followers") != null) text.Children.Add(CountsRow(handle, Web.Int(profile, "followers"), Web.Int(profile, "followingCount")));
        else text.Children.Add(Faint(TP("prFollowersHidden")));
        StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        bool self = Web.Text(profile, "self") == "True";
        bool following = Web.Text(profile, "following") == "True";
        bool mutual = Web.Text(profile, "mutual") == "True";
        bool followsYou = Web.Text(profile, "followsYou") == "True";
        if (!self)
        {
            Button follow = following
                ? MakeButton(TA("accUnfollow"), "#26223A", "#DEDDE3", new Thickness(16, 7, 16, 7))
                : MakeButton(TA(followsYou ? "accFollowBack" : "accFollow"), "#AFA2EC", "#1B1730", new Thickness(16, 7, 16, 7));
            follow.FontWeight = FontWeights.SemiBold;
            follow.Click += delegate
            {
                AccountCall(following ? "DELETE" : "POST", "/follow/" + Uri.EscapeDataString(handle), null, delegate(object reply)
                {
                    LoadFriends();
                    OpenProfile(handle);
                }, null);
            };
            buttons.Children.Add(follow);
            if (mutual)
            {
                Button blend = MakeButton(TA("accBlend"), "#26223A", "#D4CCF5", new Thickness(16, 7, 16, 7));
                blend.Margin = new Thickness(8, 0, 0, 0);
                blend.Click += delegate { MakeBlend(handle); };
                buttons.Children.Add(blend);
            }
        }
        text.Children.Add(buttons);
        head.Children.Add(text);
        accountLeft.Children.Add(head);
        AddStats(accountLeft, Web.Child(profile, "stats"));

        accountLeft.Children.Add(Heading(TP("prPlaylists")));
        List<object> shown = Web.Items(Web.Child(profile, "playlists")).ToList();
        if (shown.Count == 0) accountLeft.Children.Add(Faint(TP("prNoPlaylists")));
        foreach (object playlist in shown)
        {
            string id = Web.Text(playlist, "id");
            Button row = MakeButton("", "Transparent", "#DEDDE3", new Thickness(8, 6, 8, 6));
            row.HorizontalContentAlignment = HorizontalAlignment.Left;
            StackPanel line = new StackPanel { Orientation = Orientation.Horizontal };
            string cover = Web.Text(playlist, "cover");
            FrameworkElement art;
            if (cover.Length == 11)
            {
                BitmapImage image = new BitmapImage();
                image.BeginInit();
                image.UriSource = new Uri("https://i.ytimg.com/vi/" + cover + "/mqdefault.jpg");
                image.DecodePixelWidth = 96;
                image.EndInit();
                art = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(6), Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill } };
            }
            else art = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(6), Background = MakeBrush("#26223A"), Child = MakeText("≡", 18, "#D4CCF5", null) };
            line.Children.Add(art);
            StackPanel words = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(MakeText(Web.Text(playlist, "name"), 13.5, "#E9E9EC", FontWeights.SemiBold));
            words.Children.Add(MakeText(String.Format(TP("prSongs"), Web.Int(playlist, "count")), 11.5, "#85838E", null));
            line.Children.Add(words);
            row.Content = line;
            row.Click += delegate { OpenSharedPlaylist(handle, id); };
            accountLeft.Children.Add(row);
        }
    }

    private void RenderSharedPlaylist(object playlist)
    {
        string name = Web.Text(playlist, "name");
        string owner = Web.Text(Web.Child(playlist, "owner"), "handle");
        TextBlock title = MakeText(name, 26, "#F3F3F4", FontWeights.Bold);
        title.Margin = new Thickness(0, 6, 0, 0);
        accountLeft.Children.Add(title);
        List<object> songs = Web.Items(Web.Child(playlist, "songs")).ToList();
        accountLeft.Children.Add(MakeText(String.Format(TP("prBy"), owner) + " · " + String.Format(TP("prSongs"), songs.Count), 12.5, "#85838E", null));
        Button save = MakeButton(TP("prSave"), "#AFA2EC", "#1B1730", new Thickness(16, 7, 16, 7));
        save.FontWeight = FontWeights.SemiBold;
        save.HorizontalAlignment = HorizontalAlignment.Left;
        save.Margin = new Thickness(0, 10, 0, 8);
        save.Click += delegate { SaveSharedPlaylist(name, songs); };
        accountLeft.Children.Add(save);
        int number = 0;
        foreach (object song in songs)
        {
            number++;
            Grid row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(MakeText(number.ToString(CultureInfo.InvariantCulture), 12, "#76737F", null));
            StackPanel words = new StackPanel();
            Grid.SetColumn(words, 1);
            words.Children.Add(MakeText(Web.Text(song, "title"), 13, "#E9E9EC", null));
            words.Children.Add(MakeText(Web.Text(song, "artist"), 11.5, "#85838E", null));
            row.Children.Add(words);
            accountLeft.Children.Add(row);
        }
    }

    private void SaveSharedPlaylist(string name, List<object> songs)
    {
        if (importingPlaylist)
        {
            ShowMessage(T("importBusy"));
            return;
        }
        WantedList list = new WantedList { Name = name };
        foreach (object song in songs) list.Songs.Add(WantedFrom(song));
        importingPlaylist = true;
        MatchAndCreate(list, delegate(string listName, Track[] results, Exception blocked)
        {
            FinishImport(listName, results, blocked);
        });
    }

    private WantedSong WantedFrom(object song)
    {
        string id = Web.Text(song, "videoId");
        string title = Web.Text(song, "title"), artist = Web.Text(song, "artist");
        Track known = null;
        string path = Web.Text(song, "path");
        if (path.Length > 0) trackByPath.TryGetValue(path, out known);
        if (known == null && path.StartsWith(Track.AudiusPrefix, StringComparison.Ordinal))
            known = Audius.Make(path.Substring(Track.AudiusPrefix.Length), title, artist, Web.Int(song, "duration"), null);
        if (known == null && path.StartsWith(Track.JamendoPrefix, StringComparison.Ordinal))
            known = Jamendo.Make(path.Substring(Track.JamendoPrefix.Length), title, artist, Web.Text(song, "album"), Web.Int(song, "duration"), null);
        if (known == null && id.Length == 11)
            known = YouTubeMusic.Make(id, title, artist, Web.Text(song, "album"), 0, Web.Int(song, "duration"), "https://i.ytimg.com/vi/" + id + "/hqdefault.jpg");
        return new WantedSong { Title = title, Artist = artist, Seconds = Web.Int(song, "duration"), Found = known };
    }

    // ── Sync: playlists and favorites stay the same on every device signed in to the account ──
    // sync.json remembers the library as it was after the last sync, so a sync sends only what changed since then
    // (a playlist missing here was deleted here). Each song of a synced playlist is kept with its path here, or with
    // none when it is not here (a file on another computer): those stay in the playlist on the account.

    private bool syncBusy, syncAgain;
    private string lastSyncExtra;              // recent and history as sent last
    private Dictionary<string, object> syncSnapshot;
    private bool syncSnapshotLoaded;
    private readonly System.Windows.Threading.DispatcherTimer syncEvery =
        new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };

    private string SyncFile { get { return System.IO.Path.Combine(dataDirectory, "sync.json"); } }

    private static long NowMs()
    {
        return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
    }

    private Dictionary<string, object> SyncSnapshot()
    {
        if (!syncSnapshotLoaded)
        {
            syncSnapshotLoaded = true;
            try
            {
                if (File.Exists(SyncFile)) syncSnapshot = Web.ParseJson(File.ReadAllText(SyncFile, Encoding.UTF8)) as Dictionary<string, object>;
            }
            catch (Exception) { syncSnapshot = null; }
        }
        if (syncSnapshot != null && Web.Text(syncSnapshot, "account") != (accountHandle ?? "")) return null;
        return syncSnapshot;
    }

    private void WriteSyncSnapshot()
    {
        try
        {
            if (syncSnapshot == null)
            {
                if (File.Exists(SyncFile)) File.Delete(SyncFile);
                return;
            }
            Directory.CreateDirectory(dataDirectory);
            string temporary = SyncFile + ".tmp";
            File.WriteAllText(temporary, new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue }.Serialize(syncSnapshot), new UTF8Encoding(false));
            if (File.Exists(SyncFile)) File.Replace(temporary, SyncFile, null);
            else File.Move(temporary, SyncFile);
        }
        catch (Exception) { }
    }

    // Signed out: the next account starts from what is here.
    private void ForgetSync()
    {
        syncSnapshotLoaded = true;
        syncSnapshot = null;
        lastSyncExtra = null;
        WriteSyncSnapshot();
    }

    private static string PlaylistState(PlaylistData playlist)
    {
        return new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue }.Serialize(new object[] { playlist.Name ?? "", playlist.Public, playlist.Paths ?? new List<string>() });
    }

    private object SnapshotPlaylist(Dictionary<string, object> snapshot, string id)
    {
        return snapshot == null ? null : Web.Child(Web.Child(snapshot, "playlists"), id);
    }

    private static string SongKey(object song)
    {
        if (Web.Text(song, "videoId").Length > 0) return "v:" + Web.Text(song, "videoId");
        if (Web.Text(song, "path").Length > 0) return "p:" + Web.Text(song, "path");
        return "t:" + Web.Text(song, "artist").ToLowerInvariant() + "|" + Web.Text(song, "title").ToLowerInvariant();
    }

    private Dictionary<string, object> SongFor(Track track)
    {
        Dictionary<string, object> song = new Dictionary<string, object>
        {
            { "title", track.Title ?? "" }, { "artist", track.ArtistMissing ? "" : track.Artist ?? "" },
        };
        if (!track.AlbumMissing && !String.IsNullOrEmpty(track.Album)) song["album"] = track.Album;
        if (track.DurationSeconds > 0) song["duration"] = (int)Math.Round(track.DurationSeconds);
        if (track.IsYouTube) song["videoId"] = YouTubeMusic.IdOf(track);
        else song["path"] = track.Path;
        return song;
    }

    // A song whose file is missing right now keeps its path, and its name lets it be found again elsewhere.
    private Dictionary<string, object> SongForPath(string path)
    {
        Track track;
        if (trackByPath.TryGetValue(path, out track)) return SongFor(track);
        return new Dictionary<string, object>
        {
            { "title", System.IO.Path.GetFileNameWithoutExtension(path) }, { "artist", "" }, { "path", path },
        };
    }

    private string SyncFingerprint()
    {
        StringBuilder text = new StringBuilder();
        foreach (PlaylistData playlist in playlists) text.Append(playlist.Id).Append('\u0001').Append(PlaylistState(playlist)).Append('\u0002');
        foreach (string path in favorites.OrderBy(p => p, StringComparer.OrdinalIgnoreCase)) text.Append(path).Append('\u0003');
        return text.ToString();
    }

    // Called whenever the library is saved: notes which playlists changed here, and syncs a little later.
    private void BackupSoon()
    {
        if (!SignedIn || restoringBackup) return;
        PushCollabsSoon();
        Dictionary<string, object> snapshot = SyncSnapshot();
        long now = NowMs();
        foreach (PlaylistData playlist in playlists.Where(p => !IsCollab(p)))
        {
            object known = SnapshotPlaylist(snapshot, playlist.Id);
            if (playlist.ChangedAt == 0 && (known == null || Web.Text(known, "state") != PlaylistState(playlist))) playlist.ChangedAt = now;
        }
        backupTimer.Stop();
        backupTimer.Start();
    }

    private void SyncTick()
    {
        if (SignedIn && !restoringBackup && !backupTimer.IsEnabled) BackupLibrary(false);
        PullCollabs();
    }

    // Syncs. now = true: asked for (a message when done), and also when nothing changed here.
    internal void BackupLibrary(bool now)
    {
        BackupLibrary(now, null);
    }

    private void BackupLibrary(bool now, Action<bool> done)
    {
        backupTimer.Stop();
        if (!syncEvery.IsEnabled)
        {
            syncEvery.Tick += delegate { SyncTick(); };
            syncEvery.Start();
        }
        if (!SignedIn || restoringBackup)
        {
            if (done != null) done(false);
            return;
        }
        if (syncBusy)
        {
            syncAgain = true;
            if (done != null) done(false);
            return;
        }
        Dictionary<string, object> snapshot = SyncSnapshot();
        bool first = snapshot == null;
        long stamp = NowMs();
        List<object> changed = new List<object>();
        HashSet<string> here = new HashSet<string>();
        foreach (PlaylistData playlist in playlists.Where(p => !IsCollab(p)))
        {
            here.Add(playlist.Id);
            object known = SnapshotPlaylist(snapshot, playlist.Id);
            if (!first && known != null && Web.Text(known, "state") == PlaylistState(playlist)) continue;
            List<object> items = known == null ? new List<object>() : Web.Items(Web.Child(known, "items")).ToList();
            Dictionary<string, object> byPath = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (object item in items)
                if (Web.Text(item, "path").Length > 0 && !byPath.ContainsKey(Web.Text(item, "path"))) byPath[Web.Text(item, "path")] = Web.Child(item, "song");
            List<object> songs = new List<object>();
            foreach (string path in playlist.Paths ?? new List<string>())
            {
                object song;
                songs.Add(byPath.TryGetValue(path, out song) ? song : SongForPath(path));
            }
            for (int i = 0; i < items.Count; i++)
                if (Web.Text(items[i], "path").Length == 0) songs.Insert(Math.Min(i, songs.Count), Web.Child(items[i], "song"));
            changed.Add(new Dictionary<string, object>
            {
                { "id", playlist.Id }, { "name", playlist.Name ?? "" }, { "public", playlist.Public },
                { "at", playlist.ChangedAt > 0 ? playlist.ChangedAt : stamp }, { "songs", songs },
            });
        }
        List<object> deleted = new List<object>();
        if (snapshot != null)
            foreach (string id in (Web.Child(snapshot, "playlists") as IDictionary<string, object> ?? new Dictionary<string, object>()).Keys)
                if (!here.Contains(id)) deleted.Add(new Dictionary<string, object> { { "id", id }, { "at", stamp } });
        IDictionary<string, object> knownFavorites = (snapshot == null ? null : Web.Child(snapshot, "favorites") as IDictionary<string, object>) ?? new Dictionary<string, object>();
        HashSet<string> knownPaths = new HashSet<string>(knownFavorites.Keys, StringComparer.OrdinalIgnoreCase);
        List<object> added = favorites.Where(p => !knownPaths.Contains(p)).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).Select(p => (object)SongForPath(p)).ToList();
        List<object> removed = knownFavorites.Where(f => !favorites.Contains(f.Key)).Select(f => f.Value).ToList();
        Dictionary<string, object> body = new Dictionary<string, object>
        {
            { "app", "windows" }, { "changed", changed }, { "deleted", deleted },
            { "favorites", new Dictionary<string, object> { { "added", added }, { "removed", removed } } },
        };
        if (first) body["first"] = true;
        List<object> recent = recentYouTube.Select(t => (object)SongFor(t)).ToList();
        List<object> history = TasteSongs().Cast<object>().ToList();
        string extra = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue }.Serialize(new object[] { recent, history });
        if (extra != lastSyncExtra)
        {
            body["recent"] = recent;
            body["history"] = history;
        }
        string token = accountToken, handle = accountHandle ?? "";
        string fingerprint = SyncFingerprint();
        syncBusy = true;
        AccountCall("POST", "/me/sync", body, delegate(object reply)
        {
            syncBusy = false;
            if (token != accountToken)
            {
                if (done != null) done(false);
                return;
            }
            lastSyncExtra = extra;
            if (accountMe is IDictionary<string, object>) ((IDictionary<string, object>)accountMe)["backedUp"] = Web.Child(reply, "updated");
            if (SyncFingerprint() == fingerprint) ApplySync(reply, handle);
            else syncAgain = true;
            if (now) ShowMessage(TP("prBackupDone"));
            if (IsAccountMode) RenderAccount();
            if (done != null) done(true);
            if (syncAgain)
            {
                syncAgain = false;
                BackupSoon();
            }
        }, delegate(Exception error)
        {
            syncBusy = false;
            if (now) ShowMessage(ProfileError(error));
            if (done != null) done(false);
        });
    }

    private string ResolveSyncPath(object song, HashSet<string> here)
    {
        string path = Web.Text(song, "path");
        if (path.Length > 0 && here.Contains(path)) return here.First(p => String.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        Track track = ResolveBackupSong(song);
        return track == null ? null : track.Path;
    }

    // The account's library becomes the library here.
    private void ApplySync(object reply, string handle)
    {
        string before = SyncFingerprint();
        HashSet<string> here = new HashSet<string>(favorites, StringComparer.OrdinalIgnoreCase);
        foreach (PlaylistData playlist in playlists) here.UnionWith(playlist.Paths ?? new List<string>());
        Dictionary<string, PlaylistData> mine = new Dictionary<string, PlaylistData>();
        foreach (PlaylistData playlist in playlists) if (!mine.ContainsKey(playlist.Id)) mine[playlist.Id] = playlist;
        List<PlaylistData> next = new List<PlaylistData>();
        Dictionary<string, object> snapshotPlaylists = new Dictionary<string, object>();
        foreach (object server in Web.Items(Web.Child(reply, "playlists")))
        {
            string id = Web.Text(server, "id");
            if (id.Length == 0 || snapshotPlaylists.ContainsKey(id)) continue;
            List<object> items = new List<object>();
            List<string> paths = new List<string>();
            foreach (object song in Web.Items(Web.Child(server, "songs")))
            {
                string path = ResolveSyncPath(song, here);
                if (path != null && paths.Contains(path, StringComparer.OrdinalIgnoreCase)) path = null;
                items.Add(new Dictionary<string, object> { { "path", path ?? "" }, { "song", song } });
                if (path != null) paths.Add(path);
            }
            PlaylistData local;
            if (!mine.TryGetValue(id, out local)) local = new PlaylistData { Id = id };
            local.Name = Web.Text(server, "name").Length > 0 ? Web.Text(server, "name") : "Playlist";
            local.Paths = paths;
            local.Public = Web.Text(server, "public") == "True";
            local.ChangedAt = 0;
            next.Add(local);
            snapshotPlaylists[id] = new Dictionary<string, object> { { "state", PlaylistState(local) }, { "items", items } };
        }
        Dictionary<string, object> snapshotFavorites = new Dictionary<string, object>();
        HashSet<string> nextFavorites = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (object song in Web.Items(Web.Child(reply, "favorites")))
        {
            string path = ResolveSyncPath(song, here);
            if (path == null || !nextFavorites.Add(path)) continue;
            snapshotFavorites[path] = SongKey(song);
        }
        if (recentYouTube.Count == 0)
        {
            foreach (object song in Web.Items(Web.Child(reply, "recent")))
            {
                Track track = ResolveBackupSong(song);
                if (track != null && IsKeptPath(track.Path) && !recentYouTube.Contains(track)) recentYouTube.Add(track);
            }
        }
        next.AddRange(playlists.Where(IsCollab));
        playlists.Clear();
        playlists.AddRange(next);
        favorites.Clear();
        favorites.UnionWith(nextFavorites);
        syncSnapshotLoaded = true;
        syncSnapshot = new Dictionary<string, object>
        {
            { "account", handle }, { "version", Web.Child(reply, "version") }, { "playlists", snapshotPlaylists }, { "favorites", snapshotFavorites },
        };
        WriteSyncSnapshot();
        if (SyncFingerprint() == before) return;
        restoringBackup = true;
        try { SaveState(); }
        finally { restoringBackup = false; }
        RebuildPlaylistButtons();
        RefreshTracks();
    }

    // After signing in: what is here and what the account keeps are joined, then kept in sync.
    internal void RestoreBackup()
    {
        if (syncSnapshot != null && Web.Text(syncSnapshot, "account") != (accountHandle ?? "")) ForgetSync();
        HashSet<string> namesBefore = new HashSet<string>(playlists.Select(p => p.Name ?? ""), StringComparer.CurrentCultureIgnoreCase);
        HashSet<string> favoritesBefore = new HashSet<string>(favorites, StringComparer.OrdinalIgnoreCase);
        lastSyncExtra = null;
        PullCollabs();
        ShowMessage(TP("prRestoring"));
        BackupLibrary(false, delegate(bool ok)
        {
            if (!ok) return;
            ShowMessage(String.Format(TP("prRestored"), playlists.Count(p => !namesBefore.Contains(p.Name ?? "")),
                favorites.Count(f => !favoritesBefore.Contains(f))));
        });
    }

    private Track ResolveBackupSong(object song)
    {
        WantedSong wanted = WantedFrom(song);
        if (wanted.Found != null) return IsKeptPath(wanted.Found.Path) ? RememberYouTube(wanted.Found) : wanted.Found;
        string title = Simplify(wanted.Title);
        if (title.Length == 0) return null;
        return allTracks.FirstOrDefault(t => Simplify(t.Title) == title && (wanted.Artist.Length == 0 || Simplify(t.ArtistMissing ? "" : t.Artist) == Simplify(wanted.Artist)));
    }
}
