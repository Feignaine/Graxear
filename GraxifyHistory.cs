using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

// ───── Importing listening history from Spotify, YouTube Music (Google Takeout) and Apple Music ─────

// One song from someone's listening history, with every play of it added up.
internal sealed class HeardSong
{
    public string Title = "";
    public string Artist = "";
    public string VideoId;          // YouTube Music history names the song itself
    public int Plays;
    public DateTime Last = DateTime.MinValue;
}

internal static class ListeningHistory
{
    private const long LargestFile = 200L * 1024 * 1024;
    private const int ShortestPlayMs = 30000;   // shorter plays are skips, as Spotify counts them

    private static readonly string[] WatchedWords =
    {
        "Watched ", "Menonton ", "Ditonton ", "Visto ", "Has visto ", "Vu ", "Vous avez regardé ", "Angesehen: ", "hat angesehen ",
        "Assistiu a ", "Assistiu ", "Hai guardato ", "Bekeken: ", "Просмотрено: ", "İzlendi: ", "Đã xem ", "ดู "
    };

    // Reads every file picked: exports as they come (.zip, also a zip inside a zip as Apple sends it) or the files inside.
    public static List<HeardSong> Read(IEnumerable<string> files)
    {
        Dictionary<string, HeardSong> songs = new Dictionary<string, HeardSong>(StringComparer.Ordinal);
        int order = 0;
        foreach (string file in files)
        {
            if (String.Equals(Path.GetExtension(file), ".zip", StringComparison.OrdinalIgnoreCase))
                using (FileStream stream = File.OpenRead(file)) ReadZip(stream, songs, ref order, 0);
            else ReadText(Path.GetFileName(file), File.ReadAllText(file, Encoding.UTF8), songs, ref order);
        }
        return songs.Values.ToList();
    }

    private static void ReadZip(Stream stream, Dictionary<string, HeardSong> songs, ref int order, int depth)
    {
        using (ZipArchive zip = new ZipArchive(stream, ZipArchiveMode.Read))
        {
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                if (entry.Length > LargestFile) continue;
                string type = Path.GetExtension(entry.Name).ToLowerInvariant();
                if (type == ".zip" && depth < 2)
                {
                    using (MemoryStream inner = new MemoryStream())
                    {
                        using (Stream source = entry.Open()) source.CopyTo(inner);
                        inner.Position = 0;
                        try { ReadZip(inner, songs, ref order, depth + 1); }
                        catch (InvalidDataException) { }
                    }
                }
                else if ((type == ".json" || type == ".html" || type == ".csv") && LooksLikeHistory(entry.FullName))
                {
                    string text;
                    using (StreamReader reader = new StreamReader(entry.Open(), Encoding.UTF8)) text = reader.ReadToEnd();
                    ReadText(entry.Name, text, songs, ref order);
                }
            }
        }
    }

    // Exports hold much more than plays (photos, payments); only what can be listening history is read.
    private static bool LooksLikeHistory(string path)
    {
        return Regex.IsMatch(path, @"streaming|history|histori|riwayat|youtube|play activity|play history|endsong", RegexOptions.IgnoreCase);
    }

    // What a file is follows from what is in it, not from its name: Takeout names files in the account's language.
    public static void ReadText(string name, string text, Dictionary<string, HeardSong> songs, ref int order)
    {
        text = (text ?? "").TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
        if (text.StartsWith("[") || text.StartsWith("{")) ReadJson(text, songs);
        else if (text.StartsWith("<")) ReadTakeoutHtml(text, songs, ref order);
        else ReadAppleCsv(text, songs);
    }

    private static void ReadJson(string text, Dictionary<string, HeardSong> songs)
    {
        JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue, RecursionLimit = 64 };
        object[] items = json.DeserializeObject(text) as object[];
        if (items == null) return;
        foreach (object raw in items)
        {
            Dictionary<string, object> item = raw as Dictionary<string, object>;
            if (item == null) continue;
            if (item.ContainsKey("trackName"))
            {
                // Spotify, "Account data": StreamingHistory_music_0.json
                if (Number(item, "msPlayed") < ShortestPlayMs) continue;
                Add(songs, Text(item, "trackName"), Text(item, "artistName"), null, Time(Text(item, "endTime")), 1);
            }
            else if (item.ContainsKey("master_metadata_track_name"))
            {
                // Spotify, "Extended streaming history": Streaming_History_Audio_2024.json; podcasts have no track name.
                if (Number(item, "ms_played") < ShortestPlayMs) continue;
                Add(songs, Text(item, "master_metadata_track_name"), Text(item, "master_metadata_album_artist_name"), null, Time(Text(item, "ts")), 1);
            }
            else if (item.ContainsKey("titleUrl"))
            {
                // Google Takeout: watch-history.json. Plain YouTube videos are not music and are left out.
                string link = Text(item, "titleUrl");
                if (Text(item, "header") != "YouTube Music" && link.IndexOf("music.youtube.com", StringComparison.OrdinalIgnoreCase) < 0) continue;
                string id = VideoId(link);
                if (id == null) continue;
                string artist = "";
                object[] subtitles = item.ContainsKey("subtitles") ? item["subtitles"] as object[] : null;
                if (subtitles != null && subtitles.Length > 0)
                {
                    Dictionary<string, object> first = subtitles[0] as Dictionary<string, object>;
                    if (first != null) artist = Text(first, "name");
                }
                Add(songs, WatchedTitle(Text(item, "title")), Channel(artist), id, Time(Text(item, "time")), 1);
            }
        }
    }

    // The HTML kind of watch-history lists the newest first; its dates are written in the account's language, so the order is used.
    private static void ReadTakeoutHtml(string text, Dictionary<string, HeardSong> songs, ref int order)
    {
        DateTime newest = DateTime.UtcNow;
        foreach (string cell in Regex.Split(text, "class=\"outer-cell"))
        {
            Match song = Regex.Match(cell, "<a href=\"https://music\\.youtube\\.com/watch\\?v=([\\w-]{11})[^\"]*\">([^<]*)</a>(?:\\s*<br>\\s*<a [^>]*>([^<]*)</a>)?");
            if (!song.Success) continue;
            order++;
            Add(songs, WebUtility.HtmlDecode(song.Groups[2].Value), Channel(WebUtility.HtmlDecode(song.Groups[3].Value)), song.Groups[1].Value,
                newest.AddMinutes(-order), 1);
        }
    }

    // Apple: "Apple Music - Play History Daily Tracks.csv" (one row a song a day) or the older "Play Activity" file.
    private static void ReadAppleCsv(string text, Dictionary<string, HeardSong> songs)
    {
        string[] lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length < 2) return;
        List<string> header = PlaylistLinks.SplitCsv(lines[0], ',').Select(h => h.Trim().Trim('"').ToLowerInvariant()).ToList();
        int description = header.IndexOf("track description");
        int title = Column(header, "song name", "track name", "title", "content name");
        int artist = Column(header, "artist name", "artist", "container artist name");
        int date = Column(header, "date played", "event start timestamp", "event received timestamp", "last played date");
        int duration = Column(header, "play duration milliseconds");
        int count = Column(header, "play count");
        if (description < 0 && title < 0) return;
        for (int i = 1; i < lines.Length; i++)
        {
            List<string> cells = PlaylistLinks.SplitCsv(lines[i], ',');
            Func<int, string> cell = delegate(int index) { return index >= 0 && index < cells.Count ? cells[index].Trim() : ""; };
            string songTitle = cell(title), songArtist = cell(artist);
            if (songTitle.Length == 0 && description >= 0)
            {
                // "Artist - Title"; the artist can hold " - " too, the title seldom does.
                string both = cell(description);
                int split = both.IndexOf(" - ", StringComparison.Ordinal);
                if (split < 0) continue;
                songArtist = both.Substring(0, split);
                songTitle = both.Substring(split + 3);
            }
            int plays = 1;
            double number;
            if (count >= 0)
            {
                // Daily rows add up the plays of that day; skipped plays are not in the count.
                if (!Double.TryParse(cell(count), NumberStyles.Float, CultureInfo.InvariantCulture, out number) || number < 1) continue;
                plays = (int)number;
            }
            else if (duration >= 0 && Double.TryParse(cell(duration), NumberStyles.Float, CultureInfo.InvariantCulture, out number) && number < ShortestPlayMs) continue;
            Add(songs, songTitle, songArtist, null, Time(cell(date)), plays);
        }
    }

    // ── Helpers ──

    private static void Add(Dictionary<string, HeardSong> songs, string title, string artist, string id, DateTime when, int plays)
    {
        title = (title ?? "").Trim();
        artist = (artist ?? "").Trim();
        if (title.Length == 0 || title.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return;
        string key = Simplify(artist) + "|" + Simplify(title);
        if (key == "|") return;
        HeardSong song;
        if (!songs.TryGetValue(key, out song)) songs[key] = song = new HeardSong { Title = title, Artist = artist };
        song.Plays += plays;
        if (when > song.Last) song.Last = when;
        if (song.VideoId == null) song.VideoId = id;
    }

    private static string Simplify(string text)
    {
        text = Regex.Replace((text ?? "").ToLowerInvariant(), @"[\(\[].*?[\)\]]", "");
        return Regex.Replace(text, @"[^\p{L}\p{N}]", "");
    }

    private static string WatchedTitle(string title)
    {
        title = title ?? "";
        foreach (string word in WatchedWords)
            if (title.StartsWith(word, StringComparison.OrdinalIgnoreCase)) return title.Substring(word.Length);
        return title;
    }

    // Songs come from the artist's "Artist - Topic" channel.
    private static string Channel(string name)
    {
        name = (name ?? "").Trim();
        return Regex.Replace(name, @"\s+-\s+(Topic|Topik|Tema|Thème|Thema)$", "", RegexOptions.IgnoreCase);
    }

    private static string VideoId(string link)
    {
        Match match = Regex.Match(link ?? "", @"[?&]v=([\w-]{11})");
        return match.Success ? match.Groups[1].Value : null;
    }

    private static DateTime Time(string text)
    {
        text = (text ?? "").Trim();
        DateTime when;
        if (DateTime.TryParseExact(text, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out when)) return when;
        if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out when)) return when;
        return DateTime.MinValue;
    }

    private static int Column(List<string> header, params string[] names)
    {
        foreach (string name in names)
        {
            int index = header.IndexOf(name);
            if (index >= 0) return index;
        }
        return -1;
    }

    private static string Text(Dictionary<string, object> item, string key)
    {
        object value;
        return item.TryGetValue(key, out value) && value != null ? Convert.ToString(value, CultureInfo.InvariantCulture) : "";
    }

    private static double Number(Dictionary<string, object> item, string key)
    {
        object value;
        if (!item.TryGetValue(key, out value) || value == null) return 0;
        try { return Convert.ToDouble(value, CultureInfo.InvariantCulture); }
        catch (Exception) { return 0; }
    }
}

internal sealed partial class PlayerWindow
{
    private const int HistoryTop = 50;
    private const int HistoryRecent = 50;

    private void ImportHistory()
    {
        if (importingPlaylist)
        {
            ShowMessage(T("importBusy"));
            return;
        }
        Microsoft.Win32.OpenFileDialog dialog = new Microsoft.Win32.OpenFileDialog { Filter = T("historyOpenFilter"), Multiselect = true, Title = T("menuImportHistory") };
        if (dialog.ShowDialog(this) != true) return;
        string[] files = dialog.FileNames;
        importingPlaylist = true;
        ShowMessage(T("historyReading"));
        RunInBackground(delegate { return ListeningHistory.Read(files); },
            delegate(List<HeardSong> songs) { MatchHistory(songs); },
            delegate(Exception error)
            {
                importingPlaylist = false;
                ShowMessage(String.Format(T("playlistFileError"), error.Message));
            });
    }

    // The most played songs become a playlist; the latest ones fill "recently played". Both are found the way a playlist import finds songs.
    internal void MatchHistory(List<HeardSong> songs)
    {
        importingPlaylist = true;
        if (songs.Count == 0)
        {
            importingPlaylist = false;
            ShowMessage(T("historyNothing"));
            return;
        }
        List<HeardSong> top = songs.OrderByDescending(s => s.Plays).ThenByDescending(s => s.Last).Take(HistoryTop).ToList();
        List<HeardSong> recent = songs.OrderByDescending(s => s.Last).ThenByDescending(s => s.Plays).Take(HistoryRecent).ToList();
        List<HeardSong> wanted = top.Concat(recent.Where(s => !top.Contains(s))).ToList();
        WantedList list = new WantedList { Name = T("historyPlaylistName") };
        foreach (HeardSong song in wanted)
        {
            Track found = song.VideoId == null ? null
                : YouTubeMusic.Make(song.VideoId, song.Title, song.Artist, "", 0, 0, "https://i.ytimg.com/vi/" + song.VideoId + "/hqdefault.jpg");
            list.Songs.Add(new WantedSong { Title = song.Title, Artist = song.Artist, Found = found });
        }
        MatchAndCreate(list, delegate(string name, Track[] results, Exception blocked)
        {
            FinishHistory(name, wanted, results, top.Count, recent, blocked);
        });
    }

    private void FinishHistory(string name, List<HeardSong> wanted, Track[] results, int topCount, List<HeardSong> recent, Exception blocked)
    {
        importingPlaylist = false;
        Dictionary<HeardSong, Track> found = new Dictionary<HeardSong, Track>();
        for (int i = 0; i < results.Length; i++)
            if (results[i] != null) found[wanted[i]] = results[i].IsYouTube ? RememberYouTube(results[i]) : results[i];
        if (found.Count == 0)
        {
            ShowMessage(blocked != null ? DescribeOnlineError(blocked) : T("importNothing"));
            return;
        }

        // Recently played keeps what was played here; the imported songs come after it, newest first.
        int added = 0;
        foreach (HeardSong song in recent)
        {
            Track track;
            if (!found.TryGetValue(song, out track) || !track.IsYouTube || recentYouTube.Contains(track)) continue;
            if (recentYouTube.Count >= RecentLimit) break;
            recentYouTube.Add(track);
            added++;
        }

        List<string> paths = new List<string>();
        HashSet<string> seen = new HashSet<string>();
        for (int i = 0; i < topCount; i++)
        {
            Track track;
            if (found.TryGetValue(wanted[i], out track) && seen.Add(track.Path)) paths.Add(track.Path);
        }
        PlaylistData playlist = null;
        if (paths.Count > 0)
        {
            playlist = playlists.FirstOrDefault(p => p.Name == name);
            if (playlist == null) playlist = CreatePlaylist(name);
            playlist.Paths.Clear();
            playlist.Paths.AddRange(paths);
        }
        SaveState();
        RebuildPlaylistButtons();
        if (IsYouTubeMode && searchBox.Text.Trim().Length == 0) LoadYouTube(false);
        if (playlist != null) OpenPlaylist(playlist);
        ShowMessage(String.Format(T("historyDone"), paths.Count, added));
        // Blends follow the new history right away.
        accountTasteShared = DateTime.MinValue;
        ShareTaste(false);
    }
}
