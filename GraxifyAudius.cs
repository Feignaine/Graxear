using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

// ───── Audius: a free music platform where artists upload their own songs; full-length streams, no account ─────
// Shown on the YouTube Music page as a second source. Songs are kept like YouTube songs (favorites, playlists,
// recently played), with paths that start with "audius:".

internal static class Audius
{
    private const string Api = "https://api.audius.co/v1";
    private const string App = "Graxify";

    public static string StreamUrl(string id)
    {
        return Api + "/tracks/" + Uri.EscapeDataString(id) + "/stream?app_name=" + App;
    }

    public static string IdOf(Track track)
    {
        return track.Path.Substring(Track.AudiusPrefix.Length);
    }

    public static YouTubePage Search(string query)
    {
        object reply = Web.GetJson(Api + "/tracks/search?query=" + Uri.EscapeDataString(query) + "&limit=40&app_name=" + App, 15000);
        YouTubePage page = new YouTubePage();
        foreach (object item in Web.Items(Web.Child(reply, "data")))
        {
            if (Web.Text(item, "is_streamable") == "False" || Web.Text(item, "is_stream_gated") == "True") continue;
            string id = Web.Text(item, "id");
            if (id.Length == 0) continue;
            object artwork = Web.Child(item, "artwork");
            string cover = Web.Text(artwork, "480x480");
            if (cover.Length == 0) cover = Web.Text(artwork, "150x150");
            page.Tracks.Add(Make(id, Web.Text(item, "title"), Web.Text(Web.Child(item, "user"), "name"), Web.Int(item, "duration"),
                cover.Length > 0 ? cover : null));
        }
        return page;
    }

    public static Track Make(string id, string title, string artist, double seconds, string cover)
    {
        return new Track
        {
            Path = Track.AudiusPrefix + id,
            Title = String.IsNullOrEmpty(title) ? id : title,
            Artist = artist ?? "",
            Album = "",
            DurationSeconds = seconds,
            Format = "MP3",
            Bitrate = 320,
            CoverId = cover
        };
    }
}

// Jamendo: songs under Creative Commons licences, full length and free. The client ID belongs to Graxify's Jamendo
// application and is public by design (it goes in every request).
internal static class Jamendo
{
    private const string Api = "https://api.jamendo.com/v3.0";
    private const string ClientId = "95e5832d";

    public static string StreamUrl(string id)
    {
        return "https://prod-1.storage.jamendo.com/?trackid=" + Uri.EscapeDataString(id) + "&format=mp32";
    }

    public static string IdOf(Track track)
    {
        return track.Path.Substring(Track.JamendoPrefix.Length);
    }

    public static YouTubePage Search(string query)
    {
        object reply = Web.GetJson(Api + "/tracks/?client_id=" + ClientId + "&format=json&limit=50&audioformat=mp32&search=" + Uri.EscapeDataString(query), 15000);
        string status = Web.Text(Web.Child(reply, "headers"), "status");
        if (status.Length > 0 && status != "success") throw new System.IO.IOException("Jamendo: " + Web.Text(Web.Child(reply, "headers"), "error_message"));
        YouTubePage page = new YouTubePage();
        foreach (object item in Web.Items(Web.Child(reply, "results")))
        {
            string id = Web.Text(item, "id");
            if (id.Length == 0) continue;
            string cover = Web.Text(item, "image");
            page.Tracks.Add(Make(id, Web.Text(item, "name"), Web.Text(item, "artist_name"), Web.Text(item, "album_name"), Web.Int(item, "duration"),
                cover.Length > 0 ? cover : null));
        }
        return page;
    }

    public static Track Make(string id, string title, string artist, string album, double seconds, string cover)
    {
        return new Track
        {
            Path = Track.JamendoPrefix + id,
            Title = String.IsNullOrEmpty(title) ? id : title,
            Artist = artist ?? "",
            Album = album ?? "",
            DurationSeconds = seconds,
            Format = "MP3",
            Bitrate = 192,
            CoverId = cover
        };
    }
}

internal sealed partial class PlayerWindow
{
    private string onlineSource = "youtube";   // "youtube", "audius" or "jamendo": where the YouTube Music page searches

    private bool SearchesAudius { get { return onlineSource == "audius"; } }

    private void AddOnlineSourceButtons()
    {
        foreach (string source in new[] { "youtube", "audius", "jamendo" })
        {
            string key = source;
            bool active = onlineSource == key;
            Button button = MakeSettingsAction(key == "audius" ? "Audius" : key == "jamendo" ? "Jamendo" : "YouTube Music", false);
            if (active)
            {
                button.Background = MakeBrush("#2A2140");
                button.Foreground = MakeBrush("#D5C6FC");
            }
            button.Margin = new Thickness(key == "youtube" ? 16 : 6, 0, 0, 0);
            button.ToolTip = key == "audius" ? T("audiusTip") : key == "jamendo" ? T("jamendoTip") : null;
            button.Click += delegate
            {
                if (onlineSource == key) return;
                onlineSource = key;
                SaveState();
                LoadYouTube(true);
            };
            youTubeHeader.Children.Add(button);
        }
    }

    private static string KeptId(Track track)
    {
        return track.IsAudius || track.IsJamendo ? track.Path : YouTubeMusic.IdOf(track);
    }

    private static bool IsKeptPath(string path)
    {
        return path.StartsWith(Track.YouTubePrefix, StringComparison.Ordinal) || path.StartsWith(Track.AudiusPrefix, StringComparison.Ordinal) ||
            path.StartsWith(Track.JamendoPrefix, StringComparison.Ordinal);
    }
}
