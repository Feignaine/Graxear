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
        { "prBackup", "BACKUP" },
        { "prBackupInfo", "Your playlists, favorites and listening history are kept with your account. Sign in on a new device, or after reinstalling Graxify, and they come back." },
        { "prBackedUp", "Backed up {0}" }, { "prNotBackedUp", "Not backed up yet" }, { "prBackupNow", "Back up now" },
        { "prBackupDone", "Library backed up" }, { "prRestoring", "Bringing back your library…" },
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
        { "prBackup", "CADANGAN" },
        { "prBackupInfo", "Playlist, favorit dan riwayat dengarmu disimpan di akunmu. Masuk di perangkat baru, atau setelah memasang ulang Graxify, dan semuanya kembali." },
        { "prBackedUp", "Dicadangkan {0}" }, { "prNotBackedUp", "Belum dicadangkan" }, { "prBackupNow", "Cadangkan sekarang" },
        { "prBackupDone", "Pustaka dicadangkan" }, { "prRestoring", "Mengembalikan pustakamu…" },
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
    private string lastBackup;                 // what was sent last, so an unchanged library is not sent again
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
        Ellipse circle = new Ellipse { Fill = MakeBrush("#2A3025") };
        box.Children.Add(circle);
        string letter = String.IsNullOrWhiteSpace(name) ? "?" : name.Trim().Substring(0, 1).ToUpper(CultureInfo.CurrentCulture);
        TextBlock initial = MakeText(letter, size * 0.42, "#C8F393", FontWeights.Bold);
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
        Button button = MakeButton(TP(on ? "prOn" : "prOff"), on ? "#B7F36B" : "#2A3025", on ? "#17200F" : "#AEB4B8", new Thickness(12, 4, 12, 4));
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
        TextBlock label = MakeText(text, 12.5, "#DDE1E3", null);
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
        Button change = MakeButton(TP("prPhoto"), "#2A3025", "#C8F393", new Thickness(12, 5, 12, 5));
        change.HorizontalAlignment = HorizontalAlignment.Left;
        change.Click += delegate { ChooseProfilePhoto(); };
        actions.Children.Add(change);
        if (photo != null)
        {
            Button remove = MakeButton(TP("prPhotoRemove"), "Transparent", "#AEB4B8", new Thickness(12, 5, 12, 5));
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
        }
    }

    private StackPanel CountsRow(string handle, int followers, int following)
    {
        StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 6) };
        Button a = MakeButton(String.Format(TP("prFollowers"), followers), "Transparent", "#DDE1E3", new Thickness(0, 2, 12, 2));
        a.Click += delegate { OpenFollowList(handle, "followers"); };
        Button b = MakeButton(String.Format(TP("prFollowing"), following), "Transparent", "#DDE1E3", new Thickness(0, 2, 0, 2));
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
        foreach (PlaylistData playlist in playlists)
        {
            PlaylistData captured = playlist;
            accountSide.Children.Add(SwitchRow(playlist.Name, playlist.Public, delegate
            {
                captured.Public = !captured.Public;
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
        Button now = MakeButton(TP("prBackupNow"), "#2A3025", "#C8F393", new Thickness(14, 6, 14, 6));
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
        Button back = MakeButton(TP("prBack"), "Transparent", "#C8F393", new Thickness(0, 2, 12, 2));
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
        TextBlock title = MakeText(name, 28, "#F2F4F5", FontWeights.Bold);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(title);
        text.Children.Add(MakeText("@" + handle, 13, "#818A90", null));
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
                ? MakeButton(TA("accUnfollow"), "#2A3025", "#DDE1E3", new Thickness(16, 7, 16, 7))
                : MakeButton(TA(followsYou ? "accFollowBack" : "accFollow"), "#B7F36B", "#17200F", new Thickness(16, 7, 16, 7));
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
                Button blend = MakeButton(TA("accBlend"), "#2A3025", "#C8F393", new Thickness(16, 7, 16, 7));
                blend.Margin = new Thickness(8, 0, 0, 0);
                blend.Click += delegate { MakeBlend(handle); };
                buttons.Children.Add(blend);
            }
        }
        text.Children.Add(buttons);
        head.Children.Add(text);
        accountLeft.Children.Add(head);

        accountLeft.Children.Add(Heading(TP("prPlaylists")));
        List<object> shown = Web.Items(Web.Child(profile, "playlists")).ToList();
        if (shown.Count == 0) accountLeft.Children.Add(Faint(TP("prNoPlaylists")));
        foreach (object playlist in shown)
        {
            string id = Web.Text(playlist, "id");
            Button row = MakeButton("", "Transparent", "#DDE1E3", new Thickness(8, 6, 8, 6));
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
            else art = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(6), Background = MakeBrush("#2A3025"), Child = MakeText("≡", 18, "#C8F393", null) };
            line.Children.Add(art);
            StackPanel words = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(MakeText(Web.Text(playlist, "name"), 13.5, "#E8EAEC", FontWeights.SemiBold));
            words.Children.Add(MakeText(String.Format(TP("prSongs"), Web.Int(playlist, "count")), 11.5, "#818A90", null));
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
        TextBlock title = MakeText(name, 26, "#F2F4F5", FontWeights.Bold);
        title.Margin = new Thickness(0, 6, 0, 0);
        accountLeft.Children.Add(title);
        List<object> songs = Web.Items(Web.Child(playlist, "songs")).ToList();
        accountLeft.Children.Add(MakeText(String.Format(TP("prBy"), owner) + " · " + String.Format(TP("prSongs"), songs.Count), 12.5, "#818A90", null));
        Button save = MakeButton(TP("prSave"), "#B7F36B", "#17200F", new Thickness(16, 7, 16, 7));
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
            row.Children.Add(MakeText(number.ToString(CultureInfo.InvariantCulture), 12, "#727B80", null));
            StackPanel words = new StackPanel();
            Grid.SetColumn(words, 1);
            words.Children.Add(MakeText(Web.Text(song, "title"), 13, "#E8EAEC", null));
            words.Children.Add(MakeText(Web.Text(song, "artist"), 11.5, "#818A90", null));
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

    // ── Backup ──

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

    private Dictionary<string, object> BuildBackup()
    {
        List<object> lists = new List<object>();
        foreach (PlaylistData playlist in playlists)
        {
            lists.Add(new Dictionary<string, object>
            {
                { "id", playlist.Id }, { "name", playlist.Name }, { "public", playlist.Public },
                { "songs", ResolvePlaylist(playlist).Select(SongFor).ToList() },
            });
        }
        List<object> favoriteSongs = new List<object>();
        foreach (string path in favorites)
        {
            Track track;
            if (trackByPath.TryGetValue(path, out track)) favoriteSongs.Add(SongFor(track));
        }
        return new Dictionary<string, object>
        {
            { "version", 1 }, { "app", "windows" }, { "playlists", lists }, { "favorites", favoriteSongs },
            { "recent", recentYouTube.Select(SongFor).ToList() }, { "history", TasteSongs() },
        };
    }

    // Called whenever the library is saved: the backup follows a little later, and only when something changed.
    private void BackupSoon()
    {
        if (!SignedIn || restoringBackup) return;
        backupTimer.Stop();
        backupTimer.Start();
    }

    internal void BackupLibrary(bool now)
    {
        backupTimer.Stop();
        if (!SignedIn || restoringBackup) return;
        Dictionary<string, object> data = BuildBackup();
        string text = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue }.Serialize(data);
        if (!now && text == lastBackup) return;
        AccountCall("PUT", "/me/backup", new Dictionary<string, object> { { "data", data } }, delegate(object reply)
        {
            lastBackup = text;
            if (accountMe is IDictionary<string, object>) ((IDictionary<string, object>)accountMe)["backedUp"] = Web.Child(reply, "updated");
            if (now) ShowMessage(TP("prBackupDone"));
            if (IsAccountMode) RenderAccount();
        }, delegate(Exception error) { if (now) ShowMessage(ProfileError(error)); });
    }

    // After signing in: what the account keeps comes back, added to what is already here; then the merged library is kept.
    internal void RestoreBackup()
    {
        string token = accountToken;
        restoringBackup = true;
        AccountCall("GET", "/me/backup", null, delegate(object reply)
        {
            object data = Web.Child(reply, "data");
            if (data == null || token != accountToken)
            {
                restoringBackup = false;
                BackupLibrary(false);
                return;
            }
            ShowMessage(TP("prRestoring"));
            int favoritesBack = 0;
            foreach (object song in Web.Items(Web.Child(data, "favorites")))
            {
                Track track = ResolveBackupSong(song);
                if (track != null && favorites.Add(track.Path)) favoritesBack++;
            }
            if (recentYouTube.Count == 0)
            {
                foreach (object song in Web.Items(Web.Child(data, "recent")))
                {
                    Track track = ResolveBackupSong(song);
                    if (track != null && track.IsYouTube && !recentYouTube.Contains(track)) recentYouTube.Add(track);
                }
            }
            Queue<object> missing = new Queue<object>();
            foreach (object playlist in Web.Items(Web.Child(data, "playlists")))
            {
                string id = Web.Text(playlist, "id"), name = Web.Text(playlist, "name");
                PlaylistData here = playlists.FirstOrDefault(p => p.Id == id) ??
                    playlists.FirstOrDefault(p => String.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase));
                if (here != null)
                {
                    if (Web.Text(playlist, "public") == "True") here.Public = true;
                    continue;
                }
                missing.Enqueue(playlist);
            }
            int playlistsBack = missing.Count;
            SaveState();
            RefreshTracks();
            RestoreNextPlaylist(missing, delegate
            {
                restoringBackup = false;
                SaveState();
                RebuildPlaylistButtons();
                RefreshTracks();
                ShowMessage(String.Format(TP("prRestored"), playlistsBack, favoritesBack));
                BackupLibrary(false);
            });
        }, delegate(Exception error) { restoringBackup = false; });
    }

    private Track ResolveBackupSong(object song)
    {
        WantedSong wanted = WantedFrom(song);
        if (wanted.Found != null) return wanted.Found.IsYouTube ? RememberYouTube(wanted.Found) : wanted.Found;
        string title = Simplify(wanted.Title);
        return allTracks.FirstOrDefault(t => Simplify(t.Title) == title && (wanted.Artist.Length == 0 || Simplify(t.ArtistMissing ? "" : t.Artist) == Simplify(wanted.Artist)));
    }

    // One playlist at a time: songs known here or on YouTube come straight back; others are looked up like an import.
    private void RestoreNextPlaylist(Queue<object> missing, Action done)
    {
        if (missing.Count == 0)
        {
            done();
            return;
        }
        object playlist = missing.Dequeue();
        WantedList list = new WantedList { Name = Web.Text(playlist, "name") };
        foreach (object song in Web.Items(Web.Child(playlist, "songs"))) list.Songs.Add(WantedFrom(song));
        bool shown = Web.Text(playlist, "public") == "True";
        string id = Web.Text(playlist, "id");
        Action<Track[]> keep = delegate(Track[] results)
        {
            PlaylistData made = new PlaylistData { Id = id.Length > 0 ? id : Guid.NewGuid().ToString("N"), Name = UniquePlaylistName(list.Name, null), Paths = new List<string>(), Public = shown };
            foreach (Track found in results)
            {
                if (found == null) continue;
                string path = (found.IsYouTube ? RememberYouTube(found) : found).Path;
                if (!made.Paths.Contains(path)) made.Paths.Add(path);
            }
            playlists.Add(made);
            RestoreNextPlaylist(missing, done);
        };
        if (list.Songs.Count == 0 || list.Songs.All(s => s.Found != null))
        {
            keep(list.Songs.Select(s => s.Found).ToArray());
            return;
        }
        MatchAndCreate(list, delegate(string name, Track[] results, Exception blocked) { keep(results); });
    }
}
