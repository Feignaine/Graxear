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

internal sealed partial class PlayerWindow
{
    private string onlineSource = "youtube";   // "youtube" or "audius": where the YouTube Music page searches

    private bool SearchesAudius { get { return onlineSource == "audius"; } }

    private void AddOnlineSourceButtons()
    {
        foreach (string source in new[] { "youtube", "audius" })
        {
            string key = source;
            bool active = onlineSource == key;
            Button button = MakeSettingsAction(key == "audius" ? "Audius" : "YouTube Music", false);
            if (active)
            {
                button.Background = MakeBrush("#2A3025");
                button.Foreground = MakeBrush("#C8F393");
            }
            button.Margin = new Thickness(key == "youtube" ? 16 : 6, 0, 0, 0);
            button.ToolTip = key == "audius" ? T("audiusTip") : null;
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
        return track.IsAudius ? track.Path : YouTubeMusic.IdOf(track);
    }

    private static bool IsKeptPath(string path)
    {
        return path.StartsWith(Track.YouTubePrefix, StringComparison.Ordinal) || path.StartsWith(Track.AudiusPrefix, StringComparison.Ordinal);
    }
}
