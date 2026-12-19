using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

// ───── Home, daily mixes, Recap and share pictures ─────

// One time a song was listened to (at least half of it, or 30 seconds), kept on this computer only.
internal sealed class PlayRecord
{
    public DateTime When;           // UTC
    public int Seconds;             // how long it was actually heard
    public string Path = "", Title = "", Artist = "", Album = "";
    public bool HiRes, Lossless;
}

internal static class PlayLog
{
    private const int Kept = 60000;
    private static List<PlayRecord> records;
    private static readonly object Gate = new object();

    private static string FilePath { get { return System.IO.Path.Combine(AppInfo.DataDirectory, "plays.tsv"); } }

    public static List<PlayRecord> All
    {
        get
        {
            lock (Gate)
            {
                Load();
                return records;
            }
        }
    }

    private static void Load()
    {
        if (records != null) return;
        records = new List<PlayRecord>();
        try
        {
            if (!File.Exists(FilePath)) return;
            foreach (string line in File.ReadLines(FilePath, Encoding.UTF8))
            {
                string[] p = line.Split('\t');
                if (p.Length < 7) continue;
                long ticks;
                int seconds;
                if (!Int64.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks)) continue;
                if (!Int32.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out seconds)) continue;
                records.Add(new PlayRecord
                {
                    When = new DateTime(ticks, DateTimeKind.Utc), Seconds = seconds,
                    Path = p[2], Title = p[3], Artist = p[4], Album = p[5],
                    HiRes = p[6].Contains("h"), Lossless = p[6].Contains("l")
                });
            }
            if (records.Count > Kept) records.RemoveRange(0, records.Count - Kept);
        }
        catch
        {
        }
    }

    public static void Add(PlayRecord record)
    {
        lock (Gate)
        {
            Load();
            records.Add(record);
            try
            {
                string line = String.Join("\t", new[]
                {
                    record.When.Ticks.ToString(CultureInfo.InvariantCulture), record.Seconds.ToString(CultureInfo.InvariantCulture),
                    Clean(record.Path), Clean(record.Title), Clean(record.Artist), Clean(record.Album),
                    (record.HiRes ? "h" : "") + (record.Lossless ? "l" : "") + "-"
                });
                File.AppendAllText(FilePath, line + "\n", new UTF8Encoding(false));
            }
            catch
            {
            }
        }
    }

    private static string Clean(string text)
    {
        return (text ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
    }
}

internal static class HomeTexts
{
    private static readonly Dictionary<string, string> English = new Dictionary<string, string>
    {
        { "homeNav", "Home" }, { "homeEyebrow", "FOR YOU" },
        { "morning", "Good morning" }, { "afternoon", "Good afternoon" }, { "evening", "Good evening" }, { "night", "Good night" },
        { "recent", "Recently played" }, { "mixes", "Made for you" }, { "rediscover", "Albums to rediscover" },
        { "topArtists", "Your top artists lately" }, { "favorites", "Favorites" }, { "songs", "{0} songs" },
        { "mixName", "Daily Mix {0}" }, { "mixWith", "{0} and more" },
        { "welcomeTitle", "Welcome to Graxify" },
        { "welcomeText", "Add the folder with your music, or start with YouTube Music. Your home fills up as you listen." },
        { "welcomeFolder", "Add music folder" }, { "welcomeYouTube", "Open YouTube Music" },
        { "recapNav", "Recap" }, { "recapBanner", "Your {0} so far" }, { "recapBannerLine", "{0} min listened · top artist: {1}" },
        { "recapOpen", "See your Recap" }, { "recapMonth", "This month" }, { "recapYear", "This year" },
        { "recapTitle", "GRAXIFY RECAP" }, { "recapMinutes", "minutes listened" }, { "recapTopArtist", "TOP ARTIST" },
        { "recapTopSongs", "TOP SONGS" }, { "recapPlays", "plays" }, { "recapArtists", "artists" }, { "recapLossless", "lossless" },
        { "recapEmpty", "Nothing here yet. Play some music, and your Recap fills up by itself." },
        { "recapSave", "Save picture" }, { "recapCopy", "Copy picture" }, { "recapClose", "✕" },
        { "vibenight", "Night owl" }, { "vibemorning", "Early riser" }, { "vibeafternoon", "Afternoon groover" }, { "vibeevening", "Evening unwinder" },
        { "vibeLine", "Your vibe: {0}" },
        { "share", "Share" }, { "shareTip", "Make a picture of this song to share" }, { "listeningOn", "Listening on Graxify" },
        { "pictureSaved", "Picture saved to {0} and copied: paste it anywhere." }, { "pictureCopied", "Picture copied: paste it anywhere." },
        { "pictureFailed", "The picture could not be made: {0}" }, { "nothingToShare", "Play a song first." },
        { "hiRes", "Hi-Res" }, { "lossless", "Lossless" }, { "openPlayer", "Open the player (cover and lyrics)" },
        { "playAll", "▶ Play" }
    };

    private static readonly Dictionary<string, string> Indonesian = new Dictionary<string, string>
    {
        { "homeNav", "Beranda" }, { "homeEyebrow", "UNTUKMU" },
        { "morning", "Selamat pagi" }, { "afternoon", "Selamat siang" }, { "evening", "Selamat sore" }, { "night", "Selamat malam" },
        { "recent", "Baru diputar" }, { "mixes", "Dibuat untukmu" }, { "rediscover", "Album untuk didengar lagi" },
        { "topArtists", "Artis teratasmu belakangan ini" }, { "favorites", "Favorit" }, { "songs", "{0} lagu" },
        { "mixName", "Mix Harian {0}" }, { "mixWith", "{0} dan lainnya" },
        { "welcomeTitle", "Selamat datang di Graxify" },
        { "welcomeText", "Tambahkan folder musikmu, atau mulai dari YouTube Music. Beranda terisi sendiri seiring kamu mendengarkan." },
        { "welcomeFolder", "Tambah folder musik" }, { "welcomeYouTube", "Buka YouTube Music" },
        { "recapNav", "Recap" }, { "recapBanner", "{0}-mu sejauh ini" }, { "recapBannerLine", "{0} menit didengar · artis teratas: {1}" },
        { "recapOpen", "Lihat Recap-mu" }, { "recapMonth", "Bulan ini" }, { "recapYear", "Tahun ini" },
        { "recapTitle", "GRAXIFY RECAP" }, { "recapMinutes", "menit didengar" }, { "recapTopArtist", "ARTIS TERATAS" },
        { "recapTopSongs", "LAGU TERATAS" }, { "recapPlays", "putaran" }, { "recapArtists", "artis" }, { "recapLossless", "lossless" },
        { "recapEmpty", "Belum ada isinya. Putar musik, nanti Recap-mu terisi sendiri." },
        { "recapSave", "Simpan gambar" }, { "recapCopy", "Salin gambar" }, { "recapClose", "✕" },
        { "vibenight", "Burung hantu malam" }, { "vibemorning", "Si pagi ceria" }, { "vibeafternoon", "Penikmat siang" }, { "vibeevening", "Teman senja" },
        { "vibeLine", "Vibe-mu: {0}" },
        { "share", "Bagikan" }, { "shareTip", "Buat gambar lagu ini untuk dibagikan" }, { "listeningOn", "Lagi dengerin di Graxify" },
        { "pictureSaved", "Gambar disimpan di {0} dan sudah disalin: tinggal tempel di mana saja." }, { "pictureCopied", "Gambar disalin: tinggal tempel di mana saja." },
        { "pictureFailed", "Gambar tidak bisa dibuat: {0}" }, { "nothingToShare", "Putar lagu dulu." },
        { "hiRes", "Hi-Res" }, { "lossless", "Lossless" }, { "openPlayer", "Buka pemutar (cover dan lirik)" },
        { "playAll", "▶ Putar" }
    };

    public static string Get(string language, string key)
    {
        string text;
        if ((language == "id" ? Indonesian : English).TryGetValue(key, out text)) return text;
        return English.TryGetValue(key, out text) ? text : key;
    }
}

internal sealed partial class PlayerWindow
{
    private Button homeButton;
    private Grid homePanel;
    private StackPanel homeStack;
    private ScrollViewer homeScroll;
    private readonly Dictionary<string, List<Image>> homeWaiting = new Dictionary<string, List<Image>>(StringComparer.CurrentCultureIgnoreCase);

    // Listening time of the song playing now, so a play is only counted once it was really heard.
    private Track listenTrack;
    private double listenSeconds;
    private DateTime listenTick = DateTime.MinValue;

    private bool IsHomeMode { get { return libraryMode == "Home"; } }

    private string TH(string key)
    {
        return HomeTexts.Get(language, key);
    }

    // ── Counting plays ──

    // Called four times a second with the progress bar.
    private void TickListening()
    {
        DateTime now = DateTime.UtcNow;
        bool playing = engine.IsPlaying && currentTrack != null && !currentTrack.IsRadio;
        if (!playing)
        {
            listenTick = DateTime.MinValue;
            return;
        }
        if (listenTrack != currentTrack)
        {
            FlushListening();
            listenTrack = currentTrack;
            listenSeconds = 0;
        }
        if (listenTick != DateTime.MinValue)
        {
            double step = (now - listenTick).TotalSeconds;
            if (step > 0 && step < 5) listenSeconds += step;
        }
        listenTick = now;
        SocialTick();
    }

    private void FlushListening()
    {
        Track track = listenTrack;
        double heard = listenSeconds;
        listenTrack = null;
        listenSeconds = 0;
        if (track == null) return;
        double length = track.DurationSeconds > 0 ? track.DurationSeconds : 240;
        if (heard < Math.Min(30, Math.Max(10, length * 0.5))) return;
        PlayLog.Add(new PlayRecord
        {
            When = DateTime.UtcNow, Seconds = (int)Math.Round(heard), Path = track.Path ?? "",
            Title = track.Title ?? "", Artist = track.ArtistMissing ? "" : track.Artist ?? "", Album = track.AlbumMissing ? "" : track.Album ?? "",
            HiRes = IsHiRes(track), Lossless = IsLossless(track)
        });
    }

    private static bool IsHiRes(Track track)
    {
        return track != null && !track.IsOnline && (track.Bits > 16 || track.SampleRate > 48000);
    }

    private static bool IsLossless(Track track)
    {
        if (track == null || track.IsOnline) return false;
        string format = (track.Format ?? "").ToUpperInvariant();
        return format == "FLAC" || format == "WAV" || format == "AIFF" || format == "AIF" || format == "APE" || format == "WV" || (format == "M4A" && track.Bits > 0);
    }

    // "Hi-Res" or "Lossless" chip for the player; null for other songs.
    private Border QualityBadge(Track track, double size)
    {
        string text = IsHiRes(track) ? TH("hiRes") : IsLossless(track) ? TH("lossless") : null;
        if (text == null) return null;
        TextBlock label = MakeText(text.ToUpperInvariant(), size, "#E4DEFA", FontWeights.Bold);
        return new Border
        {
            Child = label,
            CornerRadius = new CornerRadius(size * 0.5),
            Padding = new Thickness(size * 0.75, size * 0.25, size * 0.75, size * 0.3),
            BorderBrush = MakeBrush("#5A5280"),
            BorderThickness = new Thickness(1),
            Background = MakeBrush("#2A2540"),
            HorizontalAlignment = HorizontalAlignment.Left
        };
    }

    // A song that was played before, by its path, if Graxify still knows it.
    private Track KnownTrack(string path)
    {
        Track track;
        if (String.IsNullOrEmpty(path)) return null;
        if (trackByPath.TryGetValue(path, out track)) return track;
        if (youTubeTracks.TryGetValue(path, out track)) return track;
        return null;
    }

    // ── Sidebar entry and page ──

    private Button MakeHomeButton()
    {
        homeButton = MakeButton("", "Transparent", "#DEDDE3", new Thickness(12, 9, 12, 9));
        homeButton.HorizontalContentAlignment = HorizontalAlignment.Left;
        homeButton.Click += delegate { SetLibraryMode("Home"); };
        return homeButton;
    }

    private void BuildHomePanel(Grid main)
    {
        homePanel = new Grid { Visibility = Visibility.Collapsed };
        Grid.SetRow(homePanel, 1);
        main.Children.Add(homePanel);
        homeScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        homeStack = new StackPanel { Margin = new Thickness(0, 0, 8, 12) };
        homeScroll.Content = homeStack;
        homePanel.Children.Add(homeScroll);
    }

    private void UpdateHomePage()
    {
        bool active = IsHomeMode;
        homeButton.Content = "⌂   " + TH("homeNav");
        homeButton.Background = MakeBrush(active ? "#26223A" : "Transparent");
        homeButton.Foreground = MakeBrush(active ? "#D4CCF5" : "#DEDDE3");
        homePanel.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        if (!active) return;
        libraryContent.Visibility = Visibility.Collapsed;
        viewSwitch.Visibility = Visibility.Collapsed;
        pageTitle.Text = Greeting();
        eyebrow.Text = TH("homeEyebrow");
        librarySummary.Text = DateTime.Now.ToString(language == "id" ? "dddd, d MMMM" : "dddd, MMMM d", CultureInfo.GetCultureInfo(language == "id" ? "id-ID" : "en-US"));
        searchHint.Text = T("searchHint");
    }

    private string Greeting()
    {
        int hour = DateTime.Now.Hour;
        string greeting = TH(hour < 11 ? "morning" : hour < 15 ? "afternoon" : hour < 19 ? "evening" : "night");
        string name = SignedIn && !String.IsNullOrWhiteSpace(accountName) ? accountName.Split(' ')[0] : "";
        return name.Length > 0 ? greeting + ", " + name : greeting;
    }

    // Rebuilt whenever the library changes; everything here comes from this computer (plays, library, favorites).
    private void RenderHome()
    {
        if (homeStack == null) return;
        if (searchBox.Text.Trim().Length > 0)
        {
            // Searching from Home searches the library.
            SetLibraryMode("Library");
            return;
        }
        homeWaiting.Clear();
        homeStack.Children.Clear();
        List<PlayRecord> log = PlayLog.All;

        if (allTracks.Count == 0 && log.Count == 0 && recentYouTube.Count == 0)
        {
            homeStack.Children.Add(WelcomeCard());
            return;
        }

        homeStack.Children.Add(QuickTiles(log));
        AddFriendsShelf();

        List<Track> recent = RecentForHome(log);
        if (recent.Count > 0) AddShelf(TH("recent"), recent.Select(TrackCard));

        List<KeyValuePair<string, List<Track>>> mixes = BuildMixes(log);
        if (mixes.Count > 0)
        {
            int index = 0;
            AddShelf(TH("mixes"), mixes.Select(mix => MixCard(++index, mix.Key, mix.Value)).ToList());
        }

        FrameworkElement banner = RecapBanner(log);
        if (banner != null) homeStack.Children.Add(banner);

        List<Track> artists = TopArtistsForHome(log);
        if (artists.Count > 0) AddShelf(TH("topArtists"), artists.Select(ArtistCard));

        List<Track> rediscover = RediscoverAlbums(log);
        if (rediscover.Count > 0) AddShelf(TH("rediscover"), rediscover.Select(TrackCard));
    }

    private FrameworkElement WelcomeCard()
    {
        Border card = new Border { Background = PanelBrush, CornerRadius = new CornerRadius(14), Padding = new Thickness(36), Margin = new Thickness(0, 10, 0, 0) };
        StackPanel stack = new StackPanel { MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Left };
        stack.Children.Add(MakeText(TH("welcomeTitle"), 24, "#F2F2F4", FontWeights.SemiBold));
        TextBlock text = MakeText(TH("welcomeText"), 13, "#A29EB6", null);
        text.TextWrapping = TextWrapping.Wrap;
        text.Margin = new Thickness(0, 10, 0, 22);
        stack.Children.Add(text);
        StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal };
        Button folder = MakeButton(TH("welcomeFolder"), "#AFA2EC", "#1B1730", new Thickness(16, 9, 16, 9));
        folder.FontWeight = FontWeights.SemiBold;
        folder.Click += delegate { ChooseMusicFolder(); };
        Button youTube = MakeButton(TH("welcomeYouTube"), "#26232F", "#E9E9EC", new Thickness(16, 9, 16, 9));
        youTube.Margin = new Thickness(10, 0, 0, 0);
        youTube.Click += delegate { SetLibraryMode("YouTube"); };
        buttons.Children.Add(folder);
        buttons.Children.Add(youTube);
        stack.Children.Add(buttons);
        card.Child = stack;
        return card;
    }

    // Small wide tiles at the top: favorites, Recap and the playlists, one click away.
    private FrameworkElement QuickTiles(List<PlayRecord> log)
    {
        UniformGrid grid = new UniformGrid { Columns = 3, Margin = new Thickness(-5, 4, -5, 6) };
        grid.Children.Add(QuickTile("♡", TH("favorites"), "#3A2F55", delegate { SetLibraryMode("Favorites"); }, delegate
        {
            List<Track> tracks = allTracks.Where(t => favorites.Contains(t.Path)).Concat(FavoriteYouTubeTracks()).ToList();
            if (tracks.Count > 0) StartPlayback(tracks, tracks[0]);
        }));
        grid.Children.Add(QuickTile("✦", TH("recapNav"), "#2B3352", delegate { ShowRecap(); }, null));
        foreach (PlaylistData playlist in playlists.Take(4))
        {
            PlaylistData chosen = playlist;
            grid.Children.Add(QuickTile("≡", playlist.Name, "#2A2C3A", delegate { OpenPlaylist(chosen); }, delegate { PlayPlaylist(chosen, false); }));
        }
        return grid;
    }

    private FrameworkElement QuickTile(string glyph, string name, string color, Action open, Action play)
    {
        Border tile = new Border { Background = MakeBrush("#1C1A24"), CornerRadius = new CornerRadius(8), Margin = new Thickness(5), Height = 56, Cursor = Cursors.Hand, ClipToBounds = true };
        Grid row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Border icon = new Border { Background = MakeBrush(color), CornerRadius = new CornerRadius(8, 0, 0, 8) };
        TextBlock glyphText = MakeText(glyph, 20, "#E4DEFA", null);
        glyphText.HorizontalAlignment = HorizontalAlignment.Center;
        glyphText.VerticalAlignment = VerticalAlignment.Center;
        icon.Child = glyphText;
        row.Children.Add(icon);
        TextBlock label = MakeText(name, 13, "#EEEDF4", FontWeights.SemiBold);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        label.Margin = new Thickness(14, 0, 8, 0);
        Grid.SetColumn(label, 1);
        row.Children.Add(label);
        if (play != null)
        {
            Button playButton = RoundPlayButton(30);
            playButton.Margin = new Thickness(0, 0, 12, 0);
            playButton.Visibility = Visibility.Hidden;
            playButton.Click += delegate { play(); };
            Grid.SetColumn(playButton, 2);
            row.Children.Add(playButton);
            tile.MouseEnter += delegate { playButton.Visibility = Visibility.Visible; };
            tile.MouseLeave += delegate { playButton.Visibility = Visibility.Hidden; };
        }
        tile.Child = row;
        tile.MouseEnter += delegate { tile.Background = MakeBrush("#24212E"); };
        tile.MouseLeave += delegate { tile.Background = MakeBrush("#1C1A24"); };
        tile.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs args)
        {
            if (args.OriginalSource is DependencyObject && FindAncestor<ButtonBase>((DependencyObject)args.OriginalSource) != null) return;
            open();
        };
        return tile;
    }

    private Button RoundPlayButton(double size)
    {
        Button button = MakeButton("▶", "#AFA2EC", "#1B1730", new Thickness(0));
        button.Width = size;
        button.Height = size;
        button.FontSize = size * 0.36;
        button.Padding = new Thickness(size * 0.08, 0, 0, 0);
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        FrameworkElementFactory circle = new FrameworkElementFactory(typeof(Border));
        circle.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        circle.SetValue(Border.CornerRadiusProperty, new CornerRadius(size / 2));
        circle.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        FrameworkElementFactory presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        circle.AppendChild(presenter);
        button.Template = new ControlTemplate(typeof(Button)) { VisualTree = circle };
        button.Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 3, Opacity = 0.45, Color = Colors.Black };
        return button;
    }

    // A heading with ‹ › on the right, then one row of cards that slides sideways.
    private void AddShelf(string title, IEnumerable<FrameworkElement> cards)
    {
        StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-10, 0, 0, 0) };
        foreach (FrameworkElement card in cards) row.Children.Add(card);
        ScrollViewer scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = row,
            Focusable = false
        };
        // The wheel scrolls the page; Shift+wheel slides the shelf.
        scroller.PreviewMouseWheel += delegate(object sender, MouseWheelEventArgs args)
        {
            args.Handled = true;
            if (Keyboard.Modifiers == ModifierKeys.Shift) scroller.ScrollToHorizontalOffset(scroller.HorizontalOffset - args.Delta);
            else homeScroll.ScrollToVerticalOffset(homeScroll.VerticalOffset - args.Delta);
        };

        Grid heading = new Grid { Margin = new Thickness(0, 22, 0, 10) };
        TextBlock text = MakeText(title, 19, "#F2F2F4", FontWeights.SemiBold);
        text.VerticalAlignment = VerticalAlignment.Center;
        heading.Children.Add(text);
        StackPanel arrows = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        Button back = ShelfArrow("‹");
        Button forward = ShelfArrow("›");
        back.Click += delegate { scroller.ScrollToHorizontalOffset(Math.Max(0, scroller.HorizontalOffset - scroller.ViewportWidth * 0.8)); };
        forward.Click += delegate { scroller.ScrollToHorizontalOffset(scroller.HorizontalOffset + scroller.ViewportWidth * 0.8); };
        arrows.Children.Add(back);
        arrows.Children.Add(forward);
        heading.Children.Add(arrows);
        // Arrows only when there is more than fits, and dimmed at either end.
        ScrollChangedEventHandler update = delegate
        {
            bool more = scroller.ExtentWidth > scroller.ViewportWidth + 1;
            arrows.Visibility = more ? Visibility.Visible : Visibility.Hidden;
            back.Opacity = scroller.HorizontalOffset > 1 ? 1 : 0.35;
            forward.Opacity = scroller.HorizontalOffset < scroller.ScrollableWidth - 1 ? 1 : 0.35;
        };
        scroller.ScrollChanged += update;
        homeStack.Children.Add(heading);
        homeStack.Children.Add(scroller);
    }

    private Button ShelfArrow(string glyph)
    {
        Button button = MakeButton(glyph, "#1F1D27", "#DEDDE3", new Thickness(0, 0, 0, 3));
        button.Width = 30;
        button.Height = 30;
        button.FontSize = 18;
        button.Margin = new Thickness(6, 0, 0, 0);
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        return button;
    }

    // A cover tile: the picture, a play button that shows on hover, then the title and one line under it.
    private FrameworkElement Card(string title, string subtitle, string coverKey, Track coverTrack, bool round, Brush fallback, UIElement fallbackContent, Action open, Action play)
    {
        const double size = 150;
        Border card = new Border { Width = size + 20, Padding = new Thickness(10), CornerRadius = new CornerRadius(10), Background = Brushes.Transparent, Cursor = Cursors.Hand };
        StackPanel stack = new StackPanel();
        Grid art = new Grid { Width = size, Height = size };
        Border picture = new Border
        {
            CornerRadius = new CornerRadius(round ? size / 2 : 8),
            Background = fallback ?? MakeBrush("#26232F"),
            ClipToBounds = true
        };
        Grid pictureGrid = new Grid();
        if (fallbackContent != null) pictureGrid.Children.Add(fallbackContent);
        Image image = new Image { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        pictureGrid.Children.Add(image);
        picture.Child = pictureGrid;
        // Round or rounded corners on the picture itself.
        picture.SizeChanged += delegate
        {
            image.Clip = new RectangleGeometry(new Rect(0, 0, picture.ActualWidth, picture.ActualHeight), round ? size / 2 : 8, round ? size / 2 : 8);
        };
        art.Children.Add(picture);
        if (coverKey != null && coverTrack != null) WantCover(coverKey, coverTrack, image);
        Button playButton = null;
        if (play != null)
        {
            playButton = RoundPlayButton(42);
            playButton.HorizontalAlignment = HorizontalAlignment.Right;
            playButton.VerticalAlignment = VerticalAlignment.Bottom;
            playButton.Margin = new Thickness(0, 0, 8, 8);
            playButton.Visibility = Visibility.Hidden;
            playButton.Click += delegate { play(); };
            art.Children.Add(playButton);
        }
        stack.Children.Add(art);
        TextBlock name = MakeText(title, 13, "#EEEDF4", FontWeights.SemiBold);
        name.Margin = new Thickness(0, 10, 0, 0);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        if (round) name.HorizontalAlignment = HorizontalAlignment.Center;
        stack.Children.Add(name);
        TextBlock line = MakeText(subtitle, 11.5, "#8F8B9E", null);
        line.Margin = new Thickness(0, 3, 0, 0);
        line.TextTrimming = TextTrimming.CharacterEllipsis;
        if (round) line.HorizontalAlignment = HorizontalAlignment.Center;
        stack.Children.Add(line);
        card.Child = stack;
        card.ToolTip = title + (String.IsNullOrEmpty(subtitle) ? "" : "\n" + subtitle);
        card.MouseEnter += delegate
        {
            card.Background = MakeBrush("#1C1A24");
            if (playButton != null) playButton.Visibility = Visibility.Visible;
        };
        card.MouseLeave += delegate
        {
            card.Background = Brushes.Transparent;
            if (playButton != null) playButton.Visibility = Visibility.Hidden;
        };
        card.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs args)
        {
            if (args.OriginalSource is DependencyObject && FindAncestor<ButtonBase>((DependencyObject)args.OriginalSource) != null) return;
            if (open != null) open();
        };
        return card;
    }

    // Covers come from the same background loader as the album grid.
    private void WantCover(string key, Track track, Image image)
    {
        ImageSource cached;
        if (thumbCache.TryGetValue(key, out cached))
        {
            image.Source = cached;
            return;
        }
        List<Image> waiting;
        if (!homeWaiting.TryGetValue(key, out waiting)) homeWaiting[key] = waiting = new List<Image>();
        waiting.Add(image);
        RequestThumb(key, track);
    }

    private void HomeThumbLoaded(string key, ImageSource image)
    {
        List<Image> waiting;
        if (!homeWaiting.TryGetValue(key, out waiting)) return;
        foreach (Image target in waiting) target.Source = image;
        homeWaiting.Remove(key);
    }

    private static string CoverKey(Track track)
    {
        return track.IsOnline ? "home\u0001" + (track.CoverId ?? track.Path) : track.AlbumKey;
    }

    // A local song stands for its album; an online song for itself.
    private FrameworkElement TrackCard(Track track)
    {
        if (track.IsOnline)
        {
            return Card(track.Title, track.Artist, CoverKey(track), track, false, null, NoteGlyph(), delegate { PlayHomeTrack(track); }, delegate { PlayHomeTrack(track); });
        }
        List<Track> album = AlbumTracks(track);
        return Card(track.Album, track.AlbumArtist, CoverKey(track), track, false, null, NoteGlyph(), delegate { OpenAlbumFromHome(track); },
            delegate { if (album.Count > 0) StartPlayback(album, album[0]); });
    }

    private FrameworkElement ArtistCard(Track track)
    {
        string artist = track.AlbumArtist;
        List<Track> songs = allTracks.Where(t => SameArtist(t, artist)).ToList();
        return Card(artist, String.Format(TH("songs"), songs.Count), CoverKey(track), track, true, null, NoteGlyph(), delegate { OpenArtistFromHome(artist); },
            delegate
            {
                if (songs.Count == 0) return;
                List<Track> shuffled = songs.OrderBy(t => random.Next()).ToList();
                StartPlayback(shuffled, shuffled[0]);
            });
    }

    private FrameworkElement MixCard(int number, string artists, List<Track> songs)
    {
        string[][] tones = { new[] { "#4B3F7A", "#2A2540" }, new[] { "#2F4A66", "#1F2738" }, new[] { "#5A3A55", "#2A1F2C" } };
        string[] tone = tones[(number - 1) % tones.Length];
        Brush fill = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(tone[0]), (Color)ColorConverter.ConvertFromString(tone[1]), 50);
        Grid face = new Grid();
        StackPanel label = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(14) };
        label.Children.Add(MakeText("MIX", 10, "#CFC8EE", FontWeights.Bold));
        label.Children.Add(MakeText(number.ToString(CultureInfo.InvariantCulture), 44, "#F5F4FB", FontWeights.Bold));
        face.Children.Add(label);
        TextBlock logo = MakeText("✦", 16, "#B9B0E6", null);
        logo.HorizontalAlignment = HorizontalAlignment.Right;
        logo.VerticalAlignment = VerticalAlignment.Top;
        logo.Margin = new Thickness(0, 10, 12, 0);
        face.Children.Add(logo);
        Action play = delegate { if (songs.Count > 0) StartPlayback(songs, songs[0]); };
        return Card(String.Format(TH("mixName"), number), String.Format(TH("mixWith"), artists), null, null, false, fill, face, play, play);
    }

    private static UIElement NoteGlyph()
    {
        TextBlock note = new TextBlock { Text = "♫", FontSize = 40, Foreground = new SolidColorBrush(Color.FromRgb(0x77, 0x72, 0x8A)) };
        note.HorizontalAlignment = HorizontalAlignment.Center;
        note.VerticalAlignment = VerticalAlignment.Center;
        return note;
    }

    private void PlayHomeTrack(Track track)
    {
        List<Track> list = new List<Track> { track };
        StartPlayback(list, track);
    }

    private List<Track> AlbumTracks(Track track)
    {
        string key = track.AlbumKey;
        return allTracks.Where(t => String.Equals(t.AlbumKey, key, StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(t => t.DiscNo).ThenBy(t => t.TrackNo).ThenBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private void OpenAlbumFromHome(Track track)
    {
        SetLibraryMode("Library");
        AlbumItem album;
        if (albumItems.TryGetValue(track.AlbumKey, out album) && album.Tracks != null && album.Tracks.Count > 0) OpenAlbum(album);
    }

    private void OpenArtistFromHome(string artist)
    {
        SetLibraryMode("Library");
        foreach (object item in artistList.Items)
        {
            ArtistItem entry = item as ArtistItem;
            if (entry != null && String.Equals(entry.Key, artist, StringComparison.CurrentCultureIgnoreCase))
            {
                artistList.SelectedItem = entry;
                artistList.ScrollIntoView(entry);
                return;
            }
        }
    }

    private static bool SameArtist(Track track, string artist)
    {
        return String.Equals(track.AlbumArtist, artist, StringComparison.CurrentCultureIgnoreCase)
            || String.Equals(track.Artist, artist, StringComparison.CurrentCultureIgnoreCase);
    }

    // ── What goes on the shelves ──

    private List<Track> RecentForHome(List<PlayRecord> log)
    {
        List<Track> result = new List<Track>();
        HashSet<string> seen = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        for (int i = log.Count - 1; i >= 0 && result.Count < 14; i--)
        {
            Track track = KnownTrack(log[i].Path);
            if (track == null) continue;
            if (seen.Add(track.IsOnline ? track.Path : track.AlbumKey)) result.Add(track);
        }
        foreach (Track track in recentYouTube)
        {
            if (result.Count >= 14) break;
            if (seen.Add(track.Path)) result.Add(track);
        }
        return result;
    }

    // Artists heard most in the last three months (favorites count too); without plays, the biggest in the library.
    private List<string> TopArtistNames(List<PlayRecord> log, int count)
    {
        Dictionary<string, double> score = new Dictionary<string, double>(StringComparer.CurrentCultureIgnoreCase);
        DateTime since = DateTime.UtcNow.AddDays(-90);
        foreach (PlayRecord record in log)
        {
            if (record.When < since || String.IsNullOrWhiteSpace(record.Artist)) continue;
            Track track = KnownTrack(record.Path);
            string artist = track != null && !track.IsOnline ? track.AlbumArtist : record.Artist;
            double value;
            score.TryGetValue(artist, out value);
            score[artist] = value + 1;
        }
        foreach (string path in favorites)
        {
            Track track = KnownTrack(path);
            if (track == null || track.ArtistMissing) continue;
            string artist = track.IsOnline ? track.Artist : track.AlbumArtist;
            double value;
            score.TryGetValue(artist, out value);
            score[artist] = value + 2;
        }
        if (score.Count < count)
        {
            foreach (IGrouping<string, Track> group in allTracks.Where(t => !t.ArtistMissing).GroupBy(t => t.AlbumArtist, StringComparer.CurrentCultureIgnoreCase))
                if (!score.ContainsKey(group.Key)) score[group.Key] = group.Count() * 0.01;
        }
        return score.OrderByDescending(pair => pair.Value).Select(pair => pair.Key).Where(name => !String.IsNullOrWhiteSpace(name)).Take(count).ToList();
    }

    private List<Track> TopArtistsForHome(List<PlayRecord> log)
    {
        List<Track> result = new List<Track>();
        foreach (string artist in TopArtistNames(log, 12))
        {
            Track sample = allTracks.FirstOrDefault(t => String.Equals(t.AlbumArtist, artist, StringComparison.CurrentCultureIgnoreCase));
            if (sample != null) result.Add(sample);
        }
        return result;
    }

    // Up to three mixes of three artists each: their songs here plus their online songs that were played, shuffled the same all day.
    private List<KeyValuePair<string, List<Track>>> BuildMixes(List<PlayRecord> log)
    {
        List<KeyValuePair<string, List<Track>>> mixes = new List<KeyValuePair<string, List<Track>>>();
        List<string> top = TopArtistNames(log, 9);
        int day = DateTime.Now.DayOfYear + DateTime.Now.Year * 400;
        List<Track> played = log.Select(r => KnownTrack(r.Path)).Where(t => t != null && t.IsOnline).Distinct().ToList();
        for (int i = 0; i * 3 < top.Count && mixes.Count < 3; i++)
        {
            List<string> seeds = top.Skip(i * 3).Take(3).ToList();
            List<Track> songs = allTracks.Where(t => seeds.Any(a => SameArtist(t, a)))
                .Concat(played.Where(t => seeds.Any(a => String.Equals(t.Artist, a, StringComparison.CurrentCultureIgnoreCase))))
                .Distinct().ToList();
            if (songs.Count < 5) continue;
            Random order = new Random(day + i);
            songs = songs.OrderBy(t => order.Next()).Take(50).ToList();
            mixes.Add(new KeyValuePair<string, List<Track>>(String.Join(", ", seeds.Take(2).ToArray()), songs));
        }
        return mixes;
    }

    private List<Track> RediscoverAlbums(List<PlayRecord> log)
    {
        DateTime since = DateTime.UtcNow.AddDays(-30);
        HashSet<string> heard = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (PlayRecord record in log)
        {
            if (record.When < since) continue;
            Track track = KnownTrack(record.Path);
            if (track != null) heard.Add(track.AlbumKey);
        }
        Random order = new Random(DateTime.Now.DayOfYear * 7 + DateTime.Now.Year);
        return allTracks.Where(t => !t.IsOnline && !heard.Contains(t.AlbumKey))
            .GroupBy(t => t.AlbumKey, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => g.First())
            .OrderBy(t => order.Next()).Take(12).ToList();
    }

    // ── Recap ──

    private sealed class RecapData
    {
        public string Period;
        public int Minutes, Plays, Artists, LosslessPercent;
        public List<KeyValuePair<string, int>> TopArtists = new List<KeyValuePair<string, int>>();
        public List<KeyValuePair<PlayRecord, int>> TopSongs = new List<KeyValuePair<PlayRecord, int>>();
        public string Vibe;
        public Track TopArtistTrack;
    }

    private Grid recapLayer;
    private Border recapHost;
    private bool recapYear;
    private FrameworkElement recapCard;

    private RecapData MakeRecap(bool year)
    {
        DateTime now = DateTime.Now;
        DateTime start = year ? new DateTime(now.Year, 1, 1) : new DateTime(now.Year, now.Month, 1);
        CultureInfo culture = CultureInfo.GetCultureInfo(language == "id" ? "id-ID" : "en-US");
        RecapData data = new RecapData { Period = year ? now.Year.ToString(CultureInfo.InvariantCulture) : now.ToString("MMMM yyyy", culture) };
        List<PlayRecord> plays = PlayLog.All.Where(r => r.When.ToLocalTime() >= start).ToList();
        data.Plays = plays.Count;
        data.Minutes = (int)Math.Round(plays.Sum(r => (double)r.Seconds) / 60);
        if (plays.Count == 0) return data;
        data.TopArtists = plays.Where(r => r.Artist.Length > 0).GroupBy(r => r.Artist, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new KeyValuePair<string, int>(g.First().Artist, g.Count())).OrderByDescending(p => p.Value).Take(5).ToList();
        data.Artists = plays.Where(r => r.Artist.Length > 0).Select(r => r.Artist).Distinct(StringComparer.CurrentCultureIgnoreCase).Count();
        data.TopSongs = plays.GroupBy(r => (r.Artist + "\u0001" + r.Title).ToLowerInvariant())
            .Select(g => new KeyValuePair<PlayRecord, int>(g.Last(), g.Count())).OrderByDescending(p => p.Value).Take(5).ToList();
        data.LosslessPercent = (int)Math.Round(100.0 * plays.Count(r => r.Lossless || r.HiRes) / plays.Count);
        int[] parts = new int[4];
        foreach (PlayRecord record in plays)
        {
            int hour = record.When.ToLocalTime().Hour;
            parts[hour >= 22 || hour < 5 ? 0 : hour < 12 ? 1 : hour < 18 ? 2 : 3]++;
        }
        string[] vibes = { "vibenight", "vibemorning", "vibeafternoon", "vibeevening" };
        data.Vibe = TH(vibes[Array.IndexOf(parts, parts.Max())]);
        if (data.TopArtists.Count > 0)
        {
            string top = data.TopArtists[0].Key;
            // A song of theirs with a cover, so the picture shows them.
            data.TopArtistTrack = allTracks.FirstOrDefault(t => t.CoverLength > 0 && SameArtist(t, top));
            if (data.TopArtistTrack == null)
            {
                PlayRecord record = plays.LastOrDefault(r => String.Equals(r.Artist, top, StringComparison.CurrentCultureIgnoreCase) && KnownTrack(r.Path) != null);
                data.TopArtistTrack = record == null ? null : KnownTrack(record.Path);
            }
        }
        return data;
    }

    private FrameworkElement RecapBanner(List<PlayRecord> log)
    {
        RecapData data = MakeRecap(false);
        if (data.Plays == 0) return null;
        Border banner = new Border
        {
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(26, 22, 26, 22),
            Margin = new Thickness(0, 26, 0, 0),
            Cursor = Cursors.Hand,
            Background = new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#2E2850"), (Color)ColorConverter.ConvertFromString("#1A2438"), 0)
        };
        Grid row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        StackPanel text = new StackPanel();
        text.Children.Add(MakeText("✦  RECAP", 10, "#B9B0E6", FontWeights.Bold));
        TextBlock title = MakeText(String.Format(TH("recapBanner"), data.Period), 22, "#F5F4FB", FontWeights.SemiBold);
        title.Margin = new Thickness(0, 6, 0, 4);
        text.Children.Add(title);
        string topArtist = data.TopArtists.Count > 0 ? data.TopArtists[0].Key : "—";
        text.Children.Add(MakeText(String.Format(TH("recapBannerLine"), data.Minutes.ToString("N0", CultureInfo.CurrentCulture), topArtist), 12.5, "#BFBAD0", null));
        row.Children.Add(text);
        Button open = MakeButton(TH("recapOpen"), "#AFA2EC", "#1B1730", new Thickness(16, 9, 16, 9));
        open.FontWeight = FontWeights.SemiBold;
        open.VerticalAlignment = VerticalAlignment.Center;
        open.Click += delegate { ShowRecap(); };
        Grid.SetColumn(open, 1);
        row.Children.Add(open);
        banner.Child = row;
        banner.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs args)
        {
            if (args.OriginalSource is DependencyObject && FindAncestor<ButtonBase>((DependencyObject)args.OriginalSource) != null) return;
            ShowRecap();
        };
        return banner;
    }

    // Covers the whole window above the transport bar, like the player.
    private void BuildRecapLayer(Grid root)
    {
        recapLayer = new Grid { Visibility = Visibility.Collapsed, Background = MakeBrush("#0F0E15") };
        Grid.SetRow(recapLayer, 0);
        Grid.SetColumn(recapLayer, 0);
        Grid.SetColumnSpan(recapLayer, 3);
        Panel.SetZIndex(recapLayer, 40);
        root.Children.Add(recapLayer);
        Grid layout = new Grid { Margin = new Thickness(28, 18, 28, 18) };
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        recapLayer.Children.Add(layout);
        DockPanel bar = new DockPanel { Margin = new Thickness(0, 0, 0, 14), LastChildFill = false };
        layout.Children.Add(bar);
        recapHost = new Border { HorizontalAlignment = HorizontalAlignment.Center };
        Grid.SetRow(recapHost, 1);
        layout.Children.Add(recapHost);
    }

    private void ShowRecap()
    {
        if (IsLyricsOpen) ToggleLyrics();
        recapLayer.Visibility = Visibility.Visible;
        RenderRecap();
    }

    private void HideRecap()
    {
        recapLayer.Visibility = Visibility.Collapsed;
        recapHost.Child = null;
        recapCard = null;
    }

    private bool IsRecapOpen { get { return recapLayer != null && recapLayer.Visibility == Visibility.Visible; } }

    private void RenderRecap()
    {
        DockPanel bar = (DockPanel)((Grid)recapLayer.Children[0]).Children[0];
        bar.Children.Clear();
        UIElement choice = MakeChoice(new[] { TH("recapMonth"), TH("recapYear") }, recapYear ? 1 : 0, delegate(int index)
        {
            recapYear = index == 1;
            RenderRecap();
        });
        bar.Children.Add(choice);
        Button close = MakeButton(TH("recapClose"), "Transparent", "#B0ADB9", new Thickness(12, 6, 12, 6));
        close.FontSize = 15;
        close.Click += delegate { HideRecap(); };
        DockPanel.SetDock(close, Dock.Right);
        bar.Children.Add(close);
        RecapData data = MakeRecap(recapYear);
        if (data.Plays > 0)
        {
            Button copy = MakeButton(TH("recapCopy"), "#26232F", "#E9E9EC", new Thickness(14, 7, 14, 7));
            copy.Margin = new Thickness(0, 0, 8, 0);
            copy.Click += delegate { ExportPicture(BuildRecapCard(data), 360, 640, null); };
            Button save = MakeButton(TH("recapSave"), "#AFA2EC", "#1B1730", new Thickness(14, 7, 14, 7));
            save.FontWeight = FontWeights.SemiBold;
            save.Margin = new Thickness(0, 0, 8, 0);
            save.Click += delegate { ExportPicture(BuildRecapCard(data), 360, 640, "Graxify-Recap-" + data.Period.Replace(' ', '-')); };
            DockPanel.SetDock(save, Dock.Right);
            DockPanel.SetDock(copy, Dock.Right);
            bar.Children.Add(save);
            bar.Children.Add(copy);
        }
        recapCard = BuildRecapCard(data);
        recapHost.Child = new Viewbox { Child = recapCard, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.Both };
    }

    // The Recap as a tall card (9:16), the same on screen and in the saved picture.
    private FrameworkElement BuildRecapCard(RecapData data)
    {
        Grid card = new Grid { Width = 360, Height = 640, Clip = new RectangleGeometry(new Rect(0, 0, 360, 640), 18, 18) };
        card.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(18),
            Background = new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#1C1830"), (Color)ColorConverter.ConvertFromString("#0E0D15"), 90)
        });
        Ellipse glow = new Ellipse { Width = 420, Height = 320, Margin = new Thickness(-120, -150, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        glow.Fill = new RadialGradientBrush(Color.FromArgb(0x70, 0x8E, 0x78, 0xE0), Color.FromArgb(0, 0x8E, 0x78, 0xE0));
        card.Children.Add(glow);
        StackPanel stack = new StackPanel { Margin = new Thickness(26, 26, 26, 22) };
        card.Children.Add(stack);
        StackPanel brand = new StackPanel { Orientation = Orientation.Horizontal };
        ImageSource logo = LoadAppLogo(64);
        if (logo != null) brand.Children.Add(new Image { Source = logo, Width = 22, Height = 22, Margin = new Thickness(0, 0, 8, 0) });
        TextBlock brandText = MakeText(TH("recapTitle"), 11, "#CFC8EE", FontWeights.Bold);
        brandText.VerticalAlignment = VerticalAlignment.Center;
        brand.Children.Add(brandText);
        stack.Children.Add(brand);
        TextBlock period = MakeText(data.Period, 15, "#A29EB6", FontWeights.SemiBold);
        period.Margin = new Thickness(0, 18, 0, 0);
        stack.Children.Add(period);

        if (data.Plays == 0)
        {
            TextBlock empty = MakeText(TH("recapEmpty"), 15, "#D4CCF5", null);
            empty.TextWrapping = TextWrapping.Wrap;
            empty.Margin = new Thickness(0, 140, 0, 0);
            stack.Children.Add(empty);
            return card;
        }

        TextBlock minutes = MakeText(data.Minutes.ToString("N0", CultureInfo.CurrentCulture), 64, "#F5F4FB", FontWeights.Bold);
        minutes.Margin = new Thickness(0, 2, 0, -6);
        stack.Children.Add(minutes);
        stack.Children.Add(MakeText(TH("recapMinutes"), 14, "#BFBAD0", null));

        if (data.TopArtists.Count > 0)
        {
            TextBlock heading = MakeText(TH("recapTopArtist"), 10, "#9A8CD8", FontWeights.Bold);
            heading.Margin = new Thickness(0, 26, 0, 8);
            stack.Children.Add(heading);
            StackPanel artistRow = new StackPanel { Orientation = Orientation.Horizontal };
            Border avatar = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(28), Background = MakeBrush("#2B2640"), ClipToBounds = true, Margin = new Thickness(0, 0, 12, 0) };
            Grid face = new Grid();
            TextBlock note = MakeText("♫", 22, "#C2B7F2", null);
            note.HorizontalAlignment = HorizontalAlignment.Center;
            note.VerticalAlignment = VerticalAlignment.Center;
            face.Children.Add(note);
            Image picture = new Image { Stretch = Stretch.UniformToFill, Clip = new EllipseGeometry(new Point(28, 28), 28, 28) };
            face.Children.Add(picture);
            avatar.Child = face;
            if (data.TopArtistTrack != null) WantCover(CoverKey(data.TopArtistTrack), data.TopArtistTrack, picture);
            artistRow.Children.Add(avatar);
            StackPanel names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            TextBlock top = MakeText(data.TopArtists[0].Key, 20, "#F5F4FB", FontWeights.SemiBold);
            top.TextTrimming = TextTrimming.CharacterEllipsis;
            top.MaxWidth = 230;
            names.Children.Add(top);
            names.Children.Add(MakeText(data.TopArtists[0].Value + " " + TH("recapPlays"), 11.5, "#A29EB6", null));
            artistRow.Children.Add(names);
            stack.Children.Add(artistRow);
        }

        TextBlock songsHeading = MakeText(TH("recapTopSongs"), 10, "#9A8CD8", FontWeights.Bold);
        songsHeading.Margin = new Thickness(0, 22, 0, 6);
        stack.Children.Add(songsHeading);
        int rank = 0;
        foreach (KeyValuePair<PlayRecord, int> song in data.TopSongs)
        {
            Grid line = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.Children.Add(MakeText((++rank).ToString(CultureInfo.InvariantCulture), 13, "#9A8CD8", FontWeights.Bold));
            StackPanel words = new StackPanel();
            TextBlock name = MakeText(song.Key.Title, 13, "#EEEDF4", FontWeights.SemiBold);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            words.Children.Add(name);
            TextBlock by = MakeText(song.Key.Artist, 10.5, "#8F8B9E", null);
            by.TextTrimming = TextTrimming.CharacterEllipsis;
            words.Children.Add(by);
            Grid.SetColumn(words, 1);
            line.Children.Add(words);
            stack.Children.Add(line);
        }

        Grid stats = new Grid { Margin = new Thickness(0, 18, 0, 0) };
        for (int i = 0; i < 3; i++) stats.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        string[,] values =
        {
            { data.Plays.ToString("N0", CultureInfo.CurrentCulture), TH("recapPlays") },
            { data.Artists.ToString("N0", CultureInfo.CurrentCulture), TH("recapArtists") },
            { data.LosslessPercent + "%", TH("recapLossless") }
        };
        for (int i = 0; i < 3; i++)
        {
            StackPanel cell = new StackPanel();
            cell.Children.Add(MakeText(values[i, 0], 20, "#F5F4FB", FontWeights.Bold));
            cell.Children.Add(MakeText(values[i, 1], 10.5, "#A29EB6", null));
            Grid.SetColumn(cell, i);
            stats.Children.Add(cell);
        }
        stack.Children.Add(stats);

        Border vibe = new Border
        {
            CornerRadius = new CornerRadius(12),
            Background = MakeBrush("#2A2540"),
            Padding = new Thickness(12, 5, 12, 6),
            Margin = new Thickness(0, 16, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = MakeText(String.Format(TH("vibeLine"), data.Vibe), 12, "#E4DEFA", FontWeights.SemiBold)
        };
        stack.Children.Add(vibe);

        TextBlock site = MakeText("graxify.my.id", 10.5, "#77728A", null);
        site.HorizontalAlignment = HorizontalAlignment.Right;
        site.VerticalAlignment = VerticalAlignment.Bottom;
        site.Margin = new Thickness(0, 0, 22, 16);
        card.Children.Add(site);
        return card;
    }

    // ── Share pictures ──

    // A square picture of the song playing now: its cover big, blurred behind, with the title and Graxify's name.
    private void ShareNowPlaying()
    {
        Track track = currentTrack;
        if (track == null)
        {
            ShowMessage(TH("nothingToShare"));
            return;
        }
        ThreadPool.QueueUserWorkItem(delegate
        {
            BitmapSource cover = null;
            try
            {
                byte[] data = TagReader.ReadCoverBytes(track);
                cover = data == null ? null : DecodeCoverAt(data, 720);
            }
            catch
            {
            }
            Dispatcher.BeginInvoke(new Action(delegate
            {
                string name = "Graxify-" + new string((track.Title ?? "song").Where(c => !System.IO.Path.GetInvalidFileNameChars().Contains(c)).Take(40).ToArray());
                ExportPicture(BuildShareCard(track, cover), 360, 360, name);
            }));
        });
    }

    private static BitmapSource DecodeCoverAt(byte[] data, int width)
    {
        BitmapImage bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        bitmap.DecodePixelWidth = width;
        bitmap.StreamSource = new MemoryStream(data);
        bitmap.EndInit();
        return Detached(bitmap);
    }

    private FrameworkElement BuildShareCard(Track track, BitmapSource cover)
    {
        Grid card = new Grid { Width = 360, Height = 360, ClipToBounds = true, Background = MakeBrush("#14121C") };
        if (cover != null)
        {
            card.Children.Add(new Image { Source = cover, Stretch = Stretch.UniformToFill, Margin = new Thickness(-60), Opacity = 0.55, Effect = new BlurEffect { Radius = 40 } });
        }
        card.Children.Add(new Border { Background = new LinearGradientBrush(Color.FromArgb(0x55, 0x0F, 0x0E, 0x15), Color.FromArgb(0xE6, 0x0F, 0x0E, 0x15), 90) });
        StackPanel stack = new StackPanel { Margin = new Thickness(28, 28, 28, 24) };
        card.Children.Add(stack);
        Border art = new Border { Width = 180, Height = 180, CornerRadius = new CornerRadius(12), Background = MakeBrush("#2B2640"), ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left };
        art.Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Opacity = 0.5, Color = Colors.Black };
        if (cover != null)
        {
            Image picture = new Image { Source = cover, Stretch = Stretch.UniformToFill };
            picture.Clip = new RectangleGeometry(new Rect(0, 0, 180, 180), 12, 12);
            art.Child = picture;
        }
        else art.Child = NoteGlyph();
        stack.Children.Add(art);
        TextBlock title = MakeText(track.Title, 22, "#F5F4FB", FontWeights.Bold);
        title.Margin = new Thickness(0, 18, 0, 2);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        stack.Children.Add(title);
        TextBlock artist = MakeText(track.Artist, 14, "#C8C3DA", null);
        artist.TextTrimming = TextTrimming.CharacterEllipsis;
        stack.Children.Add(artist);
        Grid footer = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        StackPanel brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        ImageSource logo = LoadAppLogo(64);
        if (logo != null) brand.Children.Add(new Image { Source = logo, Width = 18, Height = 18, Margin = new Thickness(0, 0, 7, 0) });
        TextBlock listening = MakeText(TH("listeningOn"), 11, "#BFBAD0", FontWeights.SemiBold);
        listening.VerticalAlignment = VerticalAlignment.Center;
        brand.Children.Add(listening);
        footer.Children.Add(brand);
        Border badge = QualityBadge(track, 9);
        if (badge != null)
        {
            badge.HorizontalAlignment = HorizontalAlignment.Right;
            badge.VerticalAlignment = VerticalAlignment.Center;
            footer.Children.Add(badge);
        }
        stack.Children.Add(footer);
        return card;
    }

    // Draws an element at three times its size (1080 px wide for the cards), copies it, and saves it when a name is given.
    private void ExportPicture(FrameworkElement element, double width, double height, string fileName)
    {
        try
        {
            element.Measure(new Size(width, height));
            element.Arrange(new Rect(0, 0, width, height));
            element.UpdateLayout();
            RenderTargetBitmap bitmap = new RenderTargetBitmap((int)(width * 3), (int)(height * 3), 288, 288, PixelFormats.Pbgra32);
            bitmap.Render(element);
            bitmap.Freeze();
            Clipboard.SetImage(bitmap);
            if (fileName == null)
            {
                ShowMessage(TH("pictureCopied"));
                return;
            }
            string folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Graxify");
            Directory.CreateDirectory(folder);
            string path = System.IO.Path.Combine(folder, fileName + ".png");
            PngBitmapEncoder encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (FileStream stream = File.Create(path)) encoder.Save(stream);
            ShowMessage(String.Format(TH("pictureSaved"), path));
        }
        catch (Exception error)
        {
            ShowMessage(String.Format(TH("pictureFailed"), error.Message));
        }
    }
}
