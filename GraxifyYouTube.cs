// Streaming from YouTube Music: search, song radio and the audio link of a song, through YouTube's own web API
// (the requests the YouTube Music website and YouTube's Apple Vision Pro app make). Nothing is downloaded to files.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

// A YouTube song kept in the settings because it is in favorites, a playlist or "Recently played".
[DataContract]
internal sealed class YouTubeSong
{
    [DataMember] public string Id { get; set; }
    [DataMember] public string Title { get; set; }
    [DataMember] public string Artist { get; set; }
    [DataMember] public string Album { get; set; }
    [DataMember] public int Year { get; set; }
    [DataMember] public double Seconds { get; set; }
    [DataMember] public string Cover { get; set; }
}

internal sealed class YouTubePage
{
    public List<Track> Tracks = new List<Track>();
    public string Continuation;
}

internal static class YouTubeMusic
{
    private const string MusicVersion = "1.20260804.16.00";
    private const string VisionVersion = "1.04";
    private const string VisionModel = "RealityDevice17,1";
    private const string VisionOs = "26.6.0.23O770";
    private const string BrowserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:140.0) Gecko/20100101 Firefox/140.0";
    // "Songs" filter of the YouTube Music search.
    private const string SongsFilter = "Eg-KAQwIARAAGAAgACgAMABqChAEEAUQAxAKEAk=";
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";

    private static readonly object gate = new object();
    private static readonly Dictionary<string, KeyValuePair<string, DateTime>> links = new Dictionary<string, KeyValuePair<string, DateTime>>();
    private static readonly Random random = new Random();
    private static string visitorData;

    public static string VisionAgent
    {
        get { return "com.google.visionos.youtube/" + VisionVersion + "(" + VisionModel + "; U; CPU visionOS 26_6_0 like Mac OS X; " + Country + ")"; }
    }

    private static string Country
    {
        get
        {
            try { return RegionInfo.CurrentRegion.TwoLetterISORegionName; }
            catch (ArgumentException) { return "US"; }
        }
    }

    // ── Search ──

    public static YouTubePage Search(string query)
    {
        Dictionary<string, object> body = Body(MusicClient());
        body["query"] = query;
        body["params"] = SongsFilter;
        object reply = Post("https://music.youtube.com/youtubei/v1/search?prettyPrint=false", body, MusicHeaders());
        object shelf = null;
        foreach (object section in Web.Items(Dig(reply, "contents", "tabbedSearchResultsRenderer", "tabs", 0, "tabRenderer", "content", "sectionListRenderer", "contents")))
        {
            shelf = Web.Child(section, "musicShelfRenderer");
            if (shelf != null) break;
        }
        return ReadShelf(shelf);
    }

    public static YouTubePage More(string continuation)
    {
        string token = Uri.EscapeDataString(continuation);
        object reply = Post("https://music.youtube.com/youtubei/v1/search?prettyPrint=false&ctoken=" + token + "&continuation=" + token + "&type=next",
            Body(MusicClient()), MusicHeaders());
        return ReadShelf(Dig(reply, "continuationContents", "musicShelfContinuation"));
    }

    private static YouTubePage ReadShelf(object shelf)
    {
        YouTubePage page = new YouTubePage();
        foreach (object entry in Web.Items(Web.Child(shelf, "contents")))
        {
            Track track = FromListItem(Web.Child(entry, "musicResponsiveListItemRenderer"));
            if (track != null) page.Tracks.Add(track);
        }
        page.Continuation = Text(Dig(shelf, "continuations", 0, "nextContinuationData", "continuation"));
        if (page.Continuation.Length == 0) page.Continuation = null;
        return page;
    }

    private static Track FromListItem(object item)
    {
        if (item == null) return null;
        string id = Text(Dig(item, "playlistItemData", "videoId"));
        if (id.Length == 0) id = Text(Dig(item, "flexColumns", 0, "musicResponsiveListItemFlexColumnRenderer", "text", "runs", 0, "navigationEndpoint", "watchEndpoint", "videoId"));
        if (id.Length == 0) return null;
        string title = RunsText(Dig(item, "flexColumns", 0, "musicResponsiveListItemFlexColumnRenderer", "text", "runs"));
        List<object> details = Web.Items(Dig(item, "flexColumns", 1, "musicResponsiveListItemFlexColumnRenderer", "text", "runs")).ToList();
        return Describe(id, title, details, Dig(item, "thumbnail", "musicThumbnailRenderer", "thumbnail", "thumbnails"));
    }

    // "Raisa • Handmade • 4:18" (artists, album, length; the album can be missing, and a year can come instead).
    private static Track Describe(string id, string title, List<object> runs, object thumbnails)
    {
        List<string> artists = new List<string>();
        string album = "", duration = "";
        int year = 0;
        foreach (object run in runs)
        {
            string text = Text(Web.Child(run, "text"));
            string page = Text(Dig(run, "navigationEndpoint", "browseEndpoint", "browseEndpointContextSupportedConfigs", "browseEndpointContextMusicConfig", "pageType"));
            if (page == "MUSIC_PAGE_TYPE_ARTIST" || page == "MUSIC_PAGE_TYPE_USER_CHANNEL") artists.Add(text);
            else if (page == "MUSIC_PAGE_TYPE_ALBUM") album = text;
            else if (Regex.IsMatch(text, @"^\d{1,2}(:\d{2}){1,2}$")) duration = text;
            else if (Regex.IsMatch(text, @"^(19|20)\d{2}$")) year = Int32.Parse(text, CultureInfo.InvariantCulture);
        }
        // Songs whose artist has no page: the first plain run is the artist.
        if (artists.Count == 0 && runs.Count > 0)
        {
            string first = Text(Web.Child(runs[0], "text"));
            if (first != duration && !first.Contains("•") && !first.EndsWith(" plays")) artists.Add(first);
        }
        return Make(id, title, String.Join(", ", artists.ToArray()), album, year, ParseDuration(duration), BestThumbnail(thumbnails));
    }

    // ── Song radio ──

    // Songs like this one, starting with the song itself (YouTube Music's "radio").
    public static List<Track> Radio(Track seed)
    {
        string id = IdOf(seed);
        Dictionary<string, object> body = Body(MusicClient());
        body["videoId"] = id;
        body["playlistId"] = "RDAMVM" + id;
        body["isAudioOnly"] = true;
        object reply = Post("https://music.youtube.com/youtubei/v1/next?prettyPrint=false", body, MusicHeaders());
        List<Track> tracks = new List<Track> { seed };
        foreach (object entry in Web.Items(Dig(reply, "contents", "singleColumnMusicWatchNextResultsRenderer", "tabbedRenderer", "watchNextTabbedResultsRenderer",
            "tabs", 0, "tabRenderer", "content", "musicQueueRenderer", "content", "playlistPanelRenderer", "contents")))
        {
            object video = Web.Child(entry, "playlistPanelVideoRenderer");
            string videoId = Text(Web.Child(video, "videoId"));
            if (videoId.Length == 0 || videoId == id || tracks.Any(t => IdOf(t) == videoId)) continue;
            Track track = Describe(videoId, RunsText(Dig(video, "title", "runs")), Web.Items(Dig(video, "longBylineText", "runs")).ToList(),
                Dig(video, "thumbnail", "thumbnails"));
            if (track.DurationSeconds <= 0) track.DurationSeconds = ParseDuration(RunsText(Dig(video, "lengthText", "runs")));
            tracks.Add(track);
        }
        return tracks;
    }

    // ── Playlists and albums on YouTube ──

    // Every song of a public or unlisted playlist (or an album's "OLAK5uy_…" playlist), page by page.
    public static List<Track> Playlist(string id, out string name)
    {
        Dictionary<string, object> body = Body(MusicClient());
        body["browseId"] = id.StartsWith("VL") ? id : "VL" + id;
        object reply = Post("https://music.youtube.com/youtubei/v1/browse?prettyPrint=false", body, MusicHeaders());
        name = RunsText(Dig(reply, "contents", "twoColumnBrowseResultsRenderer", "tabs", 0, "tabRenderer", "content", "sectionListRenderer",
            "contents", 0, "musicResponsiveHeaderRenderer", "title", "runs"));
        if (name.Length == 0) name = RunsText(Dig(reply, "header", "musicDetailHeaderRenderer", "title", "runs"));
        object shelf = null;
        foreach (object section in Web.Items(Dig(reply, "contents", "twoColumnBrowseResultsRenderer", "secondaryContents", "sectionListRenderer", "contents"))
            .Concat(Web.Items(Dig(reply, "contents", "singleColumnBrowseResultsRenderer", "tabs", 0, "tabRenderer", "content", "sectionListRenderer", "contents"))))
        {
            shelf = Web.Child(section, "musicPlaylistShelfRenderer") ?? Web.Child(section, "musicShelfRenderer");
            if (shelf != null) break;
        }
        if (shelf == null) throw new IOException("not-a-playlist");
        List<Track> tracks = new List<Track>();
        HashSet<string> seen = new HashSet<string>();
        IEnumerable<object> items = Web.Items(Web.Child(shelf, "contents"));
        for (int page = 0; page < 100; page++)
        {
            string token = null;
            foreach (object item in items)
            {
                object row = Web.Child(item, "musicResponsiveListItemRenderer");
                Track track = FromListItem(row);
                if (track != null && seen.Add(track.Path))
                {
                    // The length is in a later column (or a fixed one), depending on the playlist.
                    for (int column = 2; track.DurationSeconds <= 0 && column < 6; column++)
                        track.DurationSeconds = ParseDuration(RunsText(Dig(row, "flexColumns", column, "musicResponsiveListItemFlexColumnRenderer", "text", "runs")));
                    if (track.DurationSeconds <= 0)
                        track.DurationSeconds = ParseDuration(RunsText(Dig(row, "fixedColumns", 0, "musicResponsiveListItemFixedColumnRenderer", "text", "runs")));
                    tracks.Add(track);
                }
                string next = Text(Dig(item, "continuationItemRenderer", "continuationEndpoint", "continuationCommand", "token"));
                if (next.Length > 0) token = next;
            }
            if (token == null) break;
            Dictionary<string, object> more = Body(MusicClient());
            more["continuation"] = token;
            reply = Post("https://music.youtube.com/youtubei/v1/browse?prettyPrint=false", more, MusicHeaders());
            items = Web.Items(Dig(reply, "onResponseReceivedActions", 0, "appendContinuationItemsAction", "continuationItems"));
        }
        return tracks;
    }

    // ── The audio of a song ──

    // A link to the song's audio (AAC in MP4, which Windows can play), valid for a few hours.
    public static string AudioUrl(string id)
    {
        lock (gate)
        {
            KeyValuePair<string, DateTime> known;
            if (links.TryGetValue(id, out known) && DateTime.UtcNow - known.Value < TimeSpan.FromHours(2)) return known.Key;
        }
        Dictionary<string, object> body = Body(VisionClient(Visitor()));
        body["videoId"] = id;
        body["cpn"] = RandomText(16);
        body["contentCheckOk"] = true;
        body["racyCheckOk"] = true;
        Dictionary<string, string> headers = new Dictionary<string, string> { { "User-Agent", VisionAgent }, { "X-Goog-Api-Format-Version", "2" } };
        object reply = Post("https://youtubei.googleapis.com/youtubei/v1/player?prettyPrint=false&t=" + RandomText(12) + "&id=" + id, body, headers);
        string status = Text(Dig(reply, "playabilityStatus", "status"));
        if (status.Length > 0 && !String.Equals(status, "OK", StringComparison.OrdinalIgnoreCase))
        {
            string reason = Text(Dig(reply, "playabilityStatus", "reason"));
            if (reason.IndexOf("bot", StringComparison.OrdinalIgnoreCase) >= 0) throw new YouTubeBlockedException(reason);
            throw new IOException(reason.Length > 0 ? reason : "YouTube does not play this song (" + status + ").");
        }
        // AAC (itag 140, then 139): Windows decodes it without extra codecs.
        string url = null;
        foreach (string itag in new[] { "140", "139" })
        {
            foreach (object format in Web.Items(Dig(reply, "streamingData", "adaptiveFormats")))
            {
                if (Text(Web.Child(format, "itag")) != itag) continue;
                string audioTrack = Text(Dig(format, "audioTrack", "audioIsDefault"));
                if (audioTrack.Length > 0 && !String.Equals(audioTrack, "true", StringComparison.OrdinalIgnoreCase)) continue;
                url = Text(Web.Child(format, "url"));
                if (url.Length > 0) break;
            }
            if (!String.IsNullOrEmpty(url)) break;
        }
        if (String.IsNullOrEmpty(url)) throw new IOException("YouTube sent no audio for this song.");
        lock (gate) links[id] = new KeyValuePair<string, DateTime>(url, DateTime.UtcNow);
        return url;
    }

    // A refused link: the next one is asked for with a new visitor too, since YouTube can refuse all links of one.
    public static void Forget(string id)
    {
        lock (gate)
        {
            links.Remove(id);
            visitorData = null;
        }
    }

    private static string Visitor()
    {
        lock (gate) if (visitorData != null) return visitorData;
        Dictionary<string, string> headers = new Dictionary<string, string> { { "User-Agent", VisionAgent }, { "X-Goog-Api-Format-Version", "2" } };
        object reply = Post("https://www.youtube.com/youtubei/v1/visitor_id?prettyPrint=false", Body(VisionClient(null)), headers);
        string data = Text(Dig(reply, "responseContext", "visitorData"));
        if (data.Length == 0) throw new IOException("YouTube did not answer.");
        lock (gate) visitorData = data;
        return data;
    }

    // ── Tracks ──

    public static Track Make(string id, string title, string artist, string album, int year, double seconds, string cover)
    {
        Track track = new Track
        {
            Path = Track.YouTubePrefix + id,
            Title = String.IsNullOrEmpty(title) ? id : title,
            Artist = artist ?? "",
            Album = album ?? "",
            Year = year,
            DurationSeconds = seconds,
            Format = "AAC",
            Bitrate = 128,
            CoverId = cover
        };
        return track;
    }

    public static string IdOf(Track track)
    {
        return track.Path.Substring(Track.YouTubePrefix.Length);
    }

    public static YouTubeSong Save(Track track)
    {
        return new YouTubeSong { Id = track.IsAudius || track.IsJamendo ? track.Path : IdOf(track), Title = track.Title, Artist = track.ArtistMissing ? "" : track.Artist,
            Album = track.AlbumMissing ? "" : track.Album, Year = track.Year, Seconds = track.DurationSeconds, Cover = track.CoverId };
    }

    public static Track Load(YouTubeSong song)
    {
        if (song.Id.StartsWith(Track.AudiusPrefix, StringComparison.Ordinal))
            return Audius.Make(song.Id.Substring(Track.AudiusPrefix.Length), song.Title, song.Artist, song.Seconds, song.Cover);
        if (song.Id.StartsWith(Track.JamendoPrefix, StringComparison.Ordinal))
            return Jamendo.Make(song.Id.Substring(Track.JamendoPrefix.Length), song.Title, song.Artist, song.Album, song.Seconds, song.Cover);
        return Make(song.Id, song.Title, song.Artist, song.Album, song.Year, song.Seconds, song.Cover);
    }

    // ── Helpers ──

    private static string BestThumbnail(object thumbnails)
    {
        object best = Web.Items(thumbnails).OrderByDescending(t => Web.Number(t, "width", 0)).FirstOrDefault();
        string url = Text(Web.Child(best, "url"));
        if (url.Length == 0) return null;
        // YouTube Music covers come small ("=w120-h120-…"); ask for a big square one.
        return url.Contains("googleusercontent.com") ? Regex.Replace(url, @"=w\d+-h\d+.*$", "=w544-h544-l90-rj") : url;
    }

    public static double ParseDuration(string text)
    {
        double seconds = 0;
        if (!Regex.IsMatch(text ?? "", @"^\d+(:\d+)+$")) return 0;
        foreach (string part in text.Split(':')) seconds = seconds * 60 + Int32.Parse(part, CultureInfo.InvariantCulture);
        return seconds;
    }

    private static string RunsText(object runs)
    {
        return String.Join("", Web.Items(runs).Select(run => Text(Web.Child(run, "text"))).ToArray()).Trim();
    }

    private static string Text(object value)
    {
        return value == null ? "" : Convert.ToString(value, CultureInfo.InvariantCulture).Trim();
    }

    private static object Dig(object node, params object[] path)
    {
        foreach (object step in path)
        {
            if (node == null) return null;
            if (step is int)
            {
                List<object> list = Web.Items(node).ToList();
                int index = (int)step;
                node = index < list.Count ? list[index] : null;
            }
            else
            {
                node = Web.Child(node, (string)step);
            }
        }
        return node;
    }

    private static string RandomText(int length)
    {
        StringBuilder text = new StringBuilder();
        lock (random) for (int i = 0; i < length; i++) text.Append(Alphabet[random.Next(Alphabet.Length)]);
        return text.ToString();
    }

    private static Dictionary<string, object> MusicClient()
    {
        return new Dictionary<string, object>
        {
            { "clientName", "WEB_REMIX" }, { "clientVersion", MusicVersion }, { "hl", Language }, { "gl", Country },
            { "platform", "DESKTOP" }, { "utcOffsetMinutes", 0 }
        };
    }

    private static Dictionary<string, object> VisionClient(string visitor)
    {
        Dictionary<string, object> client = new Dictionary<string, object>
        {
            { "clientName", "VISIONOS" }, { "clientVersion", VisionVersion }, { "clientScreen", "WATCH" }, { "platform", "MOBILE" },
            { "deviceMake", "Apple" }, { "deviceModel", VisionModel }, { "osName", "visionOS" }, { "osVersion", VisionOs },
            { "hl", "en" }, { "gl", Country }, { "utcOffsetMinutes", 0 }
        };
        if (visitor != null) client["visitorData"] = visitor;
        return client;
    }

    private static string Language
    {
        get
        {
            string name = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            return name == "in" ? "id" : name;
        }
    }

    private static Dictionary<string, object> Body(Dictionary<string, object> client)
    {
        return new Dictionary<string, object>
        {
            { "context", new Dictionary<string, object>
                {
                    { "client", client },
                    { "request", new Dictionary<string, object> { { "internalExperimentFlags", new object[0] }, { "useSsl", true } } },
                    { "user", new Dictionary<string, object> { { "lockedSafetyMode", false } } }
                }
            }
        };
    }

    private static Dictionary<string, string> MusicHeaders()
    {
        return new Dictionary<string, string>
        {
            { "User-Agent", BrowserAgent }, { "Origin", "https://music.youtube.com" }, { "Referer", "https://music.youtube.com/" },
            { "X-YouTube-Client-Name", "67" }, { "X-YouTube-Client-Version", MusicVersion }
        };
    }

    private static object Post(string url, Dictionary<string, object> body, Dictionary<string, string> headers)
    {
        byte[] data = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(body));
        HttpWebRequest request = Web.Create(url, 15000);
        request.Method = "POST";
        request.ContentType = "application/json";
        request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
        foreach (KeyValuePair<string, string> header in headers)
        {
            if (header.Key == "User-Agent") request.UserAgent = header.Value;
            else if (header.Key == "Referer") request.Referer = header.Value;
            else request.Headers[header.Key] = header.Value;
        }
        request.ContentLength = data.Length;
        using (Stream stream = request.GetRequestStream()) stream.Write(data, 0, data.Length);
        try
        {
            using (WebResponse response = request.GetResponse())
            using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
            {
                string text = reader.ReadToEnd();
                // A web page instead of an answer: YouTube refuses this network (as with "confirm you're not a bot").
                if (text.TrimStart().StartsWith("<")) throw new YouTubeBlockedException("YouTube sent a web page instead of an answer.");
                return Web.ParseJson(text);
            }
        }
        catch (WebException ex)
        {
            HttpWebResponse response = ex.Response as HttpWebResponse;
            if (response != null && (int)response.StatusCode == 429) throw new YouTubeBlockedException("HTTP 429");
            throw;
        }
    }
}

// YouTube wants to confirm that the listener is not a bot (it does this for some networks).
internal sealed class YouTubeBlockedException : IOException
{
    public YouTubeBlockedException(string message) : base(message) { }
}

// One song in the YouTube Music list.
internal sealed class YouTubeItem : INotifyPropertyChanged
{
    private readonly Dispatcher dispatcher;
    private readonly Func<byte[], ImageSource> decode;
    private ImageSource cover;
    private bool coverRequested;
    private bool favorite;
    private bool playing;

    public YouTubeItem(Track track, Dispatcher dispatcher, Func<byte[], ImageSource> decode)
    {
        Track = track;
        this.dispatcher = dispatcher;
        this.decode = decode;
    }

    public Track Track { get; private set; }
    public string Title { get { return Track.Title; } }
    public string Duration { get { return Track.DurationSeconds > 0 ? Track.Duration : ""; } }
    public string StarTip { get; set; }

    public string Detail
    {
        get
        {
            List<string> parts = new List<string>();
            if (!Track.ArtistMissing) parts.Add(Track.Artist);
            if (!Track.AlbumMissing && Track.Album != Track.Title) parts.Add(Track.Album);
            if (Track.Year > 0) parts.Add(Track.YearText);
            return String.Join("  ·  ", parts.ToArray());
        }
    }

    public bool Favorite
    {
        get { return favorite; }
        set
        {
            favorite = value;
            Notify("Star");
            Notify("StarColor");
            Notify("StarTip");
        }
    }

    public bool Playing
    {
        get { return playing; }
        set
        {
            if (playing == value) return;
            playing = value;
            Notify("TitleColor");
        }
    }

    public string Star { get { return favorite ? "♥" : "♡"; } }
    public string StarColor { get { return favorite ? "#AFA2EC" : "#827F8B"; } }
    public string TitleColor { get { return playing ? "#AFA2EC" : "#E9E9EC"; } }

    // A small cover, fetched the first time the row is on screen.
    public ImageSource Cover
    {
        get
        {
            if (!coverRequested)
            {
                coverRequested = true;
                string url = Track.CoverId;
                if (!String.IsNullOrEmpty(url)) url = Regex.Replace(url, @"=w544-h544", "=w120-h120");
                ThreadPool.QueueUserWorkItem(delegate
                {
                    ImageSource image = decode(OnlineArt.ReadLogo(url));
                    if (image == null) return;
                    dispatcher.BeginInvoke(new Action(delegate
                    {
                        cover = image;
                        Notify("Cover");
                    }));
                });
            }
            return cover;
        }
    }

    public override string ToString()
    {
        return Title;
    }

    private void Notify(string name)
    {
        PropertyChangedEventHandler handler = PropertyChanged;
        if (handler != null) handler(this, new PropertyChangedEventArgs(name));
    }

    public event PropertyChangedEventHandler PropertyChanged;
}

internal sealed partial class PlayerWindow
{
    private const string YouTubeTemplate = @"
<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
  <Grid Height='52'>
    <Grid.ColumnDefinitions>
      <ColumnDefinition Width='44'/><ColumnDefinition Width='*'/><ColumnDefinition Width='Auto'/><ColumnDefinition Width='Auto'/>
    </Grid.ColumnDefinitions>
    <Border Width='42' Height='42' CornerRadius='6' Background='#2B2837'>
      <TextBlock Text='♪' FontSize='17' Foreground='#615F69' HorizontalAlignment='Center' VerticalAlignment='Center'/>
    </Border>
    <Border Width='42' Height='42' CornerRadius='6'>
      <Border.Background><ImageBrush ImageSource='{Binding Cover}' Stretch='UniformToFill'/></Border.Background>
    </Border>
    <StackPanel Grid.Column='1' VerticalAlignment='Center' Margin='12,0,8,0'>
      <TextBlock Text='{Binding Title}' FontSize='13' Foreground='{Binding TitleColor}' TextTrimming='CharacterEllipsis'/>
      <TextBlock Text='{Binding Detail}' FontSize='10.5' Foreground='#827F8B' TextTrimming='CharacterEllipsis' Margin='0,3,0,0'/>
    </StackPanel>
    <TextBlock Grid.Column='2' Text='{Binding Duration}' FontSize='11' Foreground='#827F8B' VerticalAlignment='Center' Margin='0,0,4,0'/>
    <Button Grid.Column='3' Content='{Binding Star}' Foreground='{Binding StarColor}' ToolTip='{Binding StarTip}' FontSize='17' Cursor='Hand' Focusable='False'>
      <Button.Template>
        <ControlTemplate TargetType='Button'>
          <Border Background='Transparent' Padding='12,6'><ContentPresenter/></Border>
        </ControlTemplate>
      </Button.Template>
    </Button>
  </Grid>
</DataTemplate>";

    private const int RecentLimit = 100;

    // Every YouTube song seen in this session, by path, so the same song is always the same Track.
    private readonly Dictionary<string, Track> youTubeTracks = new Dictionary<string, Track>(StringComparer.Ordinal);
    private readonly List<Track> recentYouTube = new List<Track>();
    private readonly DispatcherTimer youTubeTimer = new DispatcherTimer();
    private List<YouTubeItem> youTubeItems = new List<YouTubeItem>();
    private Button youTubeButton;
    private Grid youTubePanel;
    private StackPanel youTubeHeader;
    private ListBox youTubeList;
    private TextBlock youTubeNote;
    private Button youTubeRetryButton;
    private ContextMenu youTubeMenu;
    private int youTubeRequest;
    private string youTubeShown;
    private string youTubeProblem;
    private string youTubeContinuation;
    private bool youTubeLoadingMore;
    private Track youTubeRadioSeed;
    private List<Track> youTubeRadioTracks;
    private bool autoplay = true;
    private string autoplayFor;

    private bool IsYouTubeMode { get { return libraryMode == "YouTube"; } }

    // ───── Saved songs ─────

    private void LoadYouTubeState()
    {
        autoplay = savedState.Autoplay ?? true;
        onlineSource = savedState.OnlineSource == "audius" || savedState.OnlineSource == "jamendo" ? savedState.OnlineSource : "youtube";
        lyricsOnline = savedState.LyricsOnline ?? true;
        LoadJamState();
        LoadTrayState(savedState);
        LoadAccountState(savedState);
        if (savedState.YouTubeSongs != null)
            foreach (YouTubeSong song in savedState.YouTubeSongs)
                if (song != null && !String.IsNullOrEmpty(song.Id)) RememberYouTube(YouTubeMusic.Load(song));
        if (savedState.YouTubeRecent != null)
        {
            foreach (string id in savedState.YouTubeRecent)
            {
                Track track;
                if (id != null && youTubeTracks.TryGetValue(IsKeptPath(id) ? id : Track.YouTubePrefix + id, out track) && !recentYouTube.Contains(track)) recentYouTube.Add(track);
            }
        }
        youTubeTimer.Interval = TimeSpan.FromMilliseconds(500);
        youTubeTimer.Tick += delegate
        {
            youTubeTimer.Stop();
            LoadYouTube(false);
        };
    }

    // Only songs that are still used are kept: favorites, playlists and recently played.
    private void SaveYouTubeState(PlayerState state)
    {
        state.Autoplay = autoplay;
        state.OnlineSource = onlineSource;
        state.LyricsOnline = lyricsOnline;
        SaveJamState(state);
        SaveTrayState(state);
        SaveAccountState(state);
        HashSet<string> used = new HashSet<string>(favorites.Where(IsKeptPath));
        foreach (PlaylistData playlist in playlists) used.UnionWith(playlist.Paths.Where(IsKeptPath));
        used.UnionWith(OfflineStore.Saved().Where(path => path.StartsWith(Track.YouTubePrefix, StringComparison.Ordinal)));
        foreach (Track track in recentYouTube)
        {
            used.Add(track.Path);
            if (!youTubeTracks.ContainsKey(track.Path)) youTubeTracks[track.Path] = track;
        }
        state.YouTubeSongs = youTubeTracks.Values.Where(track => used.Contains(track.Path)).Select(YouTubeMusic.Save).ToList();
        state.YouTubeRecent = recentYouTube.Select(KeptId).ToList();
    }

    // The one Track for this song; songs from YouTube can be put in playlists and favorites like any other.
    private Track RememberYouTube(Track track)
    {
        Track known;
        if (youTubeTracks.TryGetValue(track.Path, out known))
        {
            if (known.DurationSeconds <= 0 && track.DurationSeconds > 0) known.DurationSeconds = track.DurationSeconds;
            if (known.AlbumMissing && !String.IsNullOrWhiteSpace(track.Album) && track.Album != T("unknownAlbum"))
            {
                known.Album = track.Album;
                known.AlbumMissing = false;
                if (known.Year == 0) known.Year = track.Year;
            }
            return known;
        }
        FinishTrack(track);
        LocalizeMissing(track);
        youTubeTracks[track.Path] = track;
        if (!trackByPath.ContainsKey(track.Path)) trackByPath[track.Path] = track;
        return track;
    }

    private IEnumerable<Track> FavoriteYouTubeTracks()
    {
        return youTubeTracks.Values.Where(track => favorites.Contains(track.Path));
    }

    // ───── Page ─────

    private Button MakeYouTubeButton()
    {
        youTubeButton = MakeButton("", "Transparent", "#DEDDE3", new Thickness(12, 9, 12, 9));
        youTubeButton.HorizontalContentAlignment = HorizontalAlignment.Left;
        youTubeButton.Click += delegate { SetLibraryMode("YouTube"); };
        return youTubeButton;
    }

    private void BuildYouTubePanel(Grid main)
    {
        youTubePanel = new Grid { Visibility = Visibility.Collapsed };
        youTubePanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        youTubePanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(youTubePanel, 1);
        main.Children.Add(youTubePanel);
        youTubeHeader = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        youTubePanel.Children.Add(youTubeHeader);

        youTubeList = MakeBrowserList();
        youTubeList.ItemTemplate = (DataTemplate)XamlReader.Parse(YouTubeTemplate);
        ScrollViewer.SetCanContentScroll(youTubeList, true);
        VirtualizingStackPanel.SetVirtualizationMode(youTubeList, VirtualizationMode.Recycling);
        Border box = new Border { Background = PanelBrush, CornerRadius = new CornerRadius(8), Padding = new Thickness(4, 6, 2, 6), Child = youTubeList };
        Grid.SetRow(box, 1);
        youTubePanel.Children.Add(box);
        youTubeList.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(delegate(object sender, RoutedEventArgs args)
        {
            YouTubeItem item = DataContextOf(args.OriginalSource) as YouTubeItem;
            if (item != null) ToggleYouTubeFavorite(item.Track);
        }));
        youTubeList.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs args)
        {
            if (FindAncestor<ButtonBase>(args.OriginalSource as DependencyObject) != null) return;
            YouTubeItem item = DataContextOf(args.OriginalSource) as YouTubeItem;
            if (item != null) PlayYouTubeItem(item);
        };
        youTubeList.KeyDown += delegate(object sender, KeyEventArgs args)
        {
            YouTubeItem item = youTubeList.SelectedItem as YouTubeItem;
            if (args.Key != Key.Enter || item == null) return;
            PlayYouTubeItem(item);
            args.Handled = true;
        };
        youTubeList.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(delegate(object sender, ScrollChangedEventArgs args)
        {
            if (args.ExtentHeight > 0 && args.VerticalOffset + args.ViewportHeight >= args.ExtentHeight - 4) LoadMoreYouTube();
        }));
        BuildYouTubeMenu();

        StackPanel note = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 400 };
        Grid.SetRow(note, 1);
        youTubePanel.Children.Add(note);
        youTubeNote = MakeText("", 13, "#95939E", null);
        youTubeNote.TextAlignment = TextAlignment.Center;
        youTubeNote.TextWrapping = TextWrapping.Wrap;
        note.Children.Add(youTubeNote);
        youTubeRetryButton = MakeSettingsAction("", false);
        youTubeRetryButton.HorizontalAlignment = HorizontalAlignment.Center;
        youTubeRetryButton.Margin = new Thickness(0, 12, 0, 0);
        youTubeRetryButton.Click += delegate { LoadYouTube(true); };
        note.Children.Add(youTubeRetryButton);
    }

    private void BuildYouTubeMenu()
    {
        youTubeMenu = new ContextMenu();
        youTubeList.ContextMenu = youTubeMenu;
        youTubeList.ContextMenuOpening += delegate(object sender, ContextMenuEventArgs args)
        {
            YouTubeItem item = DataContextOf(args.OriginalSource) as YouTubeItem ?? youTubeList.SelectedItem as YouTubeItem;
            if (item == null)
            {
                args.Handled = true;
                return;
            }
            youTubeList.SelectedItem = item;
            FillYouTubeMenu(youTubeMenu, item.Track, delegate { PlayYouTubeItem(item); });
        };
    }

    // Also used for YouTube songs in favorites and playlists.
    private void FillYouTubeMenu(ContextMenu menu, Track track, Action play)
    {
        menu.Items.Clear();
        MenuItem playItem = new MenuItem { Header = T("menuPlay") };
        playItem.Click += delegate { play(); };
        menu.Items.Add(playItem);
        MenuItem next = new MenuItem { Header = T("menuPlayNext") };
        next.Click += delegate
        {
            queue.Remove(track);
            queue.Insert(0, track);
            UpdateNext();
        };
        menu.Items.Add(next);
        MenuItem later = new MenuItem { Header = T("menuQueue") };
        later.Click += delegate
        {
            queue.Add(track);
            UpdateNext();
        };
        menu.Items.Add(later);
        MenuItem radio = new MenuItem { Header = T("ytSongRadio") };
        radio.Click += delegate { StartSongRadio(track); };
        menu.Items.Add(radio);
        if (InJam)
        {
            MenuItem toJam = new MenuItem { Header = TJ("menuAddToJam") };
            toJam.Click += delegate { AddToJam(new List<Track> { track }, false); };
            menu.Items.Add(toJam);
        }
        MenuItem playlist = new MenuItem { Header = T("menuAddToPlaylist") };
        FillPlaylistMenu(playlist, delegate { return new List<Track> { track }; });
        menu.Items.Add(playlist);
        menu.Items.Add(new Separator());
        MenuItem favorite = new MenuItem { Header = T(favorites.Contains(track.Path) ? "ytUnfavorite" : "ytFavorite") };
        favorite.Click += delegate { ToggleYouTubeFavorite(track); };
        menu.Items.Add(favorite);
    }

    private void UpdateYouTubePage()
    {
        bool active = IsYouTubeMode;
        youTubeButton.Content = T("ytNav");
        youTubeButton.Background = MakeBrush(active ? "#26223A" : "Transparent");
        youTubeButton.Foreground = MakeBrush(active ? "#D4CCF5" : "#DEDDE3");
        youTubePanel.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        if (!active) return;
        libraryContent.Visibility = Visibility.Collapsed;
        searchHint.Text = T("ytSearch");
        searchBox.ToolTip = null;
        pageTitle.Text = T("ytPage");
        eyebrow.Text = T("onlineHeading");
        viewSwitch.Visibility = Visibility.Collapsed;
        youTubeRetryButton.Content = T("retry");
        UpdateYouTubeHeader();
        UpdateYouTubeNote();
    }

    private void UpdateYouTubeHeader()
    {
        youTubeHeader.Children.Clear();
        string query = searchBox.Text.Trim();
        string title = youTubeRadioSeed != null ? String.Format(T("ytRadioOf"), youTubeRadioSeed.Title)
            : query.Length > 0 ? T("ytResults") : T("ytRecent");
        TextBlock label = MakeText(title, 14, "#DEDDE3", FontWeights.SemiBold);
        label.VerticalAlignment = VerticalAlignment.Center;
        youTubeHeader.Children.Add(label);
        if (youTubeRadioSeed != null)
        {
            Button close = MakeSettingsAction(T("ytCloseRadio"), false);
            close.Margin = new Thickness(12, 0, 0, 0);
            close.Click += delegate
            {
                youTubeRadioSeed = null;
                youTubeRadioTracks = null;
                LoadYouTube(true);
            };
            youTubeHeader.Children.Add(close);
        }
        Button smart = MakeSettingsAction(T(autoplay ? "ytAutoplayOn" : "ytAutoplayOff"), false);
        smart.Margin = new Thickness(12, 0, 0, 0);
        smart.ToolTip = T("autoplayTip");
        smart.Click += delegate { ToggleAutoplay(); };
        youTubeHeader.Children.Add(smart);
        if (youTubeRadioSeed == null) AddOnlineSourceButtons();
    }

    private void RefreshYouTube()
    {
        youTubeTimer.Stop();
        if (searchBox.Text.Trim().Length > 0 && youTubeRadioSeed != null)
        {
            youTubeRadioSeed = null;
            youTubeRadioTracks = null;
        }
        if (YouTubeKey() != youTubeShown) youTubeTimer.Start();
    }

    private string YouTubeKey()
    {
        return youTubeRadioSeed != null ? "radio\n" + youTubeRadioSeed.Path : "search\n" + onlineSource + "\n" + searchBox.Text.Trim();
    }

    private void LoadYouTube(bool force)
    {
        string key = YouTubeKey();
        if (!force && key == youTubeShown) return;
        youTubeShown = key;
        youTubeProblem = null;
        youTubeContinuation = null;
        youTubeLoadingMore = false;
        int request = ++youTubeRequest;
        UpdateYouTubeHeader();
        if (youTubeRadioSeed != null && youTubeRadioTracks != null)
        {
            ShowYouTube(youTubeRadioTracks, true);
            return;
        }
        string query = searchBox.Text.Trim();
        if (query.Length == 0)
        {
            ShowYouTube(recentYouTube, true);
            return;
        }
        youTubeItems = new List<YouTubeItem>();
        youTubeList.ItemsSource = null;
        youTubeProblem = "loading";
        UpdateYouTubeNote();
        string source = onlineSource;
        RunInBackground(delegate { return source == "audius" ? Audius.Search(query) : source == "jamendo" ? Jamendo.Search(query) : YouTubeMusic.Search(query); },
            delegate(YouTubePage page)
            {
                if (request != youTubeRequest) return;
                youTubeProblem = null;
                youTubeContinuation = page.Continuation;
                ShowYouTube(page.Tracks, true);
            },
            delegate(Exception error)
            {
                if (request != youTubeRequest) return;
                youTubeProblem = DescribeOnlineError(error);
                youTubeShown = null;
                UpdateYouTubeNote();
            });
    }

    private void LoadMoreYouTube()
    {
        if (youTubeContinuation == null || youTubeLoadingMore || youTubeRadioSeed != null) return;
        youTubeLoadingMore = true;
        string continuation = youTubeContinuation;
        int request = youTubeRequest;
        RunInBackground(delegate { return YouTubeMusic.More(continuation); },
            delegate(YouTubePage page)
            {
                if (request != youTubeRequest) return;
                youTubeLoadingMore = false;
                youTubeContinuation = page.Continuation;
                ShowYouTube(page.Tracks, false);
            },
            delegate
            {
                if (request != youTubeRequest) return;
                youTubeLoadingMore = false;
                youTubeContinuation = null;
            });
    }

    private void ShowYouTube(List<Track> tracks, bool replace)
    {
        List<YouTubeItem> items = replace ? new List<YouTubeItem>() : youTubeItems.ToList();
        HashSet<string> shown = new HashSet<string>(items.Select(item => item.Track.Path));
        foreach (Track found in tracks)
        {
            Track track = RememberYouTube(found);
            if (!shown.Add(track.Path)) continue;
            bool favorite = favorites.Contains(track.Path);
            items.Add(new YouTubeItem(track, Dispatcher, data => DecodeCover(data, 96))
            {
                Favorite = favorite,
                StarTip = T(favorite ? "ytUnfavorite" : "ytFavorite")
            });
        }
        double offset = 0;
        ScrollViewer scroller = FindDescendant<ScrollViewer>(youTubeList);
        if (!replace && scroller != null) offset = scroller.VerticalOffset;
        youTubeItems = items;
        youTubeList.ItemsSource = youTubeItems;
        if (replace && youTubeItems.Count > 0) youTubeList.ScrollIntoView(youTubeItems[0]);
        else if (scroller != null) scroller.ScrollToVerticalOffset(offset);
        MarkPlayingYouTube();
        UpdateYouTubeNote();
    }

    private void UpdateYouTubeNote()
    {
        bool failed = youTubeProblem != null && youTubeProblem != "loading";
        youTubeNote.Text = youTubeProblem == "loading" ? T(youTubeRadioSeed != null ? "ytRadioLoading" : "ytLoading")
            : failed ? T("ytError") + "\n" + youTubeProblem
            : youTubeItems.Count > 0 ? ""
            : T(searchBox.Text.Trim().Length == 0 && youTubeRadioSeed == null ? "ytNoRecent" : "noResultsTitle");
        youTubeRetryButton.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
        if (IsYouTubeMode) librarySummary.Text = T(onlineSource == "audius" ? "audiusCredit" : onlineSource == "jamendo" ? "jamendoCredit" : "ytCredit");
    }

    private void MarkPlayingYouTube()
    {
        string path = currentTrack != null && currentTrack.IsYouTube && (engine.IsActive || engine.IsOpening) ? currentTrack.Path : null;
        foreach (YouTubeItem item in youTubeItems) item.Playing = item.Track.Path == path;
        if (path == null || (recentYouTube.Count > 0 && recentYouTube[0] == currentTrack)) return;
        // Songs added by autoplay or song radio were not known yet; without this they were lost on the next start.
        if (!youTubeTracks.ContainsKey(currentTrack.Path)) youTubeTracks[currentTrack.Path] = currentTrack;
        recentYouTube.Remove(currentTrack);
        recentYouTube.Insert(0, currentTrack);
        if (recentYouTube.Count > RecentLimit) recentYouTube.RemoveRange(RecentLimit, recentYouTube.Count - RecentLimit);
        saveTimer.Stop();
        saveTimer.Start();
    }

    // The list on screen becomes the play order.
    private void PlayYouTubeItem(YouTubeItem item)
    {
        List<Track> tracks = youTubeItems.Select(other => other.Track).ToList();
        StartPlayback(tracks, item.Track);
    }

    private void ToggleYouTubeFavorite(Track track)
    {
        bool add = favorites.Add(track.Path);
        if (!add) favorites.Remove(track.Path);
        foreach (YouTubeItem item in youTubeItems.Where(item => item.Track == track))
        {
            item.StarTip = T(add ? "ytUnfavorite" : "ytFavorite");
            item.Favorite = add;
        }
        ShowMessage(T(add ? "ytFavoriteAdded" : "ytFavoriteRemoved"));
        UpdateNowPlaying();
        SaveState();
    }

    // Songs like this one. If it is playing, it goes on into the radio without starting over.
    private void StartSongRadio(Track seed)
    {
        bool local = !seed.IsYouTube;
        ShowMessage(T("ytRadioLoading"));
        RunInBackground(delegate { return SongRadio(seed); },
            delegate(List<Track> found)
            {
                List<Track> tracks = found.Select(RememberYouTube).ToList();
                if (tracks.Count == 0)
                {
                    ShowMessage(T("ytRadioEmpty"));
                    return;
                }
                if (local) tracks.Insert(0, seed);
                else tracks[0] = seed;
                youTubeRadioSeed = seed;
                youTubeRadioTracks = tracks;
                if (currentTrack == seed && (engine.IsActive || engine.IsOpening))
                {
                    playbackList = tracks;
                    shufflePlayed.Clear();
                    queue.Clear();
                    UpdateNext(true);
                }
                else
                {
                    StartPlayback(tracks, tracks[0]);
                }
                if (IsYouTubeMode) LoadYouTube(true);
                else SetLibraryMode("YouTube");
            },
            delegate(Exception error) { SetStatus("playbackFailure", DescribeOnlineError(error)); });
    }

    // For a song on this PC or the music server, the same song is looked up on YouTube Music first.
    private static List<Track> SongRadio(Track seed)
    {
        Track start = seed;
        if (!seed.IsYouTube)
        {
            string query = ((seed.ArtistMissing ? "" : seed.Artist) + " " + seed.Title).Trim();
            YouTubePage page = YouTubeMusic.Search(query);
            if (page.Tracks.Count == 0) return new List<Track>();
            start = page.Tracks[0];
            List<Track> radio = YouTubeMusic.Radio(start);
            if (SameSong(start, seed)) radio.RemoveAt(0);
            return radio;
        }
        return YouTubeMusic.Radio(start);
    }

    private static bool SameSong(Track a, Track b)
    {
        return String.Equals(Simplify(a.Title), Simplify(b.Title), StringComparison.Ordinal);
    }

    private static string Simplify(string text)
    {
        text = Regex.Replace((text ?? "").ToLowerInvariant(), @"[\(\[].*?[\)\]]", "");
        return Regex.Replace(text, @"[^\p{L}\p{N}]", "");
    }

    // ───── Smart autoplay ─────

    private void ToggleAutoplay()
    {
        autoplay = !autoplay;
        ShowMessage(T(autoplay ? "ytAutoplayOn" : "ytAutoplayOff"));
        if (IsYouTubeMode) UpdateYouTubeHeader();
        RefreshSettings();
        SaveState();
        if (autoplay && currentTrack != null) ExtendWithAutoplay(currentTrack);
    }

    private void AddYouTubeSettings()
    {
        AddSettingsRow(T("settingsAutoplay"), T("autoplayTip"), MakeSwitch(autoplay, delegate { ToggleAutoplay(); }));
        AddLyricsSettings();
        AddTraySettings();
    }

    // When the last song of the play order starts, songs like it are added after it, so the music never stops.
    private void ExtendWithAutoplay(Track track)
    {
        if (!autoplay || InJam || track == null || track.IsRadio || repeatMode != 0 || queue.Count > 0) return;
        if (ComputeNext() != null || autoplayFor == track.Path) return;
        autoplayFor = track.Path;
        HashSet<string> played = new HashSet<string>(playbackList.Concat(history).Select(t => t.IsYouTube ? t.Path : Simplify(t.Title)));
        RunInBackground(delegate { return SongRadio(track); },
            delegate(List<Track> found)
            {
                if (autoplayFor != track.Path) return;
                List<Track> added = found.Select(RememberYouTube)
                    .Where(t => !played.Contains(t.Path) && !played.Contains(Simplify(t.Title)) && t != track)
                    .Take(25).ToList();
                if (added.Count == 0) return;
                bool stopped = currentTrack == track && !engine.IsActive && !engine.IsOpening;
                List<Track> list = playbackList.ToList();
                if (!list.Contains(track)) list.Add(track);
                list.AddRange(added);
                playbackList = list;
                ShowMessage(String.Format(T("ytAutoplayAdded"), added.Count));
                if (stopped) PlayTrack(added[0], false);
                else if (currentTrack == track) UpdateNext(true);
            },
            delegate { if (autoplayFor == track.Path) autoplayFor = null; });
    }
}

// ───── Importing a playlist from Spotify, Apple Music, YouTube or a song list ─────

// One song of a playlist from elsewhere; it is looked up on this PC first, then on YouTube Music.
internal sealed class WantedSong
{
    public string Title = "";
    public string Artist = "";
    public double Seconds;
    public Track Found;   // already known (a YouTube playlist gives the songs themselves)
}

internal sealed class WantedList
{
    public string Name = "";
    public List<WantedSong> Songs = new List<WantedSong>();
}

internal static class PlaylistLinks
{
    private const string BrowserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/138.0.0.0 Safari/537.36";

    public static bool Understands(string text)
    {
        text = (text ?? "").Trim();
        return SpotifyId(text) != null || AppleLink(text) || YouTubeId(text) != null;
    }

    // Reads the list of songs behind a link. Throws IOException("not-a-playlist") for anything else.
    public static WantedList Read(string link)
    {
        link = link.Trim();
        string youTube = YouTubeId(link);
        if (youTube != null) return YouTube(youTube);
        string[] spotify = SpotifyId(link);
        if (spotify != null) return Spotify(spotify[0], spotify[1]);
        if (AppleLink(link)) return Apple(link);
        throw new IOException("not-a-playlist");
    }

    private static string YouTubeId(string link)
    {
        Match match = Regex.Match(link, @"^(https?://)?([a-z]+\.)?(youtube\.com|youtu\.be)/.*[?&]list=([A-Za-z0-9_-]{10,})", RegexOptions.IgnoreCase);
        if (match.Success) return match.Groups[4].Value;
        match = Regex.Match(link, @"^(PL|OLAK5uy_|RDCLAK)[A-Za-z0-9_-]{10,}$");
        return match.Success ? link : null;
    }

    private static string[] SpotifyId(string link)
    {
        Match match = Regex.Match(link, @"^(https?://)?open\.spotify\.com/(intl-[a-z-]+/)?(embed/)?(playlist|album)/([A-Za-z0-9]{22})", RegexOptions.IgnoreCase);
        if (match.Success) return new[] { match.Groups[4].Value.ToLowerInvariant(), match.Groups[5].Value };
        match = Regex.Match(link, @"^spotify:(playlist|album):([A-Za-z0-9]{22})$");
        return match.Success ? new[] { match.Groups[1].Value, match.Groups[2].Value } : null;
    }

    private static bool AppleLink(string link)
    {
        return Regex.IsMatch(link, @"^(https?://)?(music|itunes)\.apple\.com/[a-z]{2}/(playlist|album)/", RegexOptions.IgnoreCase);
    }

    private static WantedList YouTube(string id)
    {
        string name;
        List<Track> tracks = YouTubeMusic.Playlist(id, out name);
        WantedList list = new WantedList { Name = name };
        foreach (Track track in tracks)
            list.Songs.Add(new WantedSong { Title = track.Title, Artist = track.Artist, Seconds = track.DurationSeconds, Found = track });
        return list;
    }

    // The embedded player page lists the first 100 songs without signing in.
    private static WantedList Spotify(string kind, string id)
    {
        string page = Page("https://open.spotify.com/embed/" + kind + "/" + id);
        Match match = Regex.Match(page, "<script id=\"__NEXT_DATA__\" type=\"application/json\">(.*?)</script>", RegexOptions.Singleline);
        if (!match.Success) throw new IOException("not-a-playlist");
        object entity = Web.Child(Web.Child(Web.Child(Web.Child(Web.Child(Web.ParseJson(match.Groups[1].Value), "props"), "pageProps"), "state"), "data"), "entity");
        WantedList list = new WantedList { Name = Web.Text(entity, "name") };
        foreach (object item in Web.Items(Web.Child(entity, "trackList")))
        {
            string title = Web.Text(item, "title");
            if (title.Length == 0) continue;
            list.Songs.Add(new WantedSong { Title = title, Artist = Web.Text(item, "subtitle").Replace('\u00a0', ' '), Seconds = Web.Number(item, "duration", 0) / 1000 });
        }
        if (list.Songs.Count == 0) throw new IOException("not-a-playlist");
        return list;
    }

    private static WantedList Apple(string link)
    {
        if (!link.StartsWith("http", StringComparison.OrdinalIgnoreCase)) link = "https://" + link;
        string page = Page(link);
        Match match = Regex.Match(page, "<script type=\"application/json\" id=\"serialized-server-data\">(.*?)</script>", RegexOptions.Singleline);
        if (!match.Success) throw new IOException("not-a-playlist");
        WantedList list = new WantedList();
        Match title = Regex.Match(page, "<meta property=\"og:title\" content=\"([^\"]*)\"");
        if (title.Success)
            list.Name = Regex.Replace(WebUtility.HtmlDecode(title.Groups[1].Value), @"\s+(on|di|en|auf|sur|su|no|em)\s+Apple\s+Music$", "", RegexOptions.IgnoreCase).Trim();
        HashSet<string> seen = new HashSet<string>();
        FindAppleSongs(Web.ParseJson(match.Groups[1].Value), list.Songs, seen, 0);
        if (list.Songs.Count == 0) throw new IOException("not-a-playlist");
        return list;
    }

    private static void FindAppleSongs(object node, List<WantedSong> songs, HashSet<string> seen, int depth)
    {
        if (depth > 40) return;
        IDictionary<string, object> map = node as IDictionary<string, object>;
        if (map != null)
        {
            if (map.ContainsKey("title") && map.ContainsKey("artistName") && map.ContainsKey("duration"))
            {
                string title = Web.Text(node, "title"), artist = Web.Text(node, "artistName");
                if (title.Length > 0 && seen.Add(title + "\u0001" + artist))
                    songs.Add(new WantedSong { Title = title, Artist = artist, Seconds = Web.Number(node, "duration", 0) / 1000 });
                return;
            }
            foreach (object child in map.Values) FindAppleSongs(child, songs, seen, depth + 1);
            return;
        }
        if (node is string) return;
        System.Collections.IEnumerable items = node as System.Collections.IEnumerable;
        if (items != null) foreach (object child in items) FindAppleSongs(child, songs, seen, depth + 1);
    }

    private static string Page(string url)
    {
        HttpWebRequest request = Web.Create(url, 20000);
        request.UserAgent = BrowserAgent;
        request.Accept = "text/html,application/xhtml+xml";
        request.Headers["Accept-Language"] = "en-US,en;q=0.9";
        request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
        try
        {
            using (WebResponse response = request.GetResponse())
            using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                return reader.ReadToEnd();
        }
        catch (WebException ex)
        {
            HttpWebResponse response = ex.Response as HttpWebResponse;
            if (response != null && (response.StatusCode == HttpStatusCode.NotFound || response.StatusCode == HttpStatusCode.Forbidden || response.StatusCode == HttpStatusCode.Unauthorized))
                throw new IOException("private-playlist");
            throw;
        }
    }

    // A song list: "Artist - Title" lines, or a CSV from TuneMyMusic, Exportify and similar tools.
    public static WantedList FromText(string text, string name)
    {
        WantedList list = new WantedList { Name = name };
        List<string> lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim().TrimStart('\uFEFF')).Where(l => l.Length > 0).ToList();
        if (lines.Count == 0) return list;
        char separator = lines[0].Count(c => c == ';') > lines[0].Count(c => c == ',') ? ';' : ',';
        List<string> header = SplitCsv(lines[0], separator).Select(h => h.Trim().ToLowerInvariant()).ToList();
        int titleColumn = header.FindIndex(h => h == "track name" || h == "title" || h == "name" || h == "song" || h == "track" || h == "song name" || h == "judul");
        int artistColumn = header.FindIndex(h => h == "artist name" || h == "artist name(s)" || h == "artist" || h == "artists" || h == "artist(s)" || h == "artis");
        int lengthColumn = header.FindIndex(h => h == "duration (ms)" || h == "track duration (ms)" || h == "duration");
        if (titleColumn >= 0)
        {
            foreach (string line in lines.Skip(1))
            {
                List<string> cells = SplitCsv(line, separator);
                string title = titleColumn < cells.Count ? cells[titleColumn].Trim() : "";
                if (title.Length == 0) continue;
                WantedSong song = new WantedSong { Title = title, Artist = artistColumn >= 0 && artistColumn < cells.Count ? cells[artistColumn].Trim() : "" };
                double length;
                if (lengthColumn >= 0 && lengthColumn < cells.Count && Double.TryParse(cells[lengthColumn], NumberStyles.Float, CultureInfo.InvariantCulture, out length))
                    song.Seconds = header[lengthColumn].Contains("ms") ? length / 1000 : length;
                list.Songs.Add(song);
            }
            return list;
        }
        foreach (string raw in lines)
        {
            if (raw.StartsWith("#")) continue;
            string line = Regex.Replace(raw, @"^\d+[\.\)]\s+", "");
            Match match = Regex.Match(line, @"^(.+?)\s+[-–—]\s+(.+)$");
            if (match.Success) list.Songs.Add(new WantedSong { Artist = match.Groups[1].Value.Trim(), Title = match.Groups[2].Value.Trim() });
            else list.Songs.Add(new WantedSong { Title = line });
        }
        return list;
    }

    internal static List<string> SplitCsv(string line, char separator)
    {
        List<string> cells = new List<string>();
        StringBuilder cell = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { cell.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else cell.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == separator) { cells.Add(cell.ToString()); cell.Clear(); }
            else cell.Append(c);
        }
        cells.Add(cell.ToString());
        return cells;
    }
}

internal sealed partial class PlayerWindow
{
    private bool importingPlaylist;

    private void PromptPlaylistLink()
    {
        ShowDialog(T("importLinkTitle"), T("importLinkMessage"), "", T("importLinkConfirm"), false,
            delegate(string link) { ImportPlaylistLink(link); },
            delegate(string link) { return PlaylistLinks.Understands(link); });
    }

    private void ImportPlaylistLink(string link)
    {
        if (importingPlaylist)
        {
            ShowMessage(T("importBusy"));
            return;
        }
        importingPlaylist = true;
        ShowMessage(T("importReading"));
        RunInBackground(delegate { return PlaylistLinks.Read(link); },
            delegate(WantedList list) { MatchAndCreate(list); },
            delegate(Exception error)
            {
                importingPlaylist = false;
                ShowMessage(DescribeImportError(error));
            });
    }

    private void ImportSongList(string file)
    {
        WantedList list;
        try { list = PlaylistLinks.FromText(ReadPlaylistText(file), System.IO.Path.GetFileNameWithoutExtension(file)); }
        catch (Exception ex)
        {
            ShowMessage(String.Format(T("playlistFileError"), ex.Message));
            return;
        }
        if (importingPlaylist)
        {
            ShowMessage(T("importBusy"));
            return;
        }
        importingPlaylist = true;
        MatchAndCreate(list);
    }

    private string DescribeImportError(Exception error)
    {
        if (error.Message == "not-a-playlist") return T("importNotPlaylist");
        if (error.Message == "private-playlist") return T("importPrivate");
        return DescribeOnlineError(error);
    }

    // Each song: the same song on this PC or the music server if there is one, otherwise the best match on YouTube Music.
    private void MatchAndCreate(WantedList list)
    {
        MatchAndCreate(list, FinishImport);
    }

    private void MatchAndCreate(WantedList list, Action<string, Track[], Exception> finish)
    {
        if (list.Songs.Count == 0)
        {
            importingPlaylist = false;
            ShowMessage(T("importNotPlaylist"));
            return;
        }
        Dictionary<string, List<Track>> local = new Dictionary<string, List<Track>>();
        foreach (Track track in allTracks)
        {
            string key = Simplify(track.Title);
            if (key.Length == 0) continue;
            List<Track> same;
            if (!local.TryGetValue(key, out same)) local[key] = same = new List<Track>();
            same.Add(track);
        }
        Track[] results = new Track[list.Songs.Count];
        for (int i = 0; i < results.Length; i++)
        {
            WantedSong song = list.Songs[i];
            results[i] = song.Found != null ? null : FindLocal(song, local);
        }
        int total = list.Songs.Count, done = 0;
        string name = String.IsNullOrWhiteSpace(list.Name) ? T("importDefaultName") : list.Name.Trim();
        ShowMessage(String.Format(T("importProgress"), name, 0, total));
        ThreadPool.QueueUserWorkItem(delegate
        {
            int next = -1;
            Exception blocked = null;
            ThreadStart worker = delegate
            {
                while (true)
                {
                    int index = Interlocked.Increment(ref next);
                    if (index >= total || blocked != null) return;
                    WantedSong song = list.Songs[index];
                    if (song.Found != null) results[index] = song.Found;
                    else if (results[index] == null)
                    {
                        try { results[index] = FindOnYouTube(song); }
                        catch (YouTubeBlockedException ex) { blocked = ex; }
                        catch (Exception) { }
                    }
                    int count = Interlocked.Increment(ref done);
                    if (count % 5 == 0)
                        Dispatcher.BeginInvoke(new Action(delegate { ShowMessage(String.Format(T("importProgress"), name, Math.Min(count, total), total)); }));
                }
            };
            List<Thread> threads = new List<Thread>();
            for (int t = 0; t < 6; t++)
            {
                Thread thread = new Thread(worker) { IsBackground = true };
                thread.Start();
                threads.Add(thread);
            }
            foreach (Thread thread in threads) thread.Join();
            Dispatcher.BeginInvoke(new Action(delegate { finish(name, results, blocked); }));
        });
    }

    private void FinishImport(string name, Track[] results, Exception blocked)
    {
        importingPlaylist = false;
        List<string> paths = new List<string>();
        HashSet<string> seen = new HashSet<string>();
        foreach (Track found in results)
        {
            if (found == null) continue;
            Track track = found.IsYouTube ? RememberYouTube(found) : found;
            if (seen.Add(track.Path)) paths.Add(track.Path);
        }
        if (paths.Count == 0)
        {
            ShowMessage(blocked != null ? DescribeOnlineError(blocked) : T("importNothing"));
            return;
        }
        PlaylistData playlist = CreatePlaylist(name);
        playlist.Paths.AddRange(paths);
        SaveState();
        RebuildPlaylistButtons();
        OpenPlaylist(playlist);
        int missing = results.Count(r => r == null);
        string message = String.Format(T("importDone"), playlist.Name, results.Length - missing, results.Length);
        if (missing > 0) message += String.Format(T("importNotFound"), missing);
        ShowMessage(message);
    }

    private static Track FindLocal(WantedSong song, Dictionary<string, List<Track>> local)
    {
        List<Track> same;
        if (!local.TryGetValue(Simplify(song.Title), out same)) return null;
        string artist = Simplify(song.Artist);
        foreach (Track track in same)
            if (artist.Length == 0 || ArtistsOverlap(song.Artist, track.ArtistMissing ? "" : track.Artist)) return track;
        return null;
    }

    // Splits "A, B & C feat. D" into names and checks whether any name is shared.
    private static bool ArtistsOverlap(string a, string b)
    {
        Func<string, HashSet<string>> names = delegate(string text)
        {
            return new HashSet<string>(Regex.Split((text ?? "").ToLowerInvariant(), @"\s*(?:,|&|\band\b|\bx\b|\bfeat\.?|\bft\.?|\bwith\b|/|;|\+)\s*")
                .Select(Simplify).Where(n => n.Length > 0));
        };
        HashSet<string> first = names(a), second = names(b);
        if (first.Count == 0 || second.Count == 0) return false;
        if (first.Overlaps(second)) return true;
        string joinedA = Simplify(a), joinedB = Simplify(b);
        if (Math.Min(joinedA.Length, joinedB.Length) < 4) return false;
        return joinedA.Contains(joinedB) || joinedB.Contains(joinedA);
    }

    private static Track FindOnYouTube(WantedSong song)
    {
        string query = (song.Artist + " " + song.Title).Trim();
        YouTubePage page = null;
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                page = YouTubeMusic.Search(query);
                break;
            }
            catch (YouTubeBlockedException) { throw; }
            catch (Exception)
            {
                if (attempt >= 1) throw;
                Thread.Sleep(800);
            }
        }
        if (page.Tracks.Count == 0) return null;
        string title = Simplify(song.Title);
        Track best = null;
        int bestScore = -1;
        foreach (Track candidate in page.Tracks.Take(8))
        {
            int score = 0;
            string candidateTitle = Simplify(candidate.Title);
            if (candidateTitle == title) score += 4;
            else if (title.Length > 0 && candidateTitle.Length > 0 && (candidateTitle.Contains(title) || title.Contains(candidateTitle))) score += 2;
            bool sameArtist = ArtistsOverlap(song.Artist, candidate.Artist);
            bool sameLength = song.Seconds > 0 && candidate.DurationSeconds > 0 && Math.Abs(song.Seconds - candidate.DurationSeconds) <= 6;
            // The title has to agree, or else both the artist and the length.
            if (score == 0 && !(sameArtist && sameLength)) continue;
            if (sameArtist) score += 3;
            if (sameLength) score += 2;
            // Versions the list did not ask for.
            string wanted = (song.Title ?? "").ToLowerInvariant(), got = (candidate.Title ?? "").ToLowerInvariant();
            foreach (string kind in new[] { "sped up", "slowed", "remix", "live", "karaoke", "instrumental", "cover", "acoustic", "nightcore" })
                if (got.Contains(kind) && !wanted.Contains(kind)) score -= 3;
            if (score > bestScore)
            {
                bestScore = score;
                best = candidate;
            }
        }
        // Nothing alike at all: better left out than a wrong song.
        return bestScore >= 3 ? best : null;
    }
}
