using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("Graxify")]
[assembly: AssemblyProduct("Graxify")]
[assembly: AssemblyDescription("Graxify music player")]
[assembly: AssemblyCompany("Graxify")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Graxify contributors. MIT License.")]
[assembly: AssemblyVersion(AppInfo.Version + ".0")]
[assembly: AssemblyFileVersion(AppInfo.Version + ".0")]
[assembly: AssemblyInformationalVersion(AppInfo.Version)]

// ───────────────────────────── App info & data folder ─────────────────────────────

internal static class AppInfo
{
    public const string Version = "1.8.1";
    // The project's home page (GitHub). Empty hides the link in Settings.
    public const string ProjectUrl = "https://github.com/Feignaine/Graxify";

    // Portable mode: a "portable.txt" file or a "Graxify-data" folder next to Graxify.exe keeps all settings
    // there (for a USB stick). Otherwise they live in %LOCALAPPDATA%\Graxify.
    public static readonly bool Portable;
    public static readonly string DataDirectory;

    static AppInfo()
    {
        string exeDirectory = AppDomain.CurrentDomain.BaseDirectory;
        string portableDirectory = System.IO.Path.Combine(exeDirectory, "Graxify-data");
        // Graxify was called Graxear before 1.3.0: settings saved under the old name are copied over once.
        // The old folder is left as it was.
        CopyOldData(System.IO.Path.Combine(exeDirectory, "Graxear-data"), portableDirectory);
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        bool wanted = Directory.Exists(portableDirectory)
            || File.Exists(System.IO.Path.Combine(exeDirectory, "portable.txt"))
            || File.Exists(System.IO.Path.Combine(exeDirectory, "portable"));
        if (wanted && CanWriteTo(portableDirectory))
        {
            Portable = true;
            DataDirectory = portableDirectory;
        }
        else
        {
            DataDirectory = System.IO.Path.Combine(localAppData, "Graxify");
            CopyOldData(System.IO.Path.Combine(localAppData, "Graxear"), DataDirectory);
        }
    }

    private static void CopyOldData(string oldDirectory, string newDirectory)
    {
        if (Directory.Exists(newDirectory) || !Directory.Exists(oldDirectory)) return;
        string temporary = newDirectory + ".copying";
        try
        {
            if (Directory.Exists(temporary)) Directory.Delete(temporary, true);
            CopyFolder(oldDirectory, temporary);
            Directory.Move(temporary, newDirectory);
        }
        catch (Exception)
        {
            // Starting fresh is better than not starting; the old settings are still there.
            try { if (Directory.Exists(temporary)) Directory.Delete(temporary, true); }
            catch (Exception) { }
        }
    }

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.GetFiles(from))
            File.Copy(file, System.IO.Path.Combine(to, System.IO.Path.GetFileName(file)));
        foreach (string folder in Directory.GetDirectories(from))
            CopyFolder(folder, System.IO.Path.Combine(to, System.IO.Path.GetFileName(folder)));
    }

    private static bool CanWriteTo(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            string probe = System.IO.Path.Combine(directory, ".write-test");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

// ───────────────────────────── Saved settings ─────────────────────────────

[DataContract]
internal sealed class PlayerState
{
    [DataMember] public int Version { get; set; }
    [DataMember] public string Language { get; set; }
    [DataMember] public List<string> Folders { get; set; }
    [DataMember] public List<string> Favorites { get; set; }
    [DataMember] public string OutputMode { get; set; }
    [DataMember] public string ReplayGain { get; set; }
    [DataMember] public bool? Gapless { get; set; }
    [DataMember] public double? Volume { get; set; }
    [DataMember] public bool? ShowBrowser { get; set; }
    [DataMember] public string View { get; set; }
    [DataMember] public List<PlaylistData> Playlists { get; set; }
    [DataMember] public bool? EqEnabled { get; set; }
    [DataMember] public double? EqPreamp { get; set; }
    [DataMember] public List<double> EqGains { get; set; }
    [DataMember] public string EqPreset { get; set; }
    [DataMember] public bool? DiscordEnabled { get; set; }
    [DataMember] public string DiscordAppId { get; set; }
    [DataMember] public bool? DiscordCovers { get; set; }
    [DataMember] public bool? DiscordButtons { get; set; }
    [DataMember] public int? DiscordJamInvite { get; set; }   // 0 off, 1 link button, 2 Discord's Join button
    [DataMember] public string ServerUrl { get; set; }
    [DataMember] public string ServerUser { get; set; }
    [DataMember] public string ServerSalt { get; set; }
    [DataMember] public string ServerToken { get; set; }
    [DataMember] public List<Station> Stations { get; set; }
    [DataMember] public string RadioCountry { get; set; }
    [DataMember] public List<YouTubeSong> YouTubeSongs { get; set; }
    [DataMember] public List<string> YouTubeRecent { get; set; }
    [DataMember] public bool? Autoplay { get; set; }
    [DataMember] public string OnlineSource { get; set; }
    [DataMember] public bool? LyricsOnline { get; set; }
    [DataMember] public string JamMember { get; set; }
    [DataMember] public string JamName { get; set; }
    [DataMember] public bool? CloseToTray { get; set; }
    [DataMember] public bool? TrayHintShown { get; set; }
    [DataMember] public string AccountToken { get; set; }     // encrypted for this Windows user (DPAPI)
    [DataMember] public string AccountHandle { get; set; }
    [DataMember] public string AccountName { get; set; }
    [DataMember] public string AccountEmail { get; set; }

    public PlayerState()
    {
        Version = 1;
        Language = "id";
        Folders = new List<string>();
        Favorites = new List<string>();
        Playlists = new List<PlaylistData>();
    }
}

// A user playlist: an ordered list of file paths. Songs whose files are not in the library stay listed
// so they come back when their folder is added again.
[DataContract]
internal sealed class PlaylistData
{
    [DataMember] public string Id { get; set; }
    [DataMember] public string Name { get; set; }
    [DataMember] public List<string> Paths { get; set; }
    [DataMember] public bool Public { get; set; }   // shown on the account's profile
    [DataMember] public long ChangedAt { get; set; } // when it changed here and is not synced yet (ms since 1970)
}

// ───────────────────────────── Track model ─────────────────────────────

internal sealed class Track : INotifyPropertyChanged
{
    private bool isNowPlaying;

    public Track()
    {
        TrackGain = Double.NaN;
        TrackPeak = Double.NaN;
        AlbumGain = Double.NaN;
        AlbumPeak = Double.NaN;
    }

    public string Path { get; set; }
    public string Title { get; set; }
    public string Artist { get; set; }
    public string AlbumArtistTag { get; set; }
    public string Album { get; set; }
    public string Genre { get; set; }
    public string Format { get; set; }
    public int Year { get; set; }
    public int TrackNo { get; set; }
    public int DiscNo { get; set; }
    public int SampleRate { get; set; }
    public int Bits { get; set; }
    public int Channels { get; set; }
    public int Bitrate { get; set; }
    public double DurationSeconds { get; set; }
    public double TrackGain { get; set; }
    public double TrackPeak { get; set; }
    public double AlbumGain { get; set; }
    public double AlbumPeak { get; set; }
    public long CoverOffset { get; set; }
    public int CoverLength { get; set; }
    public bool ArtistMissing { get; set; }
    public bool AlbumMissing { get; set; }

    // Online: songs on the music server and radio stations use these prefixes instead of a file path.
    public const string ServerPrefix = "subsonic:";
    public const string RadioPrefix = "radio:";
    public const string YouTubePrefix = "youtube:";
    public const string AudiusPrefix = "audius:";
    public const string JamendoPrefix = "jamendo:";
    public string CoverId { get; set; }
    public string StreamUrl { get; set; }
    public string LogoUrl { get; set; }
    public string StationName { get; set; }
    public bool IsServer { get { return Path != null && Path.StartsWith(ServerPrefix, StringComparison.Ordinal); } }
    public bool IsRadio { get { return Path != null && Path.StartsWith(RadioPrefix, StringComparison.Ordinal); } }
    public bool IsYouTube { get { return Path != null && Path.StartsWith(YouTubePrefix, StringComparison.Ordinal); } }
    public bool IsAudius { get { return Path != null && Path.StartsWith(AudiusPrefix, StringComparison.Ordinal); } }
    public bool IsJamendo { get { return Path != null && Path.StartsWith(JamendoPrefix, StringComparison.Ordinal); } }
    public bool IsOnline { get { return IsServer || IsRadio || IsYouTube || IsAudius || IsJamendo; } }

    public void CopyTagsFrom(Track other)
    {
        Title = other.Title;
        Artist = other.Artist;
        AlbumArtistTag = other.AlbumArtistTag;
        Album = other.Album;
        Genre = other.Genre;
        Format = other.Format;
        Year = other.Year;
        TrackNo = other.TrackNo;
        DiscNo = other.DiscNo;
        SampleRate = other.SampleRate;
        Bits = other.Bits;
        Channels = other.Channels;
        Bitrate = other.Bitrate;
        DurationSeconds = other.DurationSeconds;
        TrackGain = other.TrackGain;
        TrackPeak = other.TrackPeak;
        AlbumGain = other.AlbumGain;
        AlbumPeak = other.AlbumPeak;
        CoverId = other.CoverId;
        ArtistMissing = other.ArtistMissing;
        AlbumMissing = other.AlbumMissing;
        Notify(String.Empty);
    }

    public string AlbumArtist
    {
        get { return String.IsNullOrWhiteSpace(AlbumArtistTag) ? Artist : AlbumArtistTag; }
    }

    public string AlbumKey
    {
        // An album that is both on this PC and on the server stays two albums, so no song shows up twice in one.
        get { return (AlbumArtist ?? "") + "\u0001" + (Album ?? "") + (IsServer ? "\u0001server" : IsYouTube || IsAudius || IsJamendo ? "\u0001youtube" : ""); }
    }

    public string YearText { get { return Year > 0 ? Year.ToString(CultureInfo.InvariantCulture) : ""; } }

    public string Duration { get { return DurationSeconds > 0 ? PlayerWindow.FormatTime(DurationSeconds) : "--:--"; } }

    public string FormatShort
    {
        get { return (OfflineStore.Has(Path) ? "⤓ " : "") + (IsServer ? "☁ " : IsYouTube || IsAudius || IsJamendo ? "▶ " : "") + FormatText; }
    }

    private string FormatText
    {
        get
        {
            if (Bits > 0 && SampleRate > 0) return Format + " " + Bits + "/" + PlayerWindow.FormatKhz(SampleRate);
            if (Bitrate > 0) return Format + " " + Bitrate + "k";
            return Format;
        }
    }

    public string NumberDisplay
    {
        get
        {
            if (isNowPlaying) return "▶";
            return TrackNo > 0 ? TrackNo.ToString(CultureInfo.InvariantCulture) : "";
        }
    }

    public bool IsNowPlaying
    {
        get { return isNowPlaying; }
        set
        {
            if (isNowPlaying == value) return;
            isNowPlaying = value;
            Notify("IsNowPlaying");
            Notify("NumberDisplay");
        }
    }

    public void RefreshText()
    {
        Notify("Artist");
        Notify("Album");
        Notify("AlbumArtist");
    }

    private void Notify(string name)
    {
        PropertyChangedEventHandler handler = PropertyChanged;
        if (handler != null) handler(this, new PropertyChangedEventArgs(name));
    }

    public event PropertyChangedEventHandler PropertyChanged;
}

// One tile in the album grid (an album or a single).
internal sealed class AlbumItem : INotifyPropertyChanged
{
    private ImageSource cover;
    private bool isNowPlaying;

    public AlbumItem(string key)
    {
        Key = key;
        Tracks = new List<Track>();
    }

    public string Key { get; private set; }
    public string Title { get; set; }
    public string Artist { get; set; }
    public int Year { get; set; }
    public List<Track> Tracks { get; set; }
    public string Tooltip { get; set; }
    public string PlayTip { get; set; }

    public bool IsSingle { get { return Tracks.Count == 1; } }
    public string YearText { get { return Year > 0 ? Year.ToString(CultureInfo.InvariantCulture) : ""; } }
    public Visibility YearVisibility { get { return Year > 0 ? Visibility.Visible : Visibility.Collapsed; } }
    public Visibility SingleVisibility { get { return IsSingle ? Visibility.Visible : Visibility.Collapsed; } }
    public Visibility NowPlayingVisibility { get { return isNowPlaying ? Visibility.Visible : Visibility.Collapsed; } }
    public double TotalSeconds { get { return Tracks.Sum(t => t.DurationSeconds); } }

    // The track whose file is read for the cover picture.
    public Track CoverTrack
    {
        get { return Tracks.FirstOrDefault(t => t.CoverLength > 0) ?? Tracks.FirstOrDefault(); }
    }

    public ImageSource Cover
    {
        get { return cover; }
        set
        {
            if (cover == value) return;
            cover = value;
            Notify("Cover");
        }
    }

    public bool IsNowPlaying
    {
        get { return isNowPlaying; }
        set
        {
            if (isNowPlaying == value) return;
            isNowPlaying = value;
            Notify("NowPlayingVisibility");
        }
    }

    public void NotifyAll()
    {
        Notify(String.Empty);
    }

    // Name read out by screen readers and UI Automation.
    public override string ToString()
    {
        return Artist + " – " + Title;
    }

    private void Notify(string name)
    {
        PropertyChangedEventHandler handler = PropertyChanged;
        if (handler != null) handler(this, new PropertyChangedEventArgs(name));
    }

    public event PropertyChangedEventHandler PropertyChanged;
}

// One row in the artist list, with a round picture taken from the artist's newest album.
internal sealed class ArtistItem : INotifyPropertyChanged
{
    private ImageSource avatar;

    public string Key { get; set; }
    public string Name { get; set; }
    public string Detail { get; set; }
    public string Initial { get; set; }
    public string AvatarKey { get; set; }

    public ImageSource Avatar
    {
        get { return avatar; }
        set
        {
            if (avatar == value) return;
            avatar = value;
            PropertyChangedEventHandler handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs("Avatar"));
        }
    }

    public override string ToString()
    {
        return Name;
    }

    public event PropertyChangedEventHandler PropertyChanged;
}

// ───────────────────────────── Tag reading (FLAC / MP4 / Windows shell) ─────────────────────────────

internal static partial class TagReader
{
    public static bool ReadFlac(string path, Track track)
    {
        using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 8192))
        {
            long start = 0;
            byte[] id3 = new byte[10];
            if (ReadFull(stream, id3, 10) == 10 && id3[0] == 0x49 && id3[1] == 0x44 && id3[2] == 0x33)
            {
                int size = ((id3[6] & 0x7f) << 21) | ((id3[7] & 0x7f) << 14) | ((id3[8] & 0x7f) << 7) | (id3[9] & 0x7f);
                start = 10 + size + ((id3[5] & 0x10) != 0 ? 10 : 0);
            }
            stream.Position = start;
            byte[] magic = new byte[4];
            if (ReadFull(stream, magic, 4) < 4 || magic[0] != 0x66 || magic[1] != 0x4C || magic[2] != 0x61 || magic[3] != 0x43)
                return false;

            Dictionary<string, List<string>> tags = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            long totalSamples = 0;
            int bestPictureType = -1;
            bool last = false;
            byte[] header = new byte[4];
            while (!last)
            {
                if (ReadFull(stream, header, 4) < 4) break;
                last = (header[0] & 0x80) != 0;
                int type = header[0] & 0x7f;
                int length = (header[1] << 16) | (header[2] << 8) | header[3];
                long dataStart = stream.Position;
                if (dataStart + length > stream.Length) break;

                if (type == 0 && length >= 18)
                {
                    byte[] info = new byte[18];
                    ReadFull(stream, info, 18);
                    track.SampleRate = (info[10] << 12) | (info[11] << 4) | (info[12] >> 4);
                    track.Channels = ((info[12] >> 1) & 0x7) + 1;
                    track.Bits = (((info[12] & 1) << 4) | (info[13] >> 4)) + 1;
                    totalSamples = ((long)(info[13] & 0x0f) << 32) | ((long)info[14] << 24) | ((long)info[15] << 16) | ((long)info[16] << 8) | info[17];
                }
                else if (type == 4 && length > 8 && length < 16 * 1024 * 1024)
                {
                    byte[] comment = new byte[length];
                    if (ReadFull(stream, comment, length) == length) ParseVorbisComment(comment, tags);
                }
                else if (type == 6 && length > 32)
                {
                    byte[] word = new byte[4];
                    ReadFull(stream, word, 4);
                    int pictureType = BigEndian32(word, 0);
                    ReadFull(stream, word, 4);
                    stream.Position += BigEndian32(word, 0);
                    ReadFull(stream, word, 4);
                    stream.Position += BigEndian32(word, 0);
                    stream.Position += 16;
                    ReadFull(stream, word, 4);
                    int dataLength = BigEndian32(word, 0);
                    bool better = bestPictureType < 0 || (pictureType == 3 && bestPictureType != 3);
                    if (better && dataLength > 0 && stream.Position + dataLength <= dataStart + length)
                    {
                        bestPictureType = pictureType;
                        track.CoverOffset = stream.Position;
                        track.CoverLength = dataLength;
                    }
                }
                stream.Position = dataStart + length;
            }

            if (track.SampleRate > 0 && totalSamples > 0)
            {
                track.DurationSeconds = totalSamples / (double)track.SampleRate;
                track.Bitrate = (int)(stream.Length * 8 / track.DurationSeconds / 1000);
            }

            track.Title = Tag(tags, "TITLE");
            track.Artist = Tag(tags, "ARTIST");
            track.AlbumArtistTag = Tag(tags, "ALBUMARTIST");
            if (String.IsNullOrEmpty(track.AlbumArtistTag)) track.AlbumArtistTag = Tag(tags, "ALBUM ARTIST");
            track.Album = Tag(tags, "ALBUM");
            track.Genre = Tag(tags, "GENRE");
            string date = Tag(tags, "DATE");
            if (String.IsNullOrEmpty(date)) date = Tag(tags, "YEAR");
            track.Year = LeadingInt(date);
            track.TrackNo = LeadingInt(Tag(tags, "TRACKNUMBER"));
            track.DiscNo = LeadingInt(Tag(tags, "DISCNUMBER"));
            track.TrackGain = ParseNumber(Tag(tags, "REPLAYGAIN_TRACK_GAIN"));
            track.TrackPeak = ParseNumber(Tag(tags, "REPLAYGAIN_TRACK_PEAK"));
            track.AlbumGain = ParseNumber(Tag(tags, "REPLAYGAIN_ALBUM_GAIN"));
            track.AlbumPeak = ParseNumber(Tag(tags, "REPLAYGAIN_ALBUM_PEAK"));
            return true;
        }
    }

    private static void ParseVorbisComment(byte[] data, Dictionary<string, List<string>> tags)
    {
        int position = 0;
        int vendorLength = LittleEndian32(data, position);
        position += 4;
        if (vendorLength < 0 || position + vendorLength + 4 > data.Length) return;
        position += vendorLength;
        int count = LittleEndian32(data, position);
        position += 4;
        for (int i = 0; i < count && position + 4 <= data.Length; i++)
        {
            int length = LittleEndian32(data, position);
            position += 4;
            if (length < 0 || position + length > data.Length) return;
            string entry = Encoding.UTF8.GetString(data, position, length);
            position += length;
            int equals = entry.IndexOf('=');
            if (equals <= 0) continue;
            string key = entry.Substring(0, equals);
            string value = entry.Substring(equals + 1).Trim();
            if (value.Length == 0) continue;
            List<string> values;
            if (!tags.TryGetValue(key, out values))
            {
                values = new List<string>();
                tags[key] = values;
            }
            values.Add(value);
        }
    }

    public static void ReadShell(dynamic folder, string path, Track track)
    {
        if (folder == null) return;
        object itemObject = null;
        try
        {
            dynamic item = folder.ParseName(System.IO.Path.GetFileName(path));
            if (item == null) return;
            itemObject = (object)item;
            track.Title = ShellText(item, "System.Title");
            track.Artist = ShellText(item, "System.Music.Artist");
            track.AlbumArtistTag = ShellText(item, "System.Music.AlbumArtist");
            track.Album = ShellText(item, "System.Music.AlbumTitle");
            track.Genre = ShellText(item, "System.Music.Genre");
            track.Year = (int)ShellNumber(item, "System.Media.Year");
            track.TrackNo = (int)ShellNumber(item, "System.Music.TrackNumber");
            track.DiscNo = LeadingInt(ShellText(item, "System.Music.PartOfSet"));
            track.DurationSeconds = ShellNumber(item, "System.Media.Duration") / 10000000.0;
            track.SampleRate = (int)ShellNumber(item, "System.Audio.SampleRate");
            track.Bitrate = (int)(ShellNumber(item, "System.Audio.EncodingBitrate") / 1000);
            track.Channels = (int)ShellNumber(item, "System.Audio.ChannelCount");
            track.Bits = (int)ShellNumber(item, "System.Audio.SampleSize");
        }
        catch
        {
        }
        finally
        {
            if (itemObject != null && Marshal.IsComObject(itemObject)) Marshal.ReleaseComObject(itemObject);
        }
    }

    private static string ShellText(dynamic item, string property)
    {
        try
        {
            object value = item.ExtendedProperty(property);
            if (value == null) return "";
            Array array = value as Array;
            if (array != null) return String.Join(", ", array.Cast<object>().Select(o => Convert.ToString(o)).ToArray());
            return Convert.ToString(value);
        }
        catch
        {
            return "";
        }
    }

    private static double ShellNumber(dynamic item, string property)
    {
        try
        {
            object value = item.ExtendedProperty(property);
            return value == null ? 0 : Convert.ToDouble(value, CultureInfo.InvariantCulture);
        }
        catch
        {
            return 0;
        }
    }

    public static byte[] ReadCoverBytes(Track track)
    {
        try
        {
            if (track.IsOnline) return OnlineArt.Read(track);
            if (track.CoverLength > 0)
            {
                using (FileStream stream = new FileStream(track.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    stream.Position = track.CoverOffset;
                    byte[] data = new byte[track.CoverLength];
                    if (ReadFull(stream, data, data.Length) == data.Length) return data;
                }
            }
            string extension = System.IO.Path.GetExtension(track.Path).ToLowerInvariant();
            if (extension == ".m4a" || extension == ".mp4" || extension == ".m4b")
            {
                byte[] mp4Cover = ReadMp4Cover(track.Path);
                if (mp4Cover != null) return mp4Cover;
            }
            string folderImage = FindFolderImage(System.IO.Path.GetDirectoryName(track.Path));
            if (folderImage != null) return File.ReadAllBytes(folderImage);
        }
        catch
        {
        }
        return null;
    }

    private static string FindFolderImage(string folder)
    {
        if (folder == null || !Directory.Exists(folder)) return null;
        string[] names = { "cover", "folder", "front", "album", "albumart", "albumartsmall" };
        string[] images = Directory.GetFiles(folder)
            .Where(f => f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        foreach (string name in names)
        {
            string match = images.FirstOrDefault(f => String.Equals(System.IO.Path.GetFileNameWithoutExtension(f), name, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match;
        }
        string albumArt = images.Where(f => System.IO.Path.GetFileName(f).StartsWith("AlbumArt", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
        if (albumArt != null) return albumArt;
        return images.Length == 1 ? images[0] : null;
    }

    private static byte[] ReadMp4Cover(string path)
    {
        using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            long start, end;
            if (!FindAtom(stream, 0, stream.Length, "moov", out start, out end)) return null;
            if (!FindAtom(stream, start, end, "udta", out start, out end)) return null;
            if (!FindAtom(stream, start, end, "meta", out start, out end)) return null;
            start += 4;
            if (!FindAtom(stream, start, end, "ilst", out start, out end)) return null;
            if (!FindAtom(stream, start, end, "covr", out start, out end)) return null;
            if (!FindAtom(stream, start, end, "data", out start, out end)) return null;
            start += 8;
            long length = end - start;
            if (length <= 0 || length > 64 * 1024 * 1024) return null;
            stream.Position = start;
            byte[] data = new byte[length];
            return ReadFull(stream, data, data.Length) == data.Length ? data : null;
        }
    }

    private static bool FindAtom(FileStream stream, long start, long end, string name, out long dataStart, out long dataEnd)
    {
        long position = start;
        byte[] header = new byte[8];
        while (position + 8 <= end)
        {
            stream.Position = position;
            if (ReadFull(stream, header, 8) < 8) break;
            long size = (uint)BigEndian32(header, 0);
            string type = Encoding.ASCII.GetString(header, 4, 4);
            int headerSize = 8;
            if (size == 1)
            {
                byte[] large = new byte[8];
                if (ReadFull(stream, large, 8) < 8) break;
                size = ((long)(uint)BigEndian32(large, 0) << 32) | (uint)BigEndian32(large, 4);
                headerSize = 16;
            }
            else if (size == 0)
            {
                size = end - position;
            }
            if (size < headerSize) break;
            if (type == name)
            {
                dataStart = position + headerSize;
                dataEnd = Math.Min(end, position + size);
                return true;
            }
            position += size;
        }
        dataStart = 0;
        dataEnd = 0;
        return false;
    }

    private static string Tag(Dictionary<string, List<string>> tags, string key)
    {
        List<string> values;
        return tags.TryGetValue(key, out values) ? String.Join(", ", values.Distinct().ToArray()) : "";
    }

    public static int LeadingInt(string text)
    {
        if (String.IsNullOrEmpty(text)) return 0;
        int value = 0;
        int digits = 0;
        foreach (char c in text.Trim())
        {
            if (c < '0' || c > '9' || digits >= 9) break;
            value = value * 10 + (c - '0');
            digits++;
        }
        return value;
    }

    private static double ParseNumber(string text)
    {
        if (String.IsNullOrWhiteSpace(text)) return Double.NaN;
        string cleaned = text.Replace("dB", "").Replace("db", "").Trim();
        double value;
        return Double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ? value : Double.NaN;
    }

    private static int ReadFull(Stream stream, byte[] buffer, int count)
    {
        int total = 0;
        while (total < count)
        {
            int read = stream.Read(buffer, total, count - total);
            if (read <= 0) break;
            total += read;
        }
        return total;
    }

    private static int BigEndian32(byte[] data, int offset)
    {
        return (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];
    }

    private static int LittleEndian32(byte[] data, int offset)
    {
        if (offset + 4 > data.Length) return -1;
        return data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24);
    }
}

// ───────────────────────────── Native FLAC decoder ─────────────────────────────
// Graxify decodes FLAC itself (like foobar2000) instead of using Windows' decoder, which can freeze after a seek.
// Output is 32-bit float, which holds 16- and 24-bit samples exactly, so playback stays bit-perfect.

internal sealed class FlacBitReader
{
    private static readonly byte[] LeadingZeroTable = BuildLeadingZeroTable();
    private readonly Stream stream;
    private readonly byte[] buffer = new byte[65536];
    private int bufferLength;
    private int bufferPosition;
    private long bufferStart;
    private ulong cache;
    private int cacheBits;

    public FlacBitReader(Stream stream)
    {
        this.stream = stream;
    }

    // Byte offset of the next unread bit; exact when the reader is byte-aligned.
    public long BytePosition
    {
        get { return bufferStart + bufferPosition - cacheBits / 8; }
    }

    public void Seek(long position)
    {
        stream.Position = position;
        bufferStart = position;
        bufferLength = 0;
        bufferPosition = 0;
        cache = 0;
        cacheBits = 0;
    }

    private void Refill()
    {
        while (cacheBits <= 56)
        {
            if (bufferPosition >= bufferLength)
            {
                bufferStart += bufferLength;
                bufferLength = stream.Read(buffer, 0, buffer.Length);
                bufferPosition = 0;
                if (bufferLength <= 0)
                {
                    bufferLength = 0;
                    return;
                }
            }
            cache |= (ulong)buffer[bufferPosition++] << (56 - cacheBits);
            cacheBits += 8;
        }
    }

    public uint ReadBits(int count)
    {
        if (count == 0) return 0;
        if (cacheBits < count)
        {
            Refill();
            if (cacheBits < count) throw new EndOfStreamException();
        }
        uint value = (uint)(cache >> (64 - count));
        cache = count == 64 ? 0 : cache << count;
        cacheBits -= count;
        return value;
    }

    public int ReadSigned(int count)
    {
        if (count == 0) return 0;
        uint value = ReadBits(count);
        int shift = 32 - count;
        return ((int)(value << shift)) >> shift;
    }

    // Counts zero bits up to and including the terminating one bit.
    public uint ReadUnary()
    {
        uint count = 0;
        while (true)
        {
            if (cacheBits == 0)
            {
                Refill();
                if (cacheBits == 0) throw new EndOfStreamException();
            }
            if (cache == 0)
            {
                count += (uint)cacheBits;
                cacheBits = 0;
                continue;
            }
            int zeros = LeadingZeros(cache);
            count += (uint)zeros;
            int consumed = zeros + 1;
            cache = consumed >= 64 ? 0 : cache << consumed;
            cacheBits -= consumed;
            return count;
        }
    }

    public void AlignToByte()
    {
        int drop = cacheBits % 8;
        if (drop == 0) return;
        cache <<= drop;
        cacheBits -= drop;
    }

    private static int LeadingZeros(ulong value)
    {
        int count = 0;
        if ((value >> 32) == 0) { count += 32; value <<= 32; }
        if ((value >> 48) == 0) { count += 16; value <<= 16; }
        if ((value >> 56) == 0) { count += 8; value <<= 8; }
        return count + LeadingZeroTable[value >> 56];
    }

    private static byte[] BuildLeadingZeroTable()
    {
        byte[] table = new byte[256];
        table[0] = 8;
        for (int i = 1; i < 256; i++)
        {
            int zeros = 0;
            for (int bit = 7; bit >= 0 && (i & (1 << bit)) == 0; bit--) zeros++;
            table[i] = (byte)zeros;
        }
        return table;
    }
}

internal struct FlacFrameHeader
{
    public long Offset;
    public long Sample;
    public int BlockSize;
    public int Bits;
    public int ChannelCode;
    public int Channels;
}

internal sealed class FlacReader : WaveStream
{
    private static readonly int[] SampleRates = { 0, 88200, 176400, 192000, 8000, 16000, 22050, 24000, 32000, 44100, 48000, 96000 };
    private static readonly int[] SampleSizes = { 0, 8, 12, 0, 16, 20, 24, 32 };
    private static readonly byte[] Crc8Table = BuildCrc8Table();

    private readonly Stream file;
    private readonly FlacBitReader bits;
    private readonly WaveFormat format;
    private readonly int channels;
    private readonly int bitsPerSample;
    private readonly int minBlockSize;
    private readonly int maxBlockSize;
    private readonly long totalSamples;
    private readonly long firstFrameOffset;
    private readonly List<long[]> seekPoints = new List<long[]>();
    private readonly float scale;
    private int[][] block;
    private int blockSize;
    private int blockPosition;
    private long blockStart;
    private long position;
    private float[] scratch = new float[0];

    public FlacReader(string path)
        : this(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan), true)
    {
    }

    // closeOnError: whether the stream is closed when it turns out not to be playable here.
    public FlacReader(Stream stream, bool closeOnError)
    {
        file = stream;
        try
        {
            int sampleRate = 0;
            byte[] id3 = new byte[10];
            long start = 0;
            if (ReadExactly(id3, 10) && id3[0] == 0x49 && id3[1] == 0x44 && id3[2] == 0x33)
            {
                int size = ((id3[6] & 0x7f) << 21) | ((id3[7] & 0x7f) << 14) | ((id3[8] & 0x7f) << 7) | (id3[9] & 0x7f);
                start = 10 + size + ((id3[5] & 0x10) != 0 ? 10 : 0);
            }
            file.Position = start;
            byte[] magic = new byte[4];
            if (!ReadExactly(magic, 4) || magic[0] != 0x66 || magic[1] != 0x4C || magic[2] != 0x61 || magic[3] != 0x43)
                throw new InvalidDataException("Not a FLAC file.");
            bool last = false;
            byte[] header = new byte[4];
            while (!last)
            {
                if (!ReadExactly(header, 4)) throw new InvalidDataException("Truncated FLAC metadata.");
                last = (header[0] & 0x80) != 0;
                int type = header[0] & 0x7f;
                int length = (header[1] << 16) | (header[2] << 8) | header[3];
                long dataStart = file.Position;
                if (type == 0 && length >= 34)
                {
                    byte[] info = new byte[34];
                    if (!ReadExactly(info, 34)) throw new InvalidDataException("Truncated STREAMINFO.");
                    minBlockSize = (info[0] << 8) | info[1];
                    maxBlockSize = (info[2] << 8) | info[3];
                    sampleRate = (info[10] << 12) | (info[11] << 4) | (info[12] >> 4);
                    channels = ((info[12] >> 1) & 0x7) + 1;
                    bitsPerSample = (((info[12] & 1) << 4) | (info[13] >> 4)) + 1;
                    totalSamples = ((long)(info[13] & 0x0f) << 32) | ((long)info[14] << 24) | ((long)info[15] << 16) | ((long)info[16] << 8) | info[17];
                }
                else if (type == 3)
                {
                    byte[] table = new byte[length];
                    if (ReadExactly(table, length))
                    {
                        for (int i = 0; i + 18 <= length; i += 18)
                        {
                            long sample = ReadBigEndian64(table, i);
                            long offset = ReadBigEndian64(table, i + 8);
                            if (sample != -1) seekPoints.Add(new[] { sample, offset });
                        }
                    }
                }
                file.Position = dataStart + length;
            }
            firstFrameOffset = file.Position;
            if (sampleRate <= 0 || totalSamples <= 0 || bitsPerSample < 4 || bitsPerSample > 24 || channels < 1 || channels > 8)
                throw new NotSupportedException("FLAC stream is not supported by the native decoder.");
            if (maxBlockSize < 16) maxBlockSize = 65535;
            format = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
            scale = 1f / (1 << (bitsPerSample - 1));
            block = new int[channels][];
            for (int i = 0; i < channels; i++) block[i] = new int[maxBlockSize];
            bits = new FlacBitReader(file);
            bits.Seek(firstFrameOffset);
        }
        catch
        {
            if (closeOnError) file.Dispose();
            throw;
        }
    }

    public override WaveFormat WaveFormat { get { return format; } }

    public override long Length { get { return totalSamples * channels * 4; } }

    public override long Position
    {
        get { return position * channels * 4; }
        set { SeekToSample(value / (channels * 4)); }
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        int frameBytes = channels * 4;
        int wanted = count / frameBytes;
        if (scratch.Length < wanted * channels) scratch = new float[wanted * channels];
        int done = 0;
        while (done < wanted && position < totalSamples)
        {
            if (blockPosition >= blockSize)
            {
                if (!DecodeNextFrame()) break;
                if (blockStart > position) position = blockStart;
                continue;
            }
            int n = Math.Min(wanted - done, blockSize - blockPosition);
            n = (int)Math.Min(n, totalSamples - position);
            int target = done * channels;
            for (int i = 0; i < n; i++)
            {
                int source = blockPosition + i;
                for (int ch = 0; ch < channels; ch++) scratch[target++] = block[ch][source] * scale;
            }
            blockPosition += n;
            done += n;
            position += n;
        }
        int bytes = done * frameBytes;
        Buffer.BlockCopy(scratch, 0, buffer, offset, bytes);
        return bytes;
    }

    private void SeekToSample(long target)
    {
        if (target < 0) target = 0;
        if (target >= totalSamples)
        {
            position = totalSamples;
            blockSize = 0;
            blockPosition = 0;
            return;
        }

        long offset = firstFrameOffset;
        long knownSample = 0;
        foreach (long[] point in seekPoints)
        {
            if (point[0] <= target && point[0] >= knownSample)
            {
                knownSample = point[0];
                offset = firstFrameOffset + point[1];
            }
        }

        // Narrow the search further by bisecting the file on frame boundaries.
        long low = offset;
        long high = file.Length;
        for (int i = 0; i < 40 && high - low > 16384; i++)
        {
            long middle = low + (high - low) / 2;
            FlacFrameHeader found;
            if (!FindFrame(middle, high, out found))
            {
                high = middle;
                continue;
            }
            if (found.Sample <= target)
            {
                low = found.Offset;
                offset = found.Offset;
                if (target < found.Sample + found.BlockSize) break;
            }
            else
            {
                high = middle;
            }
        }

        bits.Seek(offset);
        blockSize = 0;
        blockPosition = 0;
        while (true)
        {
            if (!DecodeNextFrame())
            {
                position = totalSamples;
                return;
            }
            if (blockStart + blockSize > target)
            {
                if (blockStart >= target)
                {
                    position = blockStart;
                    blockPosition = 0;
                }
                else
                {
                    blockPosition = (int)(target - blockStart);
                    position = target;
                }
                return;
            }
        }
    }

    private bool FindFrame(long start, long limit, out FlacFrameHeader header)
    {
        header = new FlacFrameHeader();
        try
        {
            bits.Seek(start);
            long offset = start;
            int previous = -1;
            while (offset < limit)
            {
                int value = (int)bits.ReadBits(8);
                if (previous == 0xFF && (value & 0xFE) == 0xF8)
                {
                    long headerStart = offset - 1;
                    bits.Seek(headerStart);
                    if (ReadFrameHeader(out header)) return true;
                    bits.Seek(headerStart + 1);
                    offset = headerStart + 1;
                    previous = -1;
                    continue;
                }
                previous = value;
                offset++;
            }
        }
        catch (EndOfStreamException)
        {
        }
        return false;
    }

    private bool DecodeNextFrame()
    {
        for (int attempt = 0; attempt < 8; attempt++)
        {
            long start = bits.BytePosition;
            if (start >= file.Length) return false;
            try
            {
                FlacFrameHeader header;
                if (!ReadFrameHeader(out header))
                {
                    if (!FindFrame(start + 1, file.Length, out header)) return false;
                }
                DecodeFrameBody(header);
                blockStart = header.Sample;
                blockSize = header.BlockSize;
                blockPosition = 0;
                return true;
            }
            catch (EndOfStreamException)
            {
                return false;
            }
            catch (InvalidDataException)
            {
                FlacFrameHeader next;
                if (!FindFrame(start + 1, file.Length, out next)) return false;
                bits.Seek(next.Offset);
            }
        }
        return false;
    }

    private bool ReadFrameHeader(out FlacFrameHeader header)
    {
        header = new FlacFrameHeader();
        header.Offset = bits.BytePosition;
        int crc = 0;
        try
        {
            int b0 = NextHeaderByte(ref crc);
            int b1 = NextHeaderByte(ref crc);
            if (b0 != 0xFF || (b1 & 0xFE) != 0xF8) return false;
            bool variableBlocks = (b1 & 1) != 0;
            int b2 = NextHeaderByte(ref crc);
            int b3 = NextHeaderByte(ref crc);
            int sizeCode = b2 >> 4;
            int rateCode = b2 & 0x0f;
            int channelCode = b3 >> 4;
            int bitsCode = (b3 >> 1) & 7;
            if ((b3 & 1) != 0 || sizeCode == 0 || rateCode == 15 || channelCode > 10 || bitsCode == 3) return false;

            int first = NextHeaderByte(ref crc);
            long number;
            int extra;
            if ((first & 0x80) == 0) { number = first; extra = 0; }
            else if ((first & 0xE0) == 0xC0) { number = first & 0x1F; extra = 1; }
            else if ((first & 0xF0) == 0xE0) { number = first & 0x0F; extra = 2; }
            else if ((first & 0xF8) == 0xF0) { number = first & 0x07; extra = 3; }
            else if ((first & 0xFC) == 0xF8) { number = first & 0x03; extra = 4; }
            else if ((first & 0xFE) == 0xFC) { number = first & 0x01; extra = 5; }
            else if (first == 0xFE) { number = 0; extra = 6; }
            else return false;
            for (int i = 0; i < extra; i++)
            {
                int next = NextHeaderByte(ref crc);
                if ((next & 0xC0) != 0x80) return false;
                number = (number << 6) | (long)(next & 0x3F);
            }

            int size;
            if (sizeCode == 1) size = 192;
            else if (sizeCode <= 5) size = 576 << (sizeCode - 2);
            else if (sizeCode == 6) size = NextHeaderByte(ref crc) + 1;
            else if (sizeCode == 7) size = ((NextHeaderByte(ref crc) << 8) | NextHeaderByte(ref crc)) + 1;
            else size = 256 << (sizeCode - 8);

            if (rateCode == 12) NextHeaderByte(ref crc);
            else if (rateCode == 13 || rateCode == 14) { NextHeaderByte(ref crc); NextHeaderByte(ref crc); }

            int frameBits = bitsCode == 0 ? bitsPerSample : SampleSizes[bitsCode];
            int expected = crc;
            int actual = (int)bits.ReadBits(8);
            if (actual != expected) return false;

            int frameChannels = channelCode < 8 ? channelCode + 1 : 2;
            if (frameChannels != channels || frameBits != bitsPerSample) return false;
            header.BlockSize = size;
            header.Bits = frameBits;
            header.ChannelCode = channelCode;
            header.Channels = frameChannels;
            int fixedSize = minBlockSize == maxBlockSize && minBlockSize > 0 ? minBlockSize : size;
            header.Sample = variableBlocks ? number : number * fixedSize;
            return header.Sample <= totalSamples;
        }
        catch (EndOfStreamException)
        {
            return false;
        }
    }

    private int NextHeaderByte(ref int crc)
    {
        int value = (int)bits.ReadBits(8);
        crc = Crc8Table[(crc ^ value) & 0xFF];
        return value;
    }

    private void DecodeFrameBody(FlacFrameHeader header)
    {
        int size = header.BlockSize;
        if (block[0].Length < size)
        {
            for (int i = 0; i < channels; i++) block[i] = new int[size];
        }
        for (int ch = 0; ch < channels; ch++)
        {
            bool side = (header.ChannelCode == 8 && ch == 1) || (header.ChannelCode == 9 && ch == 0) || (header.ChannelCode == 10 && ch == 1);
            DecodeSubframe(block[ch], size, header.Bits + (side ? 1 : 0));
        }
        int[] left = block[0];
        int[] right = channels > 1 ? block[1] : null;
        if (header.ChannelCode == 8)
        {
            for (int i = 0; i < size; i++) right[i] = left[i] - right[i];
        }
        else if (header.ChannelCode == 9)
        {
            for (int i = 0; i < size; i++) left[i] += right[i];
        }
        else if (header.ChannelCode == 10)
        {
            for (int i = 0; i < size; i++)
            {
                int side = right[i];
                int mid = (left[i] << 1) | (side & 1);
                left[i] = (mid + side) >> 1;
                right[i] = (mid - side) >> 1;
            }
        }
        bits.AlignToByte();
        bits.ReadBits(16);
    }

    private void DecodeSubframe(int[] output, int size, int sampleBits)
    {
        if (bits.ReadBits(1) != 0) throw new InvalidDataException("Bad subframe padding.");
        int type = (int)bits.ReadBits(6);
        int wasted = 0;
        if (bits.ReadBits(1) == 1) wasted = (int)bits.ReadUnary() + 1;
        sampleBits -= wasted;
        if (sampleBits <= 0 || sampleBits > 32) throw new InvalidDataException("Bad sample size.");

        if (type == 0)
        {
            int value = bits.ReadSigned(sampleBits);
            for (int i = 0; i < size; i++) output[i] = value;
        }
        else if (type == 1)
        {
            for (int i = 0; i < size; i++) output[i] = bits.ReadSigned(sampleBits);
        }
        else if (type >= 8 && type <= 12)
        {
            int order = type - 8;
            if (order > size) throw new InvalidDataException("Bad predictor order.");
            for (int i = 0; i < order; i++) output[i] = bits.ReadSigned(sampleBits);
            DecodeResidual(output, size, order);
            RestoreFixed(output, size, order);
        }
        else if (type >= 32)
        {
            int order = (type & 31) + 1;
            if (order > size) throw new InvalidDataException("Bad predictor order.");
            for (int i = 0; i < order; i++) output[i] = bits.ReadSigned(sampleBits);
            int precision = (int)bits.ReadBits(4) + 1;
            if (precision == 16) throw new InvalidDataException("Bad LPC precision.");
            int shift = bits.ReadSigned(5);
            if (shift < 0) throw new InvalidDataException("Bad LPC shift.");
            int[] coefficients = new int[order];
            for (int i = 0; i < order; i++) coefficients[i] = bits.ReadSigned(precision);
            DecodeResidual(output, size, order);
            for (int i = order; i < size; i++)
            {
                long sum = 0;
                for (int j = 0; j < order; j++) sum += (long)coefficients[j] * output[i - 1 - j];
                output[i] += (int)(sum >> shift);
            }
        }
        else
        {
            throw new InvalidDataException("Reserved subframe type.");
        }

        if (wasted > 0)
        {
            for (int i = 0; i < size; i++) output[i] <<= wasted;
        }
    }

    private void DecodeResidual(int[] output, int size, int order)
    {
        int method = (int)bits.ReadBits(2);
        if (method > 1) throw new InvalidDataException("Reserved residual coding method.");
        int parameterBits = method == 0 ? 4 : 5;
        int escape = method == 0 ? 15 : 31;
        int partitionOrder = (int)bits.ReadBits(4);
        int partitions = 1 << partitionOrder;
        int perPartition = size >> partitionOrder;
        if (perPartition < order || (perPartition << partitionOrder) != size) throw new InvalidDataException("Bad residual partition.");
        int index = order;
        for (int partition = 0; partition < partitions; partition++)
        {
            int count = partition == 0 ? perPartition - order : perPartition;
            int parameter = (int)bits.ReadBits(parameterBits);
            if (parameter == escape)
            {
                int rawBits = (int)bits.ReadBits(5);
                for (int i = 0; i < count; i++) output[index++] = bits.ReadSigned(rawBits);
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    uint quotient = bits.ReadUnary();
                    uint value = (quotient << parameter) | bits.ReadBits(parameter);
                    output[index++] = (int)(value >> 1) ^ -(int)(value & 1);
                }
            }
        }
    }

    private static void RestoreFixed(int[] s, int size, int order)
    {
        switch (order)
        {
            case 1:
                for (int i = 1; i < size; i++) s[i] += s[i - 1];
                break;
            case 2:
                for (int i = 2; i < size; i++) s[i] += 2 * s[i - 1] - s[i - 2];
                break;
            case 3:
                for (int i = 3; i < size; i++) s[i] += 3 * s[i - 1] - 3 * s[i - 2] + s[i - 3];
                break;
            case 4:
                for (int i = 4; i < size; i++) s[i] += 4 * s[i - 1] - 6 * s[i - 2] + 4 * s[i - 3] - s[i - 4];
                break;
        }
    }

    private bool ReadExactly(byte[] data, int count)
    {
        int total = 0;
        while (total < count)
        {
            int read = file.Read(data, total, count - total);
            if (read <= 0) return false;
            total += read;
        }
        return true;
    }

    private static long ReadBigEndian64(byte[] data, int offset)
    {
        long value = 0;
        for (int i = 0; i < 8; i++) value = (value << 8) | data[offset + i];
        return value;
    }

    private static byte[] BuildCrc8Table()
    {
        byte[] table = new byte[256];
        for (int i = 0; i < 256; i++)
        {
            int crc = i;
            for (int bit = 0; bit < 8; bit++) crc = (crc & 0x80) != 0 ? ((crc << 1) ^ 0x07) : (crc << 1);
            table[i] = (byte)(crc & 0xFF);
        }
        return table;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) file.Dispose();
        base.Dispose(disposing);
    }
}

// ───────────────────────────── Audio engine (NAudio / WASAPI) ─────────────────────────────

internal sealed class TrackSegment : IDisposable
{
    public Track Track;
    public WaveStream Reader;
    public ISampleProvider Samples;
    public volatile float Gain = 1f;
    public bool HasRead;
    public TimeSpan? PendingStart;
    public StreamDownload Download;
    public Stream Saved; // a song saved for offline listening

    // Media Foundation ignores a seek made before the first read, so the seek is applied after one small read.
    public int Read(float[] buffer, int offset, int count)
    {
        if (!HasRead)
        {
            HasRead = true;
            if (PendingStart.HasValue)
            {
                float[] scratch = new float[Math.Max(64, Samples.WaveFormat.Channels * 32)];
                Samples.Read(scratch, 0, scratch.Length);
                try { Reader.CurrentTime = PendingStart.Value; }
                catch { }
                PendingStart = null;
            }
        }
        return Samples.Read(buffer, offset, count);
    }

    // Wakes up a decoder that waits for the network. Must come before the output is stopped.
    public void Cancel()
    {
        if (Download != null) Download.Cancel();
    }

    public void Dispose()
    {
        Cancel();
        WaveStream reader = Reader;
        Reader = null;
        if (reader != null)
        {
            try { reader.Dispose(); }
            catch { }
        }
        if (Download != null) Download.Dispose();
        if (Saved != null) Saved.Dispose();
    }
}

// Plays one track after another in the same output stream, so there is no gap between songs.
// Only the audio thread reads; the UI thread hands over the next track and seek requests without locking,
// so the UI never waits on the decoder.
internal sealed class GaplessSource : ISampleProvider, IDisposable
{
    private readonly WaveFormat format;
    private volatile TrackSegment current;
    private TrackSegment next;
    private long pendingSeekTicks = -1;

    public GaplessSource(TrackSegment first)
    {
        current = first;
        format = first.Samples.WaveFormat;
    }

    public event Action<TrackSegment> Advanced;

    public WaveFormat WaveFormat { get { return format; } }

    public TrackSegment Current { get { return current; } }

    public bool Accepts(TrackSegment segment)
    {
        WaveFormat other = segment.Samples.WaveFormat;
        return other.SampleRate == format.SampleRate && other.Channels == format.Channels;
    }

    public void SetNext(TrackSegment segment)
    {
        TrackSegment old = Interlocked.Exchange(ref next, segment);
        if (old != null && old != segment) old.Dispose();
    }

    public void Cancel()
    {
        TrackSegment segment = current;
        if (segment != null) segment.Cancel();
    }

    public void Seek(TimeSpan position)
    {
        Interlocked.Exchange(ref pendingSeekTicks, Math.Max(0, position.Ticks));
    }

    public int Read(float[] buffer, int offset, int count)
    {
        TrackSegment advanced = null;
        int total = 0;
        long seek = Interlocked.Exchange(ref pendingSeekTicks, -1);
        if (seek >= 0 && current != null && current.Reader != null)
        {
            try
            {
                if (current.HasRead) current.Reader.CurrentTime = TimeSpan.FromTicks(seek);
                else current.PendingStart = TimeSpan.FromTicks(seek);
            }
            catch
            {
            }
        }
        while (total < count && current != null)
        {
            int read = current.Read(buffer, offset + total, count - total);
            if (read > 0)
            {
                float gain = current.Gain;
                if (gain != 1f)
                {
                    int stop = offset + total + read;
                    for (int i = offset + total; i < stop; i++) buffer[i] *= gain;
                }
                total += read;
                continue;
            }
            TrackSegment candidate = Interlocked.Exchange(ref next, null);
            if (candidate != null && Accepts(candidate))
            {
                TrackSegment finished = current;
                current = candidate;
                advanced = candidate;
                finished.Dispose();
                continue;
            }
            if (candidate != null) candidate.Dispose();
            break;
        }
        Action<TrackSegment> handler = Advanced;
        if (advanced != null && handler != null) handler(advanced);
        return total;
    }

    public void Dispose()
    {
        TrackSegment last = current;
        current = null;
        if (last != null) last.Dispose();
        TrackSegment pending = Interlocked.Exchange(ref next, null);
        if (pending != null) pending.Dispose();
    }
}
// ───────────────────────────── Equalizer ─────────────────────────────

// Equalizer settings shared between the UI thread (writes) and the audio thread (reads).
internal sealed class EqualizerSettings
{
    public static readonly double[] Frequencies = { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 };
    private readonly object sync = new object();
    private readonly double[] gains = new double[Frequencies.Length];
    private double preamp;
    private bool enabled;
    private int version;

    public int Version { get { return Thread.VolatileRead(ref version); } }

    public void Update(bool isEnabled, double preampDb, double[] gainsDb)
    {
        lock (sync)
        {
            enabled = isEnabled;
            preamp = preampDb;
            Array.Copy(gainsDb, gains, gains.Length);
        }
        Interlocked.Increment(ref version);
    }

    // True when the equalizer is on and not completely flat, so it actually changes the sound.
    public bool IsActive
    {
        get
        {
            double ignored;
            return Read(out ignored, new double[gains.Length]);
        }
    }

    public bool Read(out double preampDb, double[] gainsOut)
    {
        lock (sync)
        {
            preampDb = preamp;
            Array.Copy(gains, gainsOut, gains.Length);
            return enabled && (preamp != 0 || gains.Any(g => g != 0));
        }
    }
}

// 10-band graphic equalizer: one peaking filter per band (RBJ cookbook, one octave wide) for every channel.
// When the equalizer is off or flat, samples pass through untouched, so bit-perfect output is kept.
internal sealed class EqualizerSampleProvider : ISampleProvider
{
    private const double BandQ = 1.41;
    private const double LimitThreshold = 0.89;
    private readonly ISampleProvider source;
    private readonly EqualizerSettings settings;
    private readonly int channels;
    private readonly double sampleRate;
    private readonly int bands = EqualizerSettings.Frequencies.Length;
    private readonly double[] gains;
    private readonly double[] b0, b1, b2, a1, a2;
    private readonly double[] z1, z2;
    private int seenVersion = -1;
    private bool active;
    private double preampFactor = 1;

    public EqualizerSampleProvider(ISampleProvider source, EqualizerSettings settings)
    {
        this.source = source;
        this.settings = settings;
        channels = Math.Max(1, source.WaveFormat.Channels);
        sampleRate = source.WaveFormat.SampleRate;
        gains = new double[bands];
        b0 = new double[bands];
        b1 = new double[bands];
        b2 = new double[bands];
        a1 = new double[bands];
        a2 = new double[bands];
        z1 = new double[bands * channels];
        z2 = new double[bands * channels];
    }

    public WaveFormat WaveFormat { get { return source.WaveFormat; } }

    private void Configure()
    {
        double preampDb;
        bool nowActive = settings.Read(out preampDb, gains);
        if (nowActive && !active)
        {
            Array.Clear(z1, 0, z1.Length);
            Array.Clear(z2, 0, z2.Length);
        }
        active = nowActive;
        preampFactor = Math.Pow(10, preampDb / 20);
        for (int band = 0; band < bands; band++)
        {
            double frequency = EqualizerSettings.Frequencies[band];
            if (frequency >= sampleRate * 0.45)
            {
                b0[band] = 1;
                b1[band] = b2[band] = a1[band] = a2[band] = 0;
                continue;
            }
            // A gain of 0 dB gives matching numerator and denominator, so the band is transparent
            // and its filter state stays continuous when the gain is changed later.
            double amplitude = Math.Pow(10, gains[band] / 40);
            double w0 = 2 * Math.PI * frequency / sampleRate;
            double alpha = Math.Sin(w0) / (2 * BandQ);
            double cos = Math.Cos(w0);
            double a0 = 1 + alpha / amplitude;
            b0[band] = (1 + alpha * amplitude) / a0;
            b1[band] = -2 * cos / a0;
            b2[band] = (1 - alpha * amplitude) / a0;
            a1[band] = -2 * cos / a0;
            a2[band] = (1 - alpha / amplitude) / a0;
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        int read = source.Read(buffer, offset, count);
        int version = settings.Version;
        if (version != seenVersion)
        {
            seenVersion = version;
            Configure();
        }
        if (!active || read <= 0) return read;
        for (int i = 0; i < read; i++)
        {
            int channel = i % channels;
            double x = buffer[offset + i] * preampFactor;
            for (int band = 0, state = channel; band < bands; band++, state += channels)
            {
                double y = b0[band] * x + z1[state];
                z1[state] = b1[band] * x - a1[band] * y + z2[state];
                z2[state] = b2[band] * x - a2[band] * y;
                x = y;
            }
            buffer[offset + i] = (float)SoftLimit(x);
        }
        // Flush tiny values so long silences never fall into slow denormal arithmetic.
        for (int i = 0; i < z1.Length; i++)
        {
            if (Math.Abs(z1[i]) < 1e-30) z1[i] = 0;
            if (Math.Abs(z2[i]) < 1e-30) z2[i] = 0;
        }
        return read;
    }

    // Leaves normal levels untouched and rounds off peaks above -1 dBFS instead of clipping them harshly.
    private static double SoftLimit(double x)
    {
        double magnitude = Math.Abs(x);
        if (magnitude <= LimitThreshold) return x;
        double room = 1 - LimitThreshold;
        double limited = LimitThreshold + room * Math.Tanh((magnitude - LimitThreshold) / room);
        return x < 0 ? -limited : limited;
    }
}

internal sealed class AudioEngine : IDisposable
{
    private readonly Dispatcher dispatcher;
    private WasapiOut output;
    private GaplessSource source;
    private VolumeSampleProvider volumeStage;
    private float volume = 0.75f;
    private int prefetchToken;
    private int openToken;

    public AudioEngine(Dispatcher dispatcher)
    {
        this.dispatcher = dispatcher;
        ReplayGainMode = "track";
        Gapless = true;
        OutputDescription = "";
        Equalizer = new EqualizerSettings();
    }

    public EqualizerSettings Equalizer { get; private set; }

    public bool Exclusive { get; set; }
    public string ReplayGainMode { get; set; }
    public bool Gapless { get; set; }
    public string OutputDescription { get; private set; }
    public bool ExclusiveFellBack { get; private set; }

    public event Action<Track> TrackStarted;
    public event Action Ended;
    public event Action<Exception> Failed;
    public event Action<Track, string> RadioTitle;

    // True while an online song or station is connecting.
    public bool IsOpening { get; private set; }

    public bool IsActive { get { return output != null; } }

    public bool IsPlaying { get { return output != null && output.PlaybackState == PlaybackState.Playing; } }

    public TimeSpan Position
    {
        get
        {
            GaplessSource current = source;
            if (current == null) return TimeSpan.Zero;
            TrackSegment segment = current.Current;
            WaveStream reader = segment == null ? null : segment.Reader;
            try { return reader == null ? TimeSpan.Zero : reader.CurrentTime; }
            catch { return TimeSpan.Zero; }
        }
    }

    public TimeSpan Duration
    {
        get
        {
            GaplessSource current = source;
            if (current == null) return TimeSpan.Zero;
            TrackSegment segment = current.Current;
            WaveStream reader = segment == null ? null : segment.Reader;
            try { return reader == null ? TimeSpan.Zero : reader.TotalTime; }
            catch { return TimeSpan.Zero; }
        }
    }

    public float Volume
    {
        get { return volume; }
        set
        {
            volume = Math.Max(0f, Math.Min(1f, value));
            VolumeSampleProvider stage = volumeStage;
            if (stage != null) stage.Volume = volume;
        }
    }

    public static float ComputeGain(Track track, string mode, out double appliedDb)
    {
        appliedDb = Double.NaN;
        if (track == null || mode == "off") return 1f;
        double gain = mode == "album" && !Double.IsNaN(track.AlbumGain) ? track.AlbumGain : track.TrackGain;
        double peak = mode == "album" && !Double.IsNaN(track.AlbumGain) ? track.AlbumPeak : track.TrackPeak;
        if (Double.IsNaN(gain))
        {
            gain = track.AlbumGain;
            peak = track.AlbumPeak;
        }
        if (Double.IsNaN(gain)) return 1f;
        double factor = Math.Pow(10, gain / 20.0);
        if (!Double.IsNaN(peak) && peak > 0 && factor * peak > 1.0) factor = 1.0 / peak;
        appliedDb = 20 * Math.Log10(factor);
        return (float)factor;
    }

    private void ReportRadioTitle(Track track, string title)
    {
        dispatcher.BeginInvoke(new Action(delegate
        {
            Action<Track, string> handler = RadioTitle;
            if (handler != null) handler(track, title);
        }));
    }

    private TrackSegment OpenSegment(Track track)
    {
        if (track.IsOnline)
        {
            TrackSegment online = OnlineAudio.Open(track, ReportRadioTitle);
            double unused;
            online.Gain = ComputeGain(track, ReplayGainMode, out unused);
            return online;
        }
        WaveStream reader = null;
        if (String.Equals(System.IO.Path.GetExtension(track.Path), ".flac", StringComparison.OrdinalIgnoreCase))
        {
            try { reader = new FlacReader(track.Path); }
            catch (NotSupportedException) { reader = null; }
        }
        if (reader == null)
        {
            MediaFoundationReader.MediaFoundationReaderSettings settings = new MediaFoundationReader.MediaFoundationReaderSettings();
            settings.RequestFloatOutput = true;
            reader = new MediaFoundationReader(track.Path, settings);
        }
        TrackSegment segment = new TrackSegment();
        segment.Track = track;
        segment.Reader = reader;
        segment.Samples = reader.ToSampleProvider();
        double ignored;
        segment.Gain = ComputeGain(track, ReplayGainMode, out ignored);
        return segment;
    }

    public void Play(Track track, TimeSpan startAt)
    {
        Stop();
        // Media Foundation decoders are created on a worker (MTA) thread so they never depend on the UI thread.
        TrackSegment segment;
        try { segment = Task.Factory.StartNew(() => OpenSegment(track)).Result; }
        catch (AggregateException ex) { throw ex.InnerException ?? ex; }
        Start(track, segment, startAt);
    }

    // Online songs and stations: connects in the background so the window never freezes.
    public void PlayOnline(Track track, TimeSpan startAt, bool paused, Action<Exception> failed)
    {
        Stop();
        int token = openToken;
        IsOpening = true;
        ThreadPool.QueueUserWorkItem(delegate
        {
            TrackSegment segment = null;
            Exception problem = null;
            try { segment = OpenSegment(track); }
            catch (Exception ex) { problem = ex; }
            dispatcher.BeginInvoke(new Action(delegate
            {
                if (token != openToken)
                {
                    if (segment != null) segment.Dispose();
                    return;
                }
                IsOpening = false;
                if (problem == null)
                {
                    try
                    {
                        Start(track, segment, startAt);
                        if (paused) Pause();
                        return;
                    }
                    catch (Exception ex) { problem = ex; }
                }
                failed(problem);
            }));
        });
    }

    private void Start(Track track, TrackSegment segment, TimeSpan startAt)
    {
        GaplessSource newSource = null;
        WasapiOut newOutput = null;
        try
        {
            if (startAt > TimeSpan.Zero) segment.PendingStart = startAt;
            newSource = new GaplessSource(segment);
            VolumeSampleProvider stage = new VolumeSampleProvider(new EqualizerSampleProvider(newSource, Equalizer));
            stage.Volume = volume;
            newOutput = CreateOutput(stage, track);
            AttachChain(newSource, stage, newOutput);
        }
        catch
        {
            if (newOutput != null) newOutput.Dispose();
            if (newSource != null) newSource.Dispose();
            else segment.Dispose();
            throw;
        }
        newOutput.Play();
        Action<Track> started = TrackStarted;
        if (started != null) started(track);
    }

    // Wires up a freshly created output chain as the active one.
    private void AttachChain(GaplessSource newSource, VolumeSampleProvider stage, WasapiOut newOutput)
    {
        GaplessSource capturedSource = newSource;
        newSource.Advanced += delegate(TrackSegment segment)
        {
            dispatcher.BeginInvoke(new Action(delegate
            {
                Action<Track> started = TrackStarted;
                if (source == capturedSource && started != null) started(segment.Track);
            }));
        };
        WasapiOut capturedOutput = newOutput;
        newOutput.PlaybackStopped += delegate(object sender, StoppedEventArgs args)
        {
            if (output != capturedOutput) return;
            Exception error = args.Exception;
            Stop();
            if (error != null)
            {
                Action<Exception> failed = Failed;
                if (failed != null) failed(error);
            }
            else
            {
                Action ended = Ended;
                if (ended != null) ended();
            }
        };
        source = newSource;
        volumeStage = stage;
        output = newOutput;
    }

    private WasapiOut CreateOutput(ISampleProvider samples, Track track)
    {
        WaveFormat input = samples.WaveFormat;
        ExclusiveFellBack = false;
        if (Exclusive)
        {
            WasapiOut exclusive = CreateExclusiveOutput(samples, track);
            if (exclusive != null) return exclusive;
            ExclusiveFellBack = true;
        }
        WasapiOut shared = new WasapiOut(AudioClientShareMode.Shared, true, 120);
        try
        {
            shared.Init(new SampleToWaveProvider(samples));
        }
        catch
        {
            shared.Dispose();
            throw;
        }
        WaveFormat mix = shared.OutputWaveFormat;
        OutputDescription = mix.SampleRate == input.SampleRate
            ? String.Format("WASAPI Shared · {0} kHz", PlayerWindow.FormatKhz(mix.SampleRate))
            : String.Format("WASAPI Shared · {0} → {1} kHz", PlayerWindow.FormatKhz(input.SampleRate), PlayerWindow.FormatKhz(mix.SampleRate));
        return shared;
    }

    // Picks the best format the sound card accepts in exclusive mode: the file's own rate when possible
    // (bit-perfect), otherwise a supported rate with high-quality resampling.
    private WasapiOut CreateExclusiveOutput(ISampleProvider samples, Track track)
    {
        WaveFormat input = samples.WaveFormat;
        MMDevice device;
        try { device = new MMDeviceEnumerator().GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia); }
        catch { return null; }
        int[] rates = new[] { input.SampleRate, 48000, 44100, 96000, 88200, 192000, 176400 }.Distinct().ToArray();
        int[] depths = { 24, 16 };
        bool[] eventModes = { true, false };
        foreach (int rate in rates)
        {
            foreach (int bits in depths)
            {
                bool supported;
                try { supported = device.AudioClient.IsFormatSupported(AudioClientShareMode.Exclusive, new WaveFormatExtensible(rate, bits, input.Channels)); }
                catch { supported = false; }
                if (!supported) continue;
                foreach (bool eventSync in eventModes)
                {
                    WasapiOut candidate = null;
                    try
                    {
                        ISampleProvider chain = rate == input.SampleRate ? samples : new WdlResamplingSampleProvider(samples, rate);
                        IWaveProvider wave = bits == 24 ? (IWaveProvider)new SampleToWaveProvider24(chain) : new SampleToWaveProvider16(chain);
                        candidate = new WasapiOut(device, AudioClientShareMode.Exclusive, eventSync, 100);
                        candidate.Init(wave);
                        WaveFormat actual = candidate.OutputWaveFormat;
                        if (actual.SampleRate != rate || actual.BitsPerSample != bits)
                        {
                            candidate.Dispose();
                            continue;
                        }
                        bool bitPerfect = rate == input.SampleRate && (track == null || track.Bits <= 0 || track.Bits <= bits);
                        OutputDescription = String.Format("WASAPI Exclusive · {0}-bit / {1} kHz", bits, PlayerWindow.FormatKhz(rate)) +
                            (bitPerfect ? " · bit-perfect" : rate != input.SampleRate
                                ? String.Format(" · resample {0} → {1} kHz", PlayerWindow.FormatKhz(input.SampleRate), PlayerWindow.FormatKhz(rate))
                                : "");
                        return candidate;
                    }
                    catch
                    {
                        if (candidate != null)
                        {
                            try { candidate.Dispose(); }
                            catch { }
                        }
                    }
                }
            }
        }
        return null;
    }

    public void PrepareNext(Track next)
    {
        GaplessSource current = source;
        int token = ++prefetchToken;
        if (current == null) return;
        if (next == null || !Gapless)
        {
            current.SetNext(null);
            return;
        }
        ThreadPool.QueueUserWorkItem(delegate
        {
            TrackSegment segment;
            try { segment = OpenSegment(next); }
            catch { return; }
            dispatcher.BeginInvoke(new Action(delegate
            {
                if (token != prefetchToken || source != current || !current.Accepts(segment))
                {
                    segment.Dispose();
                    if (token == prefetchToken && source == current) current.SetNext(null);
                    return;
                }
                current.SetNext(segment);
            }));
        });
    }

    public void ApplyReplayGain()
    {
        GaplessSource current = source;
        TrackSegment segment = current == null ? null : current.Current;
        if (segment == null) return;
        double ignored;
        segment.Gain = ComputeGain(segment.Track, ReplayGainMode, out ignored);
    }

    public void Pause()
    {
        if (output != null && output.PlaybackState == PlaybackState.Playing) output.Pause();
    }

    public void Resume()
    {
        if (output != null && output.PlaybackState != PlaybackState.Playing) output.Play();
    }

    public void Seek(TimeSpan position)
    {
        GaplessSource current = source;
        if (current != null) current.Seek(position);
    }

    public void Stop()
    {
        prefetchToken++;
        openToken++;
        IsOpening = false;
        WasapiOut oldOutput = output;
        GaplessSource oldSource = source;
        if (oldSource != null) oldSource.Cancel();
        output = null;
        source = null;
        volumeStage = null;
        if (oldOutput != null)
        {
            try { oldOutput.Stop(); }
            catch { }
            try { oldOutput.Dispose(); }
            catch { }
        }
        if (oldSource != null) oldSource.Dispose();
    }

    public void Dispose()
    {
        Stop();
    }
}

// ───────────────────────────── Discord Rich Presence ─────────────────────────────

// Talks to the Discord desktop app over its local named pipe (discord-ipc-0 … 9), the same channel games and
// Spotify use to show "Listening to …" on a profile. It runs on its own thread, reconnects when Discord starts
// later, and only ever sends the latest activity (Discord allows about five updates per 20 seconds).
internal sealed class DiscordPresence : IDisposable
{
    public const string StatusOff = "off";
    public const string StatusNoId = "noId";
    public const string StatusWaiting = "waiting";
    public const string StatusConnected = "connected";
    public const string StatusRejected = "rejected";

    internal static string PipePrefix = "discord-ipc-";

    private readonly object gate = new object();
    private readonly object writeGate = new object();
    private readonly AutoResetEvent wake = new AutoResetEvent(false);
    private readonly Queue<DateTime> sendTimes = new Queue<DateTime>();
    private readonly Thread worker;
    private bool enabled;
    private string clientId = "";
    private string activityJson;
    private bool activityDirty;
    private bool disposed;
    private int configVersion;
    private int connectedVersion = -1;
    private int rejectedVersion = -1;
    private DateTime connectedAt;
    private volatile System.IO.Pipes.NamedPipeClientStream pipe;
    private volatile bool ready;
    private volatile bool broken;
    private volatile bool rejected;
    private bool sentOnConnection;
    private string status = StatusOff;
    private string lastError = "";

    public DiscordPresence()
    {
        worker = new Thread(Run) { IsBackground = true, Name = "Discord presence" };
        worker.Start();
    }

    // Raised on the presence thread whenever Status or LastError changes.
    public event Action StatusChanged;

    // Raised on the reader thread when someone pressed Join on a Discord status of ours: the join secret (a Jam code).
    public event Action<string> JoinRequested;

    public string Status { get { lock (gate) return status; } }

    public string LastError { get { lock (gate) return lastError; } }

    public static bool IsValidClientId(string id)
    {
        return !String.IsNullOrEmpty(id) && id.Length >= 15 && id.Length <= 21 && id.All(c => c >= '0' && c <= '9');
    }

    public void Configure(bool isEnabled, string id)
    {
        id = (id ?? "").Trim();
        lock (gate)
        {
            if (enabled == isEnabled && clientId == id) return;
            enabled = isEnabled;
            clientId = id;
            configVersion++;
            activityDirty = true;
        }
        wake.Set();
    }

    // activity is the JSON object for SET_ACTIVITY, or null to clear the profile.
    public void SetActivity(string activity)
    {
        lock (gate)
        {
            activityJson = String.IsNullOrWhiteSpace(activity) ? null : activity;
            activityDirty = true;
        }
        wake.Set();
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
        }
        wake.Set();
        worker.Join(1500);
    }

    private void Run()
    {
        DateTime nextAttempt = DateTime.MinValue;
        while (true)
        {
            bool isEnabled, dirty;
            string id, activity;
            int version;
            lock (gate)
            {
                if (disposed) break;
                isEnabled = enabled;
                id = clientId;
                version = configVersion;
                dirty = activityDirty;
                activity = activityJson;
            }
            if (pipe != null && (broken || version != connectedVersion))
            {
                if (rejected) rejectedVersion = connectedVersion;
                Disconnect();
                nextAttempt = DateTime.UtcNow.AddSeconds(2);
                continue;
            }
            if (!isEnabled) { SetStatus(StatusOff); wake.WaitOne(); continue; }
            if (!IsValidClientId(id)) { SetStatus(StatusNoId); wake.WaitOne(); continue; }
            if (pipe == null)
            {
                if (rejectedVersion == version) { SetStatus(StatusRejected); wake.WaitOne(); continue; }
                TimeSpan delay = nextAttempt - DateTime.UtcNow;
                if (delay > TimeSpan.Zero) { wake.WaitOne(delay); continue; }
                if (!Connect(id))
                {
                    SetStatus(StatusWaiting);
                    nextAttempt = DateTime.UtcNow.AddSeconds(10);
                    continue;
                }
                connectedVersion = version;
                lock (gate) activityDirty = true;
                continue;
            }
            if (!ready)
            {
                if (DateTime.UtcNow - connectedAt > TimeSpan.FromSeconds(10)) broken = true;
                else wake.WaitOne(200);
                continue;
            }
            if (!dirty) { wake.WaitOne(); continue; }
            if (activity == null && !sentOnConnection)
            {
                // A fresh connection has nothing to clear; keep the rate-limit budget for real updates.
                lock (gate) activityDirty = false;
                continue;
            }
            TimeSpan wait = RateLimitDelay();
            if (wait > TimeSpan.Zero) { wake.WaitOne(wait); continue; }
            lock (gate) activityDirty = false;
            sendTimes.Enqueue(DateTime.UtcNow);
            sentOnConnection = true;
            if (!Send(1, BuildSetActivity(activity)))
            {
                broken = true;
                lock (gate) activityDirty = true;
            }
        }
        // Shutting down: clear the profile right away (Discord would also do it once the pipe closes).
        if (pipe != null && ready) Send(1, BuildSetActivity(null));
        Disconnect();
    }

    private TimeSpan RateLimitDelay()
    {
        DateTime now = DateTime.UtcNow;
        while (sendTimes.Count > 0 && now - sendTimes.Peek() > TimeSpan.FromSeconds(20)) sendTimes.Dequeue();
        if (sendTimes.Count >= 5) return sendTimes.Peek().AddSeconds(20.5) - now;
        return TimeSpan.Zero;
    }

    private bool Connect(string id)
    {
        for (int i = 0; i < 10; i++)
        {
            System.IO.Pipes.NamedPipeClientStream candidate = new System.IO.Pipes.NamedPipeClientStream(
                ".", PipePrefix + i, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous);
            try { candidate.Connect(150); }
            catch
            {
                candidate.Dispose();
                continue;
            }
            ready = false;
            broken = false;
            rejected = false;
            sentOnConnection = false;
            connectedAt = DateTime.UtcNow;
            pipe = candidate;
            Thread reader = new Thread(ReadLoop) { IsBackground = true, Name = "Discord reader" };
            reader.Start(candidate);
            if (Send(0, "{\"v\":1,\"client_id\":" + Json(id) + "}")) return true;
            Disconnect();
            return false;
        }
        return false;
    }

    private void Disconnect()
    {
        System.IO.Pipes.NamedPipeClientStream old = pipe;
        pipe = null;
        ready = false;
        broken = false;
        if (old == null) return;
        try { old.Dispose(); }
        catch { }
    }

    private bool Send(int opcode, string json)
    {
        System.IO.Pipes.NamedPipeClientStream target = pipe;
        if (target == null) return false;
        byte[] body = Encoding.UTF8.GetBytes(json);
        byte[] frame = new byte[8 + body.Length];
        BitConverter.GetBytes(opcode).CopyTo(frame, 0);
        BitConverter.GetBytes(body.Length).CopyTo(frame, 4);
        body.CopyTo(frame, 8);
        try
        {
            lock (writeGate)
            {
                target.Write(frame, 0, frame.Length);
                target.Flush();
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void ReadLoop(object state)
    {
        System.IO.Pipes.NamedPipeClientStream source = (System.IO.Pipes.NamedPipeClientStream)state;
        byte[] header = new byte[8];
        try
        {
            while (true)
            {
                if (!ReadExactly(source, header)) break;
                int opcode = BitConverter.ToInt32(header, 0);
                int length = BitConverter.ToInt32(header, 4);
                if (length < 0 || length > (1 << 20)) break;
                byte[] body = new byte[length];
                if (!ReadExactly(source, body)) break;
                string text = Encoding.UTF8.GetString(body);
                if (opcode == 3)
                {
                    if (source == pipe) Send(4, text);
                }
                else if (opcode == 2)
                {
                    // CLOSE. Before READY this means Discord refused the Application ID.
                    if (!ready && source == pipe)
                    {
                        rejected = true;
                        SetError(ReadJsonString(text, "message"));
                    }
                    break;
                }
                else if (opcode == 1 && source == pipe)
                {
                    if (text.Contains("\"evt\":\"READY\""))
                    {
                        // Join buttons on someone's Discord status lead here (and Discord starts Graxify for them first).
                        Send(1, "{\"cmd\":\"SUBSCRIBE\",\"evt\":\"ACTIVITY_JOIN\",\"args\":{},\"nonce\":\"" + Guid.NewGuid().ToString("N") + "\"}");
                        ready = true;
                        SetError("");
                        SetStatus(StatusConnected);
                        wake.Set();
                    }
                    else if (text.Contains("\"evt\":\"ERROR\""))
                    {
                        SetError(ReadJsonString(text, "message"));
                    }
                    else if (text.Contains("\"evt\":\"ACTIVITY_JOIN\""))
                    {
                        string secret = ReadJsonString(text, "secret");
                        Action<string> handler = JoinRequested;
                        if (secret.Length > 0 && handler != null) handler(secret);
                    }
                }
            }
        }
        catch
        {
        }
        if (source == pipe)
        {
            broken = true;
            wake.Set();
        }
    }

    private static bool ReadExactly(Stream stream, byte[] buffer)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int read = stream.Read(buffer, total, buffer.Length - total);
            if (read <= 0) return false;
            total += read;
        }
        return true;
    }

    private void SetStatus(string value)
    {
        Action handler;
        lock (gate)
        {
            if (status == value) return;
            status = value;
            handler = StatusChanged;
        }
        if (handler != null) handler();
    }

    private void SetError(string value)
    {
        Action handler;
        lock (gate)
        {
            if (lastError == (value ?? "")) return;
            lastError = value ?? "";
            handler = StatusChanged;
        }
        if (handler != null) handler();
    }

    private static string BuildSetActivity(string activity)
    {
        return "{\"cmd\":\"SET_ACTIVITY\",\"args\":{\"pid\":" + System.Diagnostics.Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture)
            + ",\"activity\":" + (activity ?? "null") + "},\"nonce\":\"" + Guid.NewGuid().ToString("N") + "\"}";
    }

    // Pulls "key":"value" out of a small Discord reply; good enough for error messages.
    private static string ReadJsonString(string json, string key)
    {
        System.Text.RegularExpressions.Match match = System.Text.RegularExpressions.Regex.Match(
            json, "\"" + key + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
        return match.Success ? System.Text.RegularExpressions.Regex.Unescape(match.Groups[1].Value) : "";
    }

    public static string Json(string value)
    {
        StringBuilder builder = new StringBuilder((value ?? "").Length + 2);
        builder.Append('"');
        foreach (char c in value ?? "")
        {
            switch (c)
            {
                case '"': builder.Append("\\\""); break;
                case '\\': builder.Append("\\\\"); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                default:
                    if (c < 0x20) builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else builder.Append(c);
                    break;
            }
        }
        builder.Append('"');
        return builder.ToString();
    }

    // Discord wants 2–128 characters in each text line.
    public static string Fit(string text, int max)
    {
        text = (text ?? "").Trim();
        if (text.Length > max)
        {
            int cut = max - 1;
            if (Char.IsHighSurrogate(text[cut - 1])) cut--;
            text = text.Substring(0, cut).TrimEnd() + "…";
        }
        while (text.Length < 2) text += "\u2800";
        return text;
    }
}

// Remembers the tags of every scanned file, so opening Graxify only reads files that are new or changed
// instead of every song again. A file counts as unchanged while its size and last-write time stay the same.
internal static class ScanCache
{
    private const string Header = "graxify-scan 1";
    private static readonly object Gate = new object();
    private static Dictionary<string, string[]> entries;
    private static bool dirty;

    private static string FilePath { get { return System.IO.Path.Combine(AppInfo.DataDirectory, "scan-cache.txt"); } }

    private static void EnsureLoaded()
    {
        if (entries != null) return;
        entries = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(FilePath)) return;
            using (StreamReader reader = new StreamReader(FilePath, Encoding.UTF8))
            {
                if (reader.ReadLine() != Header) return;
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    string[] parts = line.Split('\t');
                    if (parts.Length != 25) continue;
                    for (int i = 0; i < parts.Length; i++) parts[i] = Unescape(parts[i]);
                    entries[parts[0]] = parts;
                }
            }
        }
        catch
        {
            entries.Clear();
        }
    }

    public static Track Find(string path, long length, long ticks)
    {
        lock (Gate)
        {
            EnsureLoaded();
            string[] p;
            if (!entries.TryGetValue(path, out p)) return null;
            if (p[1] != length.ToString(CultureInfo.InvariantCulture) || p[2] != ticks.ToString(CultureInfo.InvariantCulture)) return null;
            try
            {
                Track track = new Track { Path = path };
                track.Title = p[3]; track.Artist = p[4]; track.AlbumArtistTag = Null(p[5]); track.Album = p[6];
                track.Genre = p[7]; track.Format = p[8];
                track.Year = Int(p[9]); track.TrackNo = Int(p[10]); track.DiscNo = Int(p[11]);
                track.SampleRate = Int(p[12]); track.Bits = Int(p[13]); track.Channels = Int(p[14]); track.Bitrate = Int(p[15]);
                track.DurationSeconds = Dbl(p[16]); track.TrackGain = Dbl(p[17]); track.TrackPeak = Dbl(p[18]);
                track.AlbumGain = Dbl(p[19]); track.AlbumPeak = Dbl(p[20]);
                track.CoverOffset = Int64.Parse(p[21], CultureInfo.InvariantCulture); track.CoverLength = Int(p[22]);
                track.ArtistMissing = p[23] == "1"; track.AlbumMissing = p[24] == "1";
                return track;
            }
            catch
            {
                return null;
            }
        }
    }

    public static void Store(Track t, long length, long ticks)
    {
        string[] p = new string[]
        {
            t.Path, length.ToString(CultureInfo.InvariantCulture), ticks.ToString(CultureInfo.InvariantCulture),
            t.Title ?? "", t.Artist ?? "", t.AlbumArtistTag ?? "\u0000", t.Album ?? "", t.Genre ?? "", t.Format ?? "",
            Str(t.Year), Str(t.TrackNo), Str(t.DiscNo), Str(t.SampleRate), Str(t.Bits), Str(t.Channels), Str(t.Bitrate),
            Str(t.DurationSeconds), Str(t.TrackGain), Str(t.TrackPeak), Str(t.AlbumGain), Str(t.AlbumPeak),
            t.CoverOffset.ToString(CultureInfo.InvariantCulture), Str(t.CoverLength),
            t.ArtistMissing ? "1" : "0", t.AlbumMissing ? "1" : "0"
        };
        lock (Gate)
        {
            EnsureLoaded();
            entries[t.Path] = p;
            dirty = true;
        }
    }

    // Drops songs that were under this folder but are gone now, then writes the cache if anything changed.
    public static void Finish(string root, HashSet<string> seen)
    {
        lock (Gate)
        {
            EnsureLoaded();
            string prefix = root.TrimEnd('\\') + "\\";
            List<string> gone = entries.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !seen.Contains(k)).ToList();
            foreach (string key in gone) entries.Remove(key);
            if (gone.Count > 0) dirty = true;
            if (!dirty) return;
            try
            {
                string temp = FilePath + ".tmp";
                using (StreamWriter writer = new StreamWriter(temp, false, new UTF8Encoding(false)))
                {
                    writer.WriteLine(Header);
                    foreach (string[] p in entries.Values) writer.WriteLine(String.Join("\t", p.Select(Escape)));
                }
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(temp, FilePath);
                dirty = false;
            }
            catch
            {
            }
        }
    }

    private static string Str(int value) { return value.ToString(CultureInfo.InvariantCulture); }
    private static string Str(double value) { return value.ToString("R", CultureInfo.InvariantCulture); }
    private static int Int(string text) { return Int32.Parse(text, CultureInfo.InvariantCulture); }
    private static double Dbl(string text) { return Double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture); }
    private static string Null(string text) { return text == "\u0000" ? null : text; }

    private static string Escape(string text)
    {
        return text.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\r", "\\r").Replace("\n", "\\n");
    }

    private static string Unescape(string text)
    {
        if (text.IndexOf('\\') < 0) return text;
        StringBuilder sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\\' && i + 1 < text.Length)
            {
                char n = text[++i];
                sb.Append(n == 't' ? '\t' : n == 'r' ? '\r' : n == 'n' ? '\n' : n);
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }
}

// Finds album artwork on public music catalogues (iTunes, then Deezer), for songs that have no cover of
// their own. Discord can only show https:// pictures. Only artist, album and title are sent; no account needed.
internal static class OnlineCovers
{
    [DataContract]
    internal sealed class SearchResult
    {
        [DataMember(Name = "results")] public List<SearchItem> Results { get; set; }
    }

    [DataContract]
    internal sealed class SearchItem
    {
        [DataMember(Name = "artistName")] public string ArtistName { get; set; }
        [DataMember(Name = "collectionName")] public string CollectionName { get; set; }
        [DataMember(Name = "trackName")] public string TrackName { get; set; }
        [DataMember(Name = "artworkUrl100")] public string ArtworkUrl100 { get; set; }
    }

    [DataContract]
    internal sealed class DeezerResult
    {
        [DataMember(Name = "data")] public List<DeezerItem> Data { get; set; }
    }

    [DataContract]
    internal sealed class DeezerItem
    {
        [DataMember(Name = "title")] public string Title { get; set; }
        [DataMember(Name = "cover_big")] public string CoverBig { get; set; }
        [DataMember(Name = "artist")] public DeezerName Artist { get; set; }
        [DataMember(Name = "album")] public DeezerItem Album { get; set; }
    }

    [DataContract]
    internal sealed class DeezerName
    {
        [DataMember(Name = "name")] public string Name { get; set; }
    }

    public static string Find(string albumArtist, string album, string artist, string title)
    {
        string url = null;
        if (!String.IsNullOrWhiteSpace(album))
        {
            url = Try(delegate { return ITunesAlbum(albumArtist, album); });
            if (url == null) url = Try(delegate { return DeezerAlbum(albumArtist, album); });
        }
        if (url == null && !String.IsNullOrWhiteSpace(title))
        {
            url = Try(delegate { return ITunesSong(artist, title, album); });
            if (url == null) url = Try(delegate { return DeezerSong(artist, title, album); });
        }
        return url;
    }

    // One catalogue being down or slow should not stop the next one from being asked.
    private static string Try(Func<string> search)
    {
        try { return search(); }
        catch { return null; }
    }

    private static string ITunesAlbum(string albumArtist, string album)
    {
        foreach (SearchItem item in ITunes(albumArtist + " " + album, "album"))
        {
            if (SameText(item.CollectionName, album) && SameArtist(albumArtist, item.ArtistName)) return ITunesArtwork(item);
        }
        return null;
    }

    private static string ITunesSong(string artist, string title, string album)
    {
        SearchItem fallback = null;
        foreach (SearchItem item in ITunes(artist + " " + title, "song"))
        {
            if (!SameText(item.TrackName, title) || !SameArtist(artist, item.ArtistName)) continue;
            if (SameText(item.CollectionName, album)) return ITunesArtwork(item);
            if (fallback == null) fallback = item;
        }
        return fallback == null ? null : ITunesArtwork(fallback);
    }

    private static string DeezerAlbum(string albumArtist, string album)
    {
        foreach (DeezerItem item in Deezer("album", albumArtist + " " + album))
        {
            if (SameText(item.Title, album) && SameArtist(albumArtist, item.Artist == null ? null : item.Artist.Name)) return Https(item.CoverBig);
        }
        return null;
    }

    private static string DeezerSong(string artist, string title, string album)
    {
        DeezerItem fallback = null;
        foreach (DeezerItem item in Deezer("track", artist + " " + title))
        {
            if (item.Album == null || !SameText(item.Title, title) || !SameArtist(artist, item.Artist == null ? null : item.Artist.Name)) continue;
            if (SameText(item.Album.Title, album)) return Https(item.Album.CoverBig);
            if (fallback == null) fallback = item;
        }
        return fallback == null ? null : Https(fallback.Album.CoverBig);
    }

    private static List<SearchItem> ITunes(string term, string entity)
    {
        SearchResult result = GetJson<SearchResult>("https://itunes.apple.com/search?media=music&limit=10&entity=" + entity + "&term=" + Uri.EscapeDataString(term.Trim()));
        return result == null || result.Results == null ? new List<SearchItem>() : result.Results.Where(item => item != null).ToList();
    }

    private static List<DeezerItem> Deezer(string kind, string query)
    {
        DeezerResult result = GetJson<DeezerResult>("https://api.deezer.com/search/" + kind + "?limit=10&q=" + Uri.EscapeDataString(query.Trim()));
        return result == null || result.Data == null ? new List<DeezerItem>() : result.Data.Where(item => item != null).ToList();
    }

    internal static T GetJson<T>(string url) where T : class
    {
        System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072;  // TLS 1.2
        System.Net.HttpWebRequest request = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
        request.Timeout = 8000;
        request.ReadWriteTimeout = 8000;
        request.UserAgent = "Graxify";
        using (System.Net.WebResponse response = request.GetResponse())
        using (Stream stream = response.GetResponseStream())
            return new DataContractJsonSerializer(typeof(T)).ReadObject(stream) as T;
    }

    private static string ITunesArtwork(SearchItem item)
    {
        string url = Https(item.ArtworkUrl100);
        return url == null ? null : url.Replace("100x100bb", "512x512bb");
    }

    private static string Https(string url)
    {
        return !String.IsNullOrEmpty(url) && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && url.Length <= 256 ? url : null;
    }

    // Compares names while ignoring case, punctuation and "(Deluxe)"-style suffixes.
    public static bool SameText(string a, string b)
    {
        string x = Normalize(a), y = Normalize(b);
        if (x.Length == 0 || y.Length == 0) return false;
        return x == y || (Math.Min(x.Length, y.Length) >= 4 && (x.StartsWith(y, StringComparison.Ordinal) || y.StartsWith(x, StringComparison.Ordinal)));
    }

    public static bool SameArtist(string wanted, string found)
    {
        string x = Normalize(System.Text.RegularExpressions.Regex.Split(wanted ?? "",
            @"\s*(?:,|&|;|/|\bfeat\.?|\bft\.?|\bwith\b|\sx\s)\s*", System.Text.RegularExpressions.RegexOptions.IgnoreCase)[0]);
        string y = Normalize(found);
        if (x.Length == 0) return true;
        return y.Length > 0 && (y.Contains(x) || x.Contains(y));
    }

    private static string Normalize(string text)
    {
        if (String.IsNullOrEmpty(text)) return "";
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\(.*?\)|\[.*?\]", " ");
        StringBuilder builder = new StringBuilder(text.Length);
        foreach (char c in text.ToLowerInvariant())
        {
            if (Char.IsLetterOrDigit(c)) builder.Append(c);
        }
        return builder.ToString();
    }
}

// Puts a song's own cover (embedded in the file, or folder.jpg / cover.jpg) online so Discord can show it,
// because Discord cannot read files on this PC. Uses freeimage.host with the public API key from its
// documentation, so no account is needed. Each cover is shrunk to 512 px, uploaded once, and its link is
// remembered in cover-links.json; identical pictures (the same album) are never uploaded twice.
internal static class CoverUploader
{
    private const string Endpoint = "https://freeimage.host/api/1/upload";
    private const string PublicKey = "6d207e02198a847aa98d0a2a901485a5";

    [DataContract]
    internal sealed class CoverLink
    {
        [DataMember(Name = "hash")] public string Hash { get; set; }
        [DataMember(Name = "url")] public string Url { get; set; }
        [DataMember(Name = "uploaded")] public DateTime Uploaded { get; set; }
    }

    [DataContract]
    internal sealed class UploadReply
    {
        [DataMember(Name = "status_code")] public int StatusCode { get; set; }
        [DataMember(Name = "image")] public UploadImage Image { get; set; }
    }

    [DataContract]
    internal sealed class UploadImage
    {
        [DataMember(Name = "url")] public string Url { get; set; }
    }

    private static readonly object gate = new object();
    private static Dictionary<string, CoverLink> links;
    private static DateTime pausedUntil = DateTime.MinValue;

    public static string CacheFile { get; set; }

    // Returns an https link to this picture, uploading it the first time. Null when it cannot be put online.
    public static string GetLink(byte[] cover)
    {
        if (cover == null || cover.Length == 0) return null;
        string hash = HashOf(cover);
        CoverLink known;
        lock (gate)
        {
            LoadLinks();
            links.TryGetValue(hash, out known);
            // Links are re-checked after 30 days; uploading the same picture again returns the same link.
            if (known != null && DateTime.UtcNow - known.Uploaded < TimeSpan.FromDays(30)) return known.Url;
            if (DateTime.UtcNow < pausedUntil) return known == null ? null : known.Url;
        }
        byte[] jpeg = MakeJpeg(cover, 512);
        if (jpeg == null) return known == null ? null : known.Url;
        string url;
        try
        {
            url = Upload(jpeg);
        }
        catch
        {
            lock (gate) pausedUntil = DateTime.UtcNow.AddMinutes(15);
            return known == null ? null : known.Url;
        }
        lock (gate)
        {
            links[hash] = new CoverLink { Hash = hash, Url = url, Uploaded = DateTime.UtcNow };
            SaveLinks();
        }
        return url;
    }

    // Shrinks the picture to at most maxSize pixels on its longest side and saves it as a JPEG.
    public static byte[] MakeJpeg(byte[] data, int maxSize)
    {
        try
        {
            BitmapDecoder probe = BitmapDecoder.Create(new MemoryStream(data), BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            int width = probe.Frames[0].PixelWidth, height = probe.Frames[0].PixelHeight;
            BitmapImage image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (Math.Max(width, height) > maxSize)
            {
                if (width >= height) image.DecodePixelWidth = maxSize;
                else image.DecodePixelHeight = maxSize;
            }
            image.StreamSource = new MemoryStream(data);
            image.EndInit();
            image.Freeze();
            JpegBitmapEncoder encoder = new JpegBitmapEncoder { QualityLevel = 90 };
            encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0)));
            using (MemoryStream output = new MemoryStream())
            {
                encoder.Save(output);
                return output.ToArray();
            }
        }
        catch
        {
            return null;
        }
    }

    private static string Upload(byte[] jpeg)
    {
        System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072;  // TLS 1.2
        string boundary = "----Graxify" + Guid.NewGuid().ToString("N");
        System.Net.HttpWebRequest request = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(Endpoint);
        request.Method = "POST";
        request.ContentType = "multipart/form-data; boundary=" + boundary;
        request.UserAgent = "Graxify";
        request.Timeout = 30000;
        request.ReadWriteTimeout = 30000;
        using (MemoryStream body = new MemoryStream())
        {
            WriteText(body, boundary, "key", PublicKey);
            WriteText(body, boundary, "action", "upload");
            WriteText(body, boundary, "format", "json");
            WriteAscii(body, "--" + boundary + "\r\nContent-Disposition: form-data; name=\"source\"; filename=\"cover.jpg\"\r\nContent-Type: image/jpeg\r\n\r\n");
            body.Write(jpeg, 0, jpeg.Length);
            WriteAscii(body, "\r\n--" + boundary + "--\r\n");
            request.ContentLength = body.Length;
            using (Stream upload = request.GetRequestStream()) body.WriteTo(upload);
        }
        using (System.Net.WebResponse response = request.GetResponse())
        using (Stream stream = response.GetResponseStream())
        {
            UploadReply reply = new DataContractJsonSerializer(typeof(UploadReply)).ReadObject(stream) as UploadReply;
            string url = reply == null || reply.Image == null ? null : reply.Image.Url;
            if (reply == null || reply.StatusCode != 200 || url == null || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.Length > 256)
                throw new InvalidDataException("Unexpected upload reply.");
            return url;
        }
    }

    private static void WriteText(Stream body, string boundary, string name, string value)
    {
        WriteAscii(body, "--" + boundary + "\r\nContent-Disposition: form-data; name=\"" + name + "\"\r\n\r\n" + value + "\r\n");
    }

    private static void WriteAscii(Stream body, string text)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(text);
        body.Write(bytes, 0, bytes.Length);
    }

    private static string HashOf(byte[] data)
    {
        using (System.Security.Cryptography.SHA1 sha = System.Security.Cryptography.SHA1.Create())
            return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
    }

    private static void LoadLinks()
    {
        if (links != null) return;
        links = new Dictionary<string, CoverLink>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (CacheFile == null || !File.Exists(CacheFile)) return;
            using (FileStream stream = File.OpenRead(CacheFile))
            {
                List<CoverLink> saved = new DataContractJsonSerializer(typeof(List<CoverLink>)).ReadObject(stream) as List<CoverLink>;
                if (saved == null) return;
                foreach (CoverLink link in saved)
                {
                    if (link != null && !String.IsNullOrEmpty(link.Hash) && link.Url != null && link.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        links[link.Hash] = link;
                }
            }
        }
        catch
        {
        }
    }

    private static void SaveLinks()
    {
        if (CacheFile == null) return;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(CacheFile));
            string temporary = CacheFile + ".tmp";
            using (FileStream stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                new DataContractJsonSerializer(typeof(List<CoverLink>)).WriteObject(stream, links.Values.ToList());
            if (File.Exists(CacheFile)) File.Replace(temporary, CacheFile, null);
            else File.Move(temporary, CacheFile);
        }
        catch
        {
        }
    }
}

// ───────────────────────────── Dark theme for scrollbars, sliders, menus and tooltips ─────────────────────────────

internal static class Theme
{
    public const string Xaml = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                    xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style x:Key='PlainRepeat' TargetType='RepeatButton'>
    <Setter Property='Focusable' Value='False'/>
    <Setter Property='IsTabStop' Value='False'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='RepeatButton'>
          <Border Background='{TemplateBinding Background}' CornerRadius='2'/>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key='ScrollThumb' TargetType='Thumb'>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Thumb'>
          <Border x:Name='Bar' Background='#3C3948' CornerRadius='4' Margin='2'/>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Bar' Property='Background' Value='#5F5D67'/></Trigger>
            <Trigger Property='IsDragging' Value='True'><Setter TargetName='Bar' Property='Background' Value='#AFA2EC'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType='ScrollBar'>
    <Setter Property='Width' Value='10'/>
    <Setter Property='MinWidth' Value='10'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ScrollBar'>
          <Grid Background='Transparent'>
            <Track x:Name='PART_Track' IsDirectionReversed='True'>
              <Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageUpCommand' Style='{StaticResource PlainRepeat}' Background='Transparent'/></Track.DecreaseRepeatButton>
              <Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.PageDownCommand' Style='{StaticResource PlainRepeat}' Background='Transparent'/></Track.IncreaseRepeatButton>
              <Track.Thumb><Thumb Style='{StaticResource ScrollThumb}'/></Track.Thumb>
            </Track>
          </Grid>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
    <Style.Triggers>
      <Trigger Property='Orientation' Value='Horizontal'>
        <Setter Property='Width' Value='Auto'/>
        <Setter Property='MinWidth' Value='0'/>
        <Setter Property='Height' Value='10'/>
        <Setter Property='MinHeight' Value='10'/>
        <Setter Property='Template'>
          <Setter.Value>
            <ControlTemplate TargetType='ScrollBar'>
              <Grid Background='Transparent'>
                <Track x:Name='PART_Track'>
                  <Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageLeftCommand' Style='{StaticResource PlainRepeat}' Background='Transparent'/></Track.DecreaseRepeatButton>
                  <Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.PageRightCommand' Style='{StaticResource PlainRepeat}' Background='Transparent'/></Track.IncreaseRepeatButton>
                  <Track.Thumb><Thumb Style='{StaticResource ScrollThumb}'/></Track.Thumb>
                </Track>
              </Grid>
            </ControlTemplate>
          </Setter.Value>
        </Setter>
      </Trigger>
    </Style.Triggers>
  </Style>

  <Style TargetType='Slider'>
    <Setter Property='Focusable' Value='False'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Slider'>
          <Grid Background='Transparent' MinHeight='18'>
            <Border Height='4' CornerRadius='2' Background='#35323F' VerticalAlignment='Center'/>
            <Track x:Name='PART_Track' VerticalAlignment='Center'>
              <Track.DecreaseRepeatButton><RepeatButton Command='Slider.DecreaseLarge' Style='{StaticResource PlainRepeat}' Background='#AFA2EC' Height='4'/></Track.DecreaseRepeatButton>
              <Track.IncreaseRepeatButton><RepeatButton Command='Slider.IncreaseLarge' Style='{StaticResource PlainRepeat}' Background='Transparent' Height='18'/></Track.IncreaseRepeatButton>
              <Track.Thumb>
                <Thumb Width='14' Height='14'>
                  <Thumb.Template>
                    <ControlTemplate TargetType='Thumb'>
                      <Ellipse x:Name='Dot' Fill='#F2F2F4'/>
                      <ControlTemplate.Triggers>
                        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Dot' Property='Fill' Value='#AFA2EC'/></Trigger>
                      </ControlTemplate.Triggers>
                    </ControlTemplate>
                  </Thumb.Template>
                </Thumb>
              </Track.Thumb>
            </Track>
          </Grid>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key='EqSlider' TargetType='Slider'>
    <Setter Property='Focusable' Value='False'/>
    <Setter Property='Orientation' Value='Vertical'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Slider'>
          <Grid Background='Transparent' Width='26'>
            <Border Width='4' CornerRadius='2' Background='#35323F' HorizontalAlignment='Center' Margin='0,6'/>
            <Border Width='12' Height='1' Background='#5F5D67' HorizontalAlignment='Center' VerticalAlignment='Center'/>
            <Track x:Name='PART_Track' Orientation='Vertical'>
              <Track.DecreaseRepeatButton><RepeatButton Command='Slider.DecreaseLarge' Style='{StaticResource PlainRepeat}' Background='Transparent'/></Track.DecreaseRepeatButton>
              <Track.IncreaseRepeatButton><RepeatButton Command='Slider.IncreaseLarge' Style='{StaticResource PlainRepeat}' Background='Transparent'/></Track.IncreaseRepeatButton>
              <Track.Thumb>
                <Thumb Width='24' Height='12'>
                  <Thumb.Template>
                    <ControlTemplate TargetType='Thumb'>
                      <Border x:Name='Knob' Background='#F2F2F4' CornerRadius='6'/>
                      <ControlTemplate.Triggers>
                        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Knob' Property='Background' Value='#AFA2EC'/></Trigger>
                        <Trigger Property='IsDragging' Value='True'><Setter TargetName='Knob' Property='Background' Value='#AFA2EC'/></Trigger>
                      </ControlTemplate.Triggers>
                    </ControlTemplate>
                  </Thumb.Template>
                </Thumb>
              </Track.Thumb>
            </Track>
          </Grid>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType='ContextMenu'>
    <Setter Property='Foreground' Value='#E9E9EC'/>
    <Setter Property='FontFamily' Value='Segoe UI'/>
    <Setter Property='FontSize' Value='12.5'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ContextMenu'>
          <Border Background='#211F29' BorderBrush='#363440' BorderThickness='1' CornerRadius='6' Padding='4' MinWidth='190'>
            <ItemsPresenter/>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType='MenuItem'>
    <Setter Property='Foreground' Value='#E9E9EC'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='MenuItem'>
          <Grid>
            <Border x:Name='Row' Background='Transparent' CornerRadius='4' Padding='12,7,12,7'>
              <DockPanel>
                <TextBlock x:Name='Arrow' DockPanel.Dock='Right' Text='&#x203A;' FontSize='15' Margin='14,-4,0,-3' Foreground='#9E9CA6' Visibility='Collapsed'/>
                <ContentPresenter ContentSource='Header' RecognizesAccessKey='True' Margin='0,0,16,0'/>
              </DockPanel>
            </Border>
            <Popup x:Name='PART_Popup' Placement='Right' HorizontalOffset='6' VerticalOffset='-5' AllowsTransparency='True' Focusable='False'
                   IsOpen='{Binding IsSubmenuOpen, RelativeSource={RelativeSource TemplatedParent}}'>
              <Border Background='#211F29' BorderBrush='#363440' BorderThickness='1' CornerRadius='6' Padding='4' MinWidth='180'>
                <StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Cycle'/>
              </Border>
            </Popup>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property='HasItems' Value='True'><Setter TargetName='Arrow' Property='Visibility' Value='Visible'/></Trigger>
            <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='Row' Property='Background' Value='#312B47'/></Trigger>
            <Trigger Property='IsEnabled' Value='False'><Setter Property='Foreground' Value='#63616C'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key='{x:Static MenuItem.SeparatorStyleKey}' TargetType='Separator'>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Separator'>
          <Border Height='1' Background='#363440' Margin='8,4'/>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType='ToolTip'>
    <Setter Property='Foreground' Value='#DEDDE3'/>
    <Setter Property='FontFamily' Value='Segoe UI'/>
    <Setter Property='FontSize' Value='11.5'/>
    <Setter Property='MaxWidth' Value='340'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ToolTip'>
          <Border Background='#211F29' BorderBrush='#363440' BorderThickness='1' CornerRadius='5' Padding='9,6'>
            <ContentPresenter>
              <ContentPresenter.Resources>
                <Style TargetType='TextBlock'><Setter Property='TextWrapping' Value='Wrap'/></Style>
              </ContentPresenter.Resources>
            </ContentPresenter>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style x:Key='BareItem' TargetType='ListBoxItem'>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ListBoxItem'><ContentPresenter/></ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <DataTemplate x:Key='AlbumTile'>
    <Border x:Name='Root' Width='{DynamicResource TileSize}' Margin='0,0,16,22' Background='Transparent' Cursor='Hand' ToolTip='{Binding Tooltip}'>
      <StackPanel>
        <Grid Height='{DynamicResource TileSize}'>
          <Border CornerRadius='6' Background='#211F29'>
            <TextBlock Text='&#x266B;' FontSize='38' Foreground='#403D4C' HorizontalAlignment='Center' VerticalAlignment='Center'/>
          </Border>
          <Border CornerRadius='6'>
            <Border.Background><ImageBrush ImageSource='{Binding Cover}' Stretch='UniformToFill'/></Border.Background>
          </Border>
          <Border CornerRadius='6' BorderBrush='#AFA2EC' BorderThickness='3' Visibility='{Binding NowPlayingVisibility}'/>
          <Border CornerRadius='4' Background='#D0121016' Padding='6,1,6,2' Margin='7' HorizontalAlignment='Left' VerticalAlignment='Top' Visibility='{Binding YearVisibility}'>
            <TextBlock Text='{Binding YearText}' Foreground='#F2F2F4' FontSize='11' FontWeight='SemiBold'/>
          </Border>
          <Border CornerRadius='4' Background='#AFA2EC' Padding='6,2,6,2' Margin='7' HorizontalAlignment='Right' VerticalAlignment='Top' Visibility='{Binding SingleVisibility}'>
            <TextBlock Text='SINGLE' Foreground='#1B1730' FontSize='9' FontWeight='Bold'/>
          </Border>
          <Button x:Name='PlayOverlay' Width='44' Height='44' Margin='8' HorizontalAlignment='Right' VerticalAlignment='Bottom' Visibility='Hidden' Cursor='Hand' ToolTip='{Binding PlayTip}' AutomationProperties.Name='{Binding PlayTip}' Focusable='False'>
            <Button.Template>
              <ControlTemplate TargetType='Button'>
                <Border x:Name='Disc' Background='#AFA2EC' CornerRadius='22'>
                  <Border.Effect><DropShadowEffect BlurRadius='12' ShadowDepth='2' Opacity='0.55'/></Border.Effect>
                  <TextBlock Text='&#x25B6;' FontSize='16' Foreground='#1B1730' HorizontalAlignment='Center' VerticalAlignment='Center' Margin='3,0,0,1'/>
                </Border>
                <ControlTemplate.Triggers>
                  <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Disc' Property='Background' Value='#C2B7F2'/></Trigger>
                </ControlTemplate.Triggers>
              </ControlTemplate>
            </Button.Template>
          </Button>
        </Grid>
        <TextBlock Text='{Binding Artist}' FontSize='13' FontWeight='SemiBold' Foreground='#EFEEF1' TextWrapping='Wrap' TextTrimming='CharacterEllipsis' MaxHeight='36' Margin='1,8,0,0'/>
        <TextBlock Text='{Binding Title}' FontSize='12' Foreground='#9E9CA6' TextWrapping='Wrap' TextTrimming='CharacterEllipsis' MaxHeight='34' Margin='1,2,0,0'/>
      </StackPanel>
    </Border>
    <DataTemplate.Triggers>
      <Trigger SourceName='Root' Property='IsMouseOver' Value='True'>
        <Setter TargetName='PlayOverlay' Property='Visibility' Value='Visible'/>
      </Trigger>
    </DataTemplate.Triggers>
  </DataTemplate>

  <DataTemplate x:Key='ArtistRow'>
    <Grid Height='48'>
      <Grid.ColumnDefinitions>
        <ColumnDefinition Width='40'/>
        <ColumnDefinition Width='*'/>
      </Grid.ColumnDefinitions>
      <Ellipse Width='38' Height='38' Fill='#2B2837'/>
      <TextBlock Text='{Binding Initial}' FontSize='15' FontWeight='SemiBold' Foreground='#9E9CA6' HorizontalAlignment='Center' VerticalAlignment='Center'/>
      <Ellipse Width='38' Height='38'>
        <Ellipse.Fill><ImageBrush ImageSource='{Binding Avatar}' Stretch='UniformToFill'/></Ellipse.Fill>
      </Ellipse>
      <StackPanel Grid.Column='1' VerticalAlignment='Center' Margin='10,0,2,0'>
        <TextBlock Text='{Binding Name}' FontSize='13' TextTrimming='CharacterEllipsis' ToolTip='{Binding Name}'/>
        <TextBlock Text='{Binding Detail}' FontSize='10.5' Foreground='#827F8B' TextTrimming='CharacterEllipsis' Margin='0,2,0,0'/>
      </StackPanel>
    </Grid>
  </DataTemplate>
</ResourceDictionary>";
}

// ───────────────────────────── Application entry ─────────────────────────────

internal static class GraxifyApp
{
    [STAThread]
    private static void Main()
    {
        AppDomain.CurrentDomain.AssemblyResolve += ResolveEmbeddedAssembly;
        Run();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run()
    {
        if (!SingleInstance.Claim()) return;
        Application app = new Application();
        app.ShutdownMode = ShutdownMode.OnMainWindowClose;
        app.Resources = (ResourceDictionary)XamlReader.Parse(Theme.Xaml);
        PlayerWindow window = new PlayerWindow();
        SingleInstance.ListenForShow(window.Dispatcher, window.BringBack);
        app.Run(window);
    }

    private static Assembly ResolveEmbeddedAssembly(object sender, ResolveEventArgs args)
    {
        if (new AssemblyName(args.Name).Name != "NAudio") return null;
        using (Stream stream = typeof(GraxifyApp).Assembly.GetManifestResourceStream("NAudio.dll"))
        {
            if (stream == null) return null;
            byte[] data = new byte[stream.Length];
            int total = 0;
            while (total < data.Length)
            {
                int read = stream.Read(data, total, data.Length - total);
                if (read <= 0) break;
                total += read;
            }
            return Assembly.Load(data);
        }
    }
}

// ───────────────────────────── Main window ─────────────────────────────

internal sealed partial class PlayerWindow : Window
{
    private static readonly string[] AudioExtensions = { ".flac", ".mp3", ".wav", ".m4a", ".aac", ".ogg", ".wma" };
    private static readonly Brush PanelBrush = MakeBrush("#1A1820");
    private static readonly Brush AccentBrush = MakeBrush("#AFA2EC");
    private static readonly Dictionary<string, Dictionary<string, string>> Texts = CreateTexts();

    private readonly string dataDirectory = AppInfo.DataDirectory;
    private readonly string dataFile;
    private readonly List<Track> allTracks = new List<Track>();
    private ObservableCollection<Track> visibleTracks = new ObservableCollection<Track>();
    private readonly HashSet<string> knownPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> knownFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> libraryFolders = new List<string>();
    private readonly HashSet<string> favorites = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer timer = new DispatcherTimer();
    private readonly List<Track> queue = new List<Track>();
    private readonly List<Track> history = new List<Track>();
    private readonly HashSet<Track> shufflePlayed = new HashSet<Track>();
    private readonly Dictionary<string, BitmapSource> coverCache = new Dictionary<string, BitmapSource>();
    private readonly Random random = new Random();
    private readonly AudioEngine engine;
    private readonly Dictionary<string, AlbumItem> albumItems = new Dictionary<string, AlbumItem>(StringComparer.CurrentCultureIgnoreCase);
    private readonly Dictionary<string, ImageSource> thumbCache = new Dictionary<string, ImageSource>(StringComparer.CurrentCultureIgnoreCase);
    private readonly HashSet<string> thumbRequested = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
    private readonly Queue<KeyValuePair<string, Track>> thumbQueue = new Queue<KeyValuePair<string, Track>>();
    private bool thumbWorkerRunning;
    private List<Track> currentBase = new List<Track>();
    private List<Track> currentByArtist = new List<Track>();
    private List<AlbumItem> shownAlbums = new List<AlbumItem>();
    private List<ArtistItem> artistItems = new List<ArtistItem>();
    private AlbumItem contextAlbum;
    private string viewMode = "albums";

    // Discord Rich Presence
    // Graxify's own Discord application ("Listening to Graxify"). Works for every Discord account; a different ID
    // can still be set from the Discord menu.
    private const string DefaultDiscordAppId = "1583096438135717981";
    private static readonly DateTime UnixEpoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private DiscordPresence discord;
    private bool discordEnabled;
    private string discordAppId = "";
    private bool discordCovers = true;
    private bool discordButtons = true;
    private int discordJamInvite = 2;
    private string discordJamKey = "";
    private readonly Dictionary<string, string> onlineCovers = new Dictionary<string, string>(StringComparer.CurrentCultureIgnoreCase);
    private readonly HashSet<string> onlineCoverPending = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
    private readonly Dictionary<string, DateTime> onlineCoverChecked = new Dictionary<string, DateTime>(StringComparer.CurrentCultureIgnoreCase);
    private bool discordDialogOpen;
    private Track discordTrack;
    private bool discordPlaying;
    private long discordStart;
    private string discordCover;
    private string discordLanguage;
    private bool discordForce;
    private Track discordWaitTrack;
    private DateTime discordWaitSince;

    // Playlists
    private const string TrackDragFormat = "GraxifyTracks";
    private readonly Dictionary<string, Track> trackByPath = new Dictionary<string, Track>(StringComparer.OrdinalIgnoreCase);
    private readonly List<PlaylistData> playlists = new List<PlaylistData>();
    private PlaylistData currentPlaylist;
    private List<SortDescription> librarySorts;
    private Dictionary<DataGridColumn, ListSortDirection?> libraryColumnSorts;
    private Point dragOrigin;
    private bool trackDragPending;
    private Track pendingSingleSelect;
    private AlbumItem albumDragCandidate;
    private bool albumDragged;
    private DependencyObject dragSourceElement;
    private TextBlock playlistHeading;
    private Button newPlaylistButton;
    private StackPanel playlistPanel;
    private ColumnDefinition artistColumn;
    private ColumnDefinition artistGapColumn;
    private Border artistPanel;
    private Grid libraryContent;
    private Border viewSwitch;
    private WrapPanel playlistActions;
    private StackPanel offlineActions;
    private Button playlistDownloadButton;
    private Button offlineRemoveAllButton;
    private Button playlistPlayButton;
    private Button playlistShuffleButton;
    private Button playlistRenameButton;
    private Button playlistExportButton;
    private Button playlistDeleteButton;
    private MenuItem menuAddToPlaylist;
    private MenuItem menuRemoveFromPlaylist;
    private MenuItem albumMenuAddToPlaylist;
    private Canvas dropLayer;
    private Border dropLine;

    // Equalizer
    private static readonly string[] EqPresetKeys =
        { "flat", "bassBoost", "bassCut", "trebleBoost", "trebleCut", "rock", "pop", "jazz", "classical", "electronic", "hiphop", "vocal", "acoustic", "loudness" };
    private static readonly Dictionary<string, double[]> EqPresets = new Dictionary<string, double[]>
    {
        { "flat",        new double[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 } },
        { "bassBoost",   new double[] { 6, 5, 4, 2, 0.5, 0, 0, 0, 0, 0 } },
        { "bassCut",     new double[] { -6, -5, -4, -2, -0.5, 0, 0, 0, 0, 0 } },
        { "trebleBoost", new double[] { 0, 0, 0, 0, 0, 0.5, 2, 4, 5, 6 } },
        { "trebleCut",   new double[] { 0, 0, 0, 0, 0, -0.5, -2, -4, -5, -6 } },
        { "rock",        new double[] { 5, 4, 3, 1, -1, -1, 1, 3, 4, 5 } },
        { "pop",         new double[] { -1, 1, 3, 4, 3, 0, -1, -1, 1, 2 } },
        { "jazz",        new double[] { 3, 2, 1, 2, -1, -1, 0, 1, 2, 3 } },
        { "classical",   new double[] { 4, 3, 2, 1, -1, -1, 0, 2, 3, 4 } },
        { "electronic",  new double[] { 5, 4, 2, 0, -1, 1, 0, 1, 3, 4 } },
        { "hiphop",      new double[] { 5, 4, 2, 3, -1, -1, 1, -1, 2, 3 } },
        { "vocal",       new double[] { -2, -3, -2, 1, 3, 4, 4, 2, 0, -1 } },
        { "acoustic",    new double[] { 4, 3, 2, 1, 2, 2, 3, 3, 2, 1 } },
        { "loudness",    new double[] { 6, 4, 1, 0, -1, 0, -1, 1, 4, 5 } }
    };
    private static readonly string[] EqBandLabels = { "31", "62", "125", "250", "500", "1k", "2k", "4k", "8k", "16k" };
    private readonly double[] eqGains = new double[10];
    private bool eqEnabled;
    private double eqPreamp;
    private string eqPreset = "flat";
    private bool updatingEq;
    private readonly DispatcherTimer saveTimer = new DispatcherTimer();
    private Button eqButton;
    private Border eqPanel;
    private TextBlock eqHeading;
    private TextBlock eqHint;
    private Button eqToggleButton;
    private Button eqPresetButton;
    private Button eqResetButton;
    private Button eqCloseButton;
    private Grid eqBands;
    private Slider eqPreampSlider;
    private TextBlock eqPreampValue;
    private TextBlock eqPreampLabel;
    private readonly Slider[] eqSliders = new Slider[10];
    private readonly TextBlock[] eqValueTexts = new TextBlock[10];

    // In-window dialog (playlist names, delete confirmation)
    private Grid dialogLayer;
    private TextBlock dialogTitle;
    private TextBlock dialogMessage;
    private TextBox dialogInput;
    private Button dialogCancelButton;
    private Button dialogConfirmButton;
    private Action<string> dialogAction;
    private Func<string, bool> dialogValidator;

    private List<Track> playbackList = new List<Track>();
    private PlayerState savedState;
    private string language = "id";
    private string libraryMode = "Home";
    private Border nowBadgeHost;
    private Button shareButton;
    private string statusKey = "ready";
    private string statusDetail = "";
    private string selectedArtist;
    private string selectedAlbum;
    private string replayGainMode = "track";
    private bool exclusiveOutput;
    private bool gapless = true;
    private bool updatingBrowser;
    private Track currentTrack;
    private Track plannedNext;
    private Track coverTrack;
    private bool isSeeking;
    private bool shuffle;
    private int repeatMode;
    private int failureStreak;
    private int activeScans;

    private DataGrid trackGrid;
    private ICollectionView trackView;
    private ListBox artistList;
    private ListBox albumGrid;
    private Grid albumHeader;
    private Border albumHeaderCover;
    private TextBlock albumHeaderKind;
    private TextBlock albumHeaderTitle;
    private TextBlock albumHeaderArtist;
    private TextBlock albumHeaderDetail;
    private Button albumPlayButton;
    private Button albumShuffleButton;
    private Button albumBackButton;
    private Button albumViewButton;
    private Button trackViewButton;
    private MenuItem albumMenuOpen;
    private MenuItem albumMenuPlay;
    private MenuItem albumMenuPlayNext;
    private MenuItem albumMenuQueue;
    private Slider seekSlider;
    private Slider volumeSlider;
    private TextBox searchBox;
    private TextBlock searchHint;
    private TextBlock pageTitle;
    private TextBlock eyebrow;
    private TextBlock librarySummary;
    private TextBlock trackCount;
    private TextBlock statusText;
    private TextBlock emptyTitle;
    private TextBlock emptyHint;
    private TextBlock nowTitle;
    private TextBlock nowArtist;
    private TextBlock nowAlbum;
    private TextBlock techText;
    private TextBlock outputText;
    private TextBlock gainText;
    private TextBlock miniTitle;
    private TextBlock miniArtist;
    private TextBlock nextTitle;
    private TextBlock nextArtist;
    private TextBlock elapsedText;
    private TextBlock durationText;
    private TextBlock volumeText;
    private TextBlock sidebarHeading;
    private TextBlock queueHeading;
    private TextBlock queueText;
    private TextBlock audioHeading;
    private TextBlock tracksHeading;
    private TextBlock nowPlayingHeading;
    private TextBlock albumArtLabel;
    private TextBlock upNextHeading;
    private TextBlock volumeLabel;
    private TextBlock brandSubtitle;
    private TextBlock artistHeading;
    private Image coverImage;
    private Image miniCover;
    private Grid coverPlaceholder;
    private TextBlock miniPlaceholder;
    private Button libraryButton;
    private Button favoritesButton;
    private Button folderButton;
    private Button settingsButton;
    private Button favoriteButton;
    private Button playButton;
    private Button shuffleButton;
    private Button previousButton;
    private Button nextButton;
    private Button repeatButton;
    private Button outputButton;
    private Button gainButton;
    private Button gaplessButton;
    private Button discordButton;
    private Button clearQueueButton;
    private Border emptyState;
    private MenuItem menuPlay;
    private MenuItem menuPlayNext;
    private MenuItem menuQueue;
    private MenuItem menuFavorite;
    private MenuItem menuSongRadio;
    private MenuItem menuAddToJam;
    private MenuItem menuOpenFolder;

    public PlayerWindow()
    {
        dataFile = System.IO.Path.Combine(dataDirectory, "library.json");
        CoverUploader.CacheFile = System.IO.Path.Combine(dataDirectory, "cover-links.json");
        try { OfflineStore.Init(dataDirectory); }
        catch { }
        MigrateOldSettings();
        savedState = LoadState();
        language = savedState.Language == "en" ? "en" : "id";
        foreach (string folder in savedState.Folders)
        {
            if (!String.IsNullOrWhiteSpace(folder) && knownFolders.Add(folder)) libraryFolders.Add(folder);
        }
        foreach (string favorite in savedState.Favorites)
        {
            if (!String.IsNullOrWhiteSpace(favorite)) favorites.Add(favorite);
        }
        exclusiveOutput = savedState.OutputMode == "exclusive";
        replayGainMode = savedState.ReplayGain == "off" || savedState.ReplayGain == "album" ? savedState.ReplayGain : "track";
        gapless = savedState.Gapless ?? true;
        viewMode = savedState.View == "tracks" ? "tracks" : "albums";
        playlists.AddRange(savedState.Playlists);
        eqEnabled = savedState.EqEnabled ?? false;
        eqPreamp = ClampDb(savedState.EqPreamp ?? 0);
        if (savedState.EqGains != null && savedState.EqGains.Count == eqGains.Length)
        {
            for (int i = 0; i < eqGains.Length; i++) eqGains[i] = ClampDb(savedState.EqGains[i]);
        }
        eqPreset = savedState.EqPreset != null && (savedState.EqPreset == "custom" || EqPresets.ContainsKey(savedState.EqPreset)) ? savedState.EqPreset : "flat";
        discordEnabled = savedState.DiscordEnabled ?? true;
        discordAppId = (savedState.DiscordAppId ?? "").Trim();
        if (!DiscordPresence.IsValidClientId(discordAppId)) discordAppId = DefaultDiscordAppId;
        discordCovers = savedState.DiscordCovers ?? true;
        discordButtons = savedState.DiscordButtons ?? true;
        discordJamInvite = Math.Max(0, Math.Min(2, savedState.DiscordJamInvite ?? 2));

        engine = new AudioEngine(Dispatcher);
        engine.Exclusive = exclusiveOutput;
        engine.ReplayGainMode = replayGainMode;
        engine.Gapless = gapless;
        engine.Volume = (float)(savedState.Volume ?? 0.75);
        engine.Equalizer.Update(eqEnabled, eqPreamp, eqGains);
        LoadOnlineState();
        saveTimer.Interval = TimeSpan.FromMilliseconds(700);
        saveTimer.Tick += delegate
        {
            saveTimer.Stop();
            SaveState();
        };
        engine.TrackStarted += HandleTrackStarted;
        engine.Ended += HandlePlaybackEnded;
        engine.Failed += HandlePlaybackFailed;

        Title = "Graxify";
        Rect workArea = SystemParameters.WorkArea;
        Width = Math.Min(1440, workArea.Width - 40);
        Height = Math.Min(880, workArea.Height - 30);
        MinWidth = Math.Min(980, workArea.Width);
        MinHeight = Math.Min(600, workArea.Height);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (workArea.Width < 1400 || workArea.Height < 820) WindowState = WindowState.Maximized;
        Background = MakeBrush("#121016");
        Foreground = MakeBrush("#E9E9EC");
        FontFamily = new FontFamily("Segoe UI");
        AllowDrop = true;

        BuildInterface();
        volumeSlider.Value = engine.Volume;
        ApplyLanguage();
        RefreshTracks();

        timer.Interval = TimeSpan.FromMilliseconds(250);
        timer.Tick += UpdatePlaybackProgress;
        Loaded += delegate
        {
            PresentationSource screen = PresentationSource.FromVisual(this);
            if (screen != null && screen.CompositionTarget != null) screenScale = (float)screen.CompositionTarget.TransformToDevice.M11;
            timer.Start();
            foreach (string folder in libraryFolders.ToArray()) ScanFolder(folder);
            StartServer();
            discord = new DiscordPresence();
            discord.StatusChanged += delegate
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    UpdateDiscordButton();
                    RefreshSettings();
                }));
            };
            discord.JoinRequested += delegate(string code)
            {
                Dispatcher.BeginInvoke(new Action(delegate { JoinJamFromDiscord(code); }));
            };
            discord.Configure(discordEnabled, discordAppId);
            RegisterDiscordLaunch();
            UpdateDiscordButton();
        };
        SetUpTray();
        Closing += delegate(object sender, System.ComponentModel.CancelEventArgs closing)
        {
            if (HideInsteadOfClosing(closing)) return;
            DisposeTray();
            FlushListening();
            saveTimer.Stop();
            if (jam != null) jam.Close();
            SaveState();
            engine.Dispose();
            if (discord != null) discord.Dispose();
        };
        Activated += delegate { FillCopiedDiscordId(); };
        Drop += HandleDrop;
        DragOver += HandleDragOver;
        PreviewKeyDown += HandleKeyDown;
    }

    // ───── Small UI helpers ─────

    // Picks the smallest frame of the built-in icon that is at least wantedPixels wide (or the largest one).
    private static ImageSource LoadAppLogo(int wantedPixels)
    {
        try
        {
            using (Stream stream = typeof(GraxifyApp).Assembly.GetManifestResourceStream("AppIcon.ico"))
            {
                if (stream == null) return null;
                BitmapDecoder decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                BitmapFrame best = null;
                foreach (BitmapFrame frame in decoder.Frames)
                {
                    if (best == null) { best = frame; continue; }
                    bool fits = frame.PixelWidth >= wantedPixels;
                    bool bestFits = best.PixelWidth >= wantedPixels;
                    if (fits ? (!bestFits || frame.PixelWidth < best.PixelWidth) : (!bestFits && frame.PixelWidth > best.PixelWidth))
                        best = frame;
                }
                if (best != null && best.CanFreeze) best.Freeze();
                return best;
            }
        }
        catch
        {
            return null;
        }
    }

    private static Brush MakeBrush(string color)
    {
        Brush brush = (Brush)new BrushConverter().ConvertFromString(color);
        brush.Freeze();
        return brush;
    }

    private static TextBlock MakeText(string text, double size, string color, FontWeight? weight)
    {
        TextBlock block = new TextBlock();
        block.Text = text;
        block.FontSize = size;
        block.Foreground = MakeBrush(color);
        if (weight.HasValue) block.FontWeight = weight.Value;
        return block;
    }

    private Button MakeButton(string content, string background, string foreground, Thickness padding)
    {
        Button button = new Button();
        button.Content = content;
        button.Background = MakeBrush(background);
        button.Foreground = MakeBrush(foreground);
        button.BorderThickness = new Thickness(0);
        button.Padding = padding;
        button.Cursor = Cursors.Hand;
        button.FocusVisualStyle = null;
        button.Margin = new Thickness(0, 0, 0, 5);
        button.Template = MakeFlatTemplate(typeof(Button), "#2A2835");
        return button;
    }

    // A flat template so Windows' default blue highlight does not appear.
    private static ControlTemplate MakeFlatTemplate(Type type, string hoverColor)
    {
        return MakeFlatTemplate(type, hoverColor, 6);
    }

    private static ControlTemplate MakeFlatTemplate(Type type, string hoverColor, double radius)
    {
        FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
        border.Name = "Chrome";
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        FrameworkElementFactory presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        ControlTemplate template = new ControlTemplate(type);
        template.VisualTree = border;
        if (hoverColor != null)
        {
            Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.85));
            template.Triggers.Add(hover);
        }
        return template;
    }

    private static ControlTemplate MakeCellTemplate(Type type, Thickness padding)
    {
        FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.PaddingProperty, padding);
        FrameworkElementFactory presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        ControlTemplate template = new ControlTemplate(type);
        template.VisualTree = border;
        return template;
    }

    private ListBox MakeBrowserList()
    {
        ListBox list = new ListBox
        {
            Background = PanelBrush,
            Foreground = MakeBrush("#CAC9D1"),
            BorderThickness = new Thickness(0),
            FontSize = 12
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        Style item = new Style(typeof(ListBoxItem));
        item.Setters.Add(new Setter(Control.TemplateProperty, MakeCellTemplate(typeof(ListBoxItem), new Thickness(10, 5, 10, 5))));
        item.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        item.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));
        Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Control.BackgroundProperty, MakeBrush("#25222F")));
        item.Triggers.Add(hover);
        Trigger selected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        selected.Setters.Add(new Setter(Control.BackgroundProperty, MakeBrush("#312B47")));
        selected.Setters.Add(new Setter(Control.ForegroundProperty, MakeBrush("#DFD9F7")));
        item.Triggers.Add(selected);
        list.ItemContainerStyle = item;
        return list;
    }

    // ───── Title bar ─────
    // Graxify draws its own dark title bar instead of Windows' white one. Dragging, double-click to maximize,
    // snapping, the system menu (Alt+Space) and resizing from the edges all still work like a normal window.

    private const double TitleBarHeight = 32;
    private TextBlock maximizeGlyph;

    private UIElement BuildTitleBar(UIElement body)
    {
        System.Windows.Shell.WindowChrome chrome = new System.Windows.Shell.WindowChrome
        {
            CaptionHeight = TitleBarHeight,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0, 0, 0, 1),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false
        };
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, chrome);

        Grid frame = new Grid();
        frame.RowDefinitions.Add(new RowDefinition { Height = new GridLength(TitleBarHeight) });
        frame.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        Button minimize = MakeCaptionButton("\uE921", false);
        minimize.Click += delegate { WindowState = WindowState.Minimized; };
        Button maximize = MakeCaptionButton("\uE922", false);
        maximizeGlyph = (TextBlock)maximize.Content;
        maximize.Click += delegate { WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; };
        Button close = MakeCaptionButton("\uE8BB", true);
        close.Click += delegate { Close(); };
        buttons.Children.Add(minimize);
        buttons.Children.Add(maximize);
        buttons.Children.Add(close);
        frame.Children.Add(buttons);

        Grid.SetRow(body, 1);
        frame.Children.Add(body);

        StateChanged += delegate { UpdateTitleBarState(); };
        Activated += delegate { buttons.Opacity = 1; };
        Deactivated += delegate { buttons.Opacity = 0.55; };
        SourceInitialized += delegate
        {
            IntPtr handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            System.Windows.Interop.HwndSource source = System.Windows.Interop.HwndSource.FromHwnd(handle);
            if (source != null) source.AddHook(TitleBarHook);
        };
        UpdateTitleBarState();
        return frame;
    }

    private void UpdateTitleBarState()
    {
        if (maximizeGlyph != null) maximizeGlyph.Text = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
    }

    private Button MakeCaptionButton(string glyph, bool isClose)
    {
        Brush idle = Brushes.Transparent;
        Brush hover = MakeBrush(isClose ? "#C42B1C" : "#25222D");
        Brush pressed = MakeBrush(isClose ? "#9E2418" : "#302C39");
        TextBlock text = new TextBlock
        {
            Text = glyph,
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 10,
            Foreground = MakeBrush("#CAC9D1"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        FrameworkElementFactory presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        ControlTemplate template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        Button button = new Button
        {
            Content = text,
            Width = 46,
            Height = TitleBarHeight,
            Background = idle,
            Template = template,
            Focusable = false,
            IsTabStop = false
        };
        button.MouseEnter += delegate { button.Background = hover; if (isClose) text.Foreground = Brushes.White; };
        button.MouseLeave += delegate { button.Background = idle; text.Foreground = MakeBrush("#CAC9D1"); };
        button.PreviewMouseLeftButtonDown += delegate { button.Background = pressed; };
        button.PreviewMouseLeftButtonUp += delegate { button.Background = button.IsMouseOver ? hover : idle; };
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        return button;
    }

    // Without a Windows title bar, a maximized window would hang a few pixels off every screen edge and
    // cover the taskbar. This keeps it exactly inside the work area of the screen it is on.
    private IntPtr TitleBarHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_GETMINMAXINFO = 0x0024;
        if (message != WM_GETMINMAXINFO) return IntPtr.Zero;
        IntPtr monitor = MonitorFromWindow(hwnd, 2);
        if (monitor == IntPtr.Zero) return IntPtr.Zero;
        MonitorInfo info = new MonitorInfo();
        info.Size = Marshal.SizeOf(typeof(MonitorInfo));
        if (!GetMonitorInfo(monitor, ref info)) return IntPtr.Zero;
        MinMaxInfo limits = (MinMaxInfo)Marshal.PtrToStructure(lParam, typeof(MinMaxInfo));
        limits.MaxPositionX = info.WorkLeft - info.MonitorLeft;
        limits.MaxPositionY = info.WorkTop - info.MonitorTop;
        limits.MaxSizeX = info.WorkRight - info.WorkLeft;
        limits.MaxSizeY = info.WorkBottom - info.WorkTop;
        Marshal.StructureToPtr(limits, lParam, false);
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public int ReservedX, ReservedY, MaxSizeX, MaxSizeY, MaxPositionX, MaxPositionY, MinTrackX, MinTrackY, MaxTrackX, MaxTrackY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public int MonitorLeft, MonitorTop, MonitorRight, MonitorBottom;
        public int WorkLeft, WorkTop, WorkRight, WorkBottom;
        public int Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    // ───── Layout ─────

    private void BuildInterface()
    {
        Grid root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(112) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
        Content = BuildTitleBar(root);

        BuildSidebar(root);
        BuildLibrary(root);
        BuildNowPlaying(root);
        BuildLyricsLayer(root);
        BuildTransport(root);
        BuildEqualizerPanel(root);
        BuildSettingsLayer(root);
        BuildRecapLayer(root);
        BuildServerLayer(root);
        BuildDialogLayer(root);
    }

    private void BuildSidebar(Grid root)
    {
        Border sidebar = new Border
        {
            Background = MakeBrush("#18161E"),
            Padding = new Thickness(18, 22, 18, 18)
        };
        Grid.SetRow(sidebar, 0);
        Grid.SetColumn(sidebar, 0);
        root.Children.Add(sidebar);

        DockPanel dock = new DockPanel();
        sidebar.Child = dock;
        StackPanel top = new StackPanel();
        DockPanel.SetDock(top, Dock.Top);

        DockPanel brandRow = new DockPanel { Margin = new Thickness(0, 0, 0, 24) };
        settingsButton = MakeButton("⚙", "#211F29", "#B0ADB9", new Thickness(7, 2, 7, 3));
        settingsButton.FontSize = 15;
        settingsButton.Margin = new Thickness(4, 0, 0, 0);
        settingsButton.VerticalAlignment = VerticalAlignment.Center;
        settingsButton.Click += delegate { ShowSettings(); };
        DockPanel.SetDock(settingsButton, Dock.Right);
        brandRow.Children.Add(settingsButton);
        StackPanel brand = new StackPanel { Orientation = Orientation.Horizontal };
        brandRow.Children.Add(brand);
        ImageSource logo = LoadAppLogo(64);
        if (logo != null)
        {
            // The program icon itself (icon.ico, built into the exe), so a custom icon shows up here too.
            Image brandLogo = new Image
            {
                Source = logo,
                Width = 34,
                Height = 34,
                Margin = new Thickness(-1, 0, 9, 0),
                Clip = new RectangleGeometry(new Rect(0, 0, 34, 34), 8, 8)
            };
            RenderOptions.SetBitmapScalingMode(brandLogo, BitmapScalingMode.HighQuality);
            brand.Children.Add(brandLogo);
        }
        else
        {
            Border brandIcon = new Border
            {
                Width = 32,
                Height = 32,
                CornerRadius = new CornerRadius(9),
                Background = AccentBrush,
                Margin = new Thickness(0, 0, 10, 0),
                Child = MakeText("♫", 20, "#1B1730", FontWeights.Bold)
            };
            ((TextBlock)brandIcon.Child).HorizontalAlignment = HorizontalAlignment.Center;
            ((TextBlock)brandIcon.Child).VerticalAlignment = VerticalAlignment.Center;
            brand.Children.Add(brandIcon);
        }
        StackPanel brandText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        brandText.Children.Add(MakeText("GRAXIFY", 15, "#F3F3F4", FontWeights.Bold));
        brandSubtitle = MakeText("", 9, "#807D8A", null);
        brandText.Children.Add(brandSubtitle);
        brand.Children.Add(brandText);
        top.Children.Add(brandRow);

        top.Children.Add(MakeHomeButton());
        sidebarHeading = MakeText("", 10, "#76737F", FontWeights.Bold);
        sidebarHeading.Margin = new Thickness(4, 14, 0, 10);
        top.Children.Add(sidebarHeading);
        libraryButton = MakeButton("", "#26223A", "#D4CCF5", new Thickness(12, 9, 12, 9));
        libraryButton.HorizontalContentAlignment = HorizontalAlignment.Left;
        libraryButton.Click += delegate { SetLibraryMode("Library"); };
        top.Children.Add(libraryButton);
        favoritesButton = MakeButton("", "Transparent", "#DEDDE3", new Thickness(12, 9, 12, 9));
        favoritesButton.HorizontalContentAlignment = HorizontalAlignment.Left;
        favoritesButton.Click += delegate { SetLibraryMode("Favorites"); };
        favoritesButton.DragOver += delegate(object sender, DragEventArgs args)
        {
            args.Effects = GetDraggedTracks(args) != null ? DragDropEffects.Copy : DragDropEffects.None;
            args.Handled = true;
        };
        favoritesButton.Drop += delegate(object sender, DragEventArgs args)
        {
            List<Track> tracks = GetDraggedTracks(args);
            args.Handled = true;
            if (tracks == null) return;
            int added = tracks.Count(track => favorites.Add(track.Path));
            ShowMessage(String.Format(T("addedToFavorites"), added));
            RefreshTracks();
            SaveState();
        };
        top.Children.Add(favoritesButton);
        top.Children.Add(MakeOfflineButton());
        radioButton = MakeButton("", "Transparent", "#DEDDE3", new Thickness(12, 9, 12, 9));
        radioButton.HorizontalContentAlignment = HorizontalAlignment.Left;
        radioButton.Click += delegate { SetLibraryMode("Radio"); };
        top.Children.Add(MakeYouTubeButton());
        top.Children.Add(MakeJamButton());
        top.Children.Add(MakeAccountButton());
        top.Children.Add(radioButton);

        // Playlists: heading with a + button, then a scrolling list that fills the free space.
        Grid playlistHeader = new Grid { Margin = new Thickness(0, 18, 0, 6) };
        playlistHeading = MakeText("", 10, "#76737F", FontWeights.Bold);
        playlistHeading.Margin = new Thickness(4, 0, 0, 0);
        playlistHeading.VerticalAlignment = VerticalAlignment.Center;
        playlistHeader.Children.Add(playlistHeading);
        newPlaylistButton = MakeButton("+", "Transparent", "#AFA2EC", new Thickness(9, 0, 9, 2));
        newPlaylistButton.FontSize = 17;
        newPlaylistButton.Margin = new Thickness(0);
        newPlaylistButton.HorizontalAlignment = HorizontalAlignment.Right;
        newPlaylistButton.Click += delegate
        {
            ContextMenu menu = new ContextMenu { PlacementTarget = newPlaylistButton, Placement = PlacementMode.Bottom };
            MenuItem create = new MenuItem { Header = T("menuNewPlaylist") };
            create.Click += delegate { PromptNewPlaylist(null); };
            MenuItem import = new MenuItem { Header = T("menuImportPlaylist") };
            import.Click += delegate { ImportPlaylists(); };
            MenuItem link = new MenuItem { Header = T("menuImportLink") };
            link.Click += delegate { PromptPlaylistLink(); };
            menu.Items.Add(create);
            MenuItem history = new MenuItem { Header = T("menuImportHistory") };
            history.Click += delegate { ImportHistory(); };
            menu.Items.Add(link);
            menu.Items.Add(import);
            menu.Items.Add(history);
            menu.IsOpen = true;
        };
        playlistHeader.Children.Add(newPlaylistButton);
        top.Children.Add(playlistHeader);

        StackPanel bottom = new StackPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        dock.Children.Add(bottom);
        dock.Children.Add(top);
        ScrollViewer playlistScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Margin = new Thickness(0, 0, -8, 12),
            Padding = new Thickness(0, 0, 8, 0),
            Focusable = false
        };
        playlistPanel = new StackPanel();
        playlistScroll.Content = playlistPanel;
        dock.Children.Add(playlistScroll);

        // The audio shortcuts step aside when the window is too short for them and the playlists (they are in Settings too).
        StackPanel audioBlock = new StackPanel();
        bottom.Children.Add(audioBlock);
        audioBlock.Children.Add(new Border { Height = 1, Background = MakeBrush("#2B2837"), Margin = new Thickness(0, 0, 0, 12) });
        audioHeading = MakeText("", 10, "#76737F", FontWeights.Bold);
        audioHeading.Margin = new Thickness(4, 0, 0, 8);
        audioBlock.Children.Add(audioHeading);
        outputButton = MakeSettingButton();
        outputButton.Click += delegate { ToggleOutputMode(); };
        audioBlock.Children.Add(outputButton);
        gainButton = MakeSettingButton();
        gainButton.Click += delegate { CycleReplayGain(); };
        audioBlock.Children.Add(gainButton);
        gaplessButton = MakeSettingButton();
        gaplessButton.Click += delegate { ToggleGapless(); };
        audioBlock.Children.Add(gaplessButton);
        discordButton = MakeSettingButton();
        discordButton.Click += delegate
        {
            // Not set up yet: go straight to the one-time setup instead of a menu.
            if (discordEnabled && !DiscordPresence.IsValidClientId(discordAppId)) StartDiscordSetup();
            else ShowDiscordMenu();
        };
        audioBlock.Children.Add(discordButton);
        double audioHeight = 0;
        SizeChangedEventHandler fit = delegate
        {
            bool shown = audioBlock.Visibility == Visibility.Visible;
            if (shown && audioBlock.ActualHeight > 0) audioHeight = audioBlock.ActualHeight;
            double rest = bottom.ActualHeight - (shown ? audioBlock.ActualHeight : 0);
            double room = dock.ActualHeight - top.ActualHeight - rest - audioHeight;
            // A little slack either way, so it does not flicker at the edge.
            if (shown && room < 120) audioBlock.Visibility = Visibility.Collapsed;
            else if (!shown && room >= 150) audioBlock.Visibility = Visibility.Visible;
        };
        dock.SizeChanged += fit;
        top.SizeChanged += fit;

        folderButton = MakeButton("", "#AFA2EC", "#1B1730", new Thickness(12, 10, 12, 10));
        folderButton.HorizontalContentAlignment = HorizontalAlignment.Left;
        folderButton.FontWeight = FontWeights.SemiBold;
        folderButton.Margin = new Thickness(0, 14, 0, 0);
        folderButton.Click += delegate { ChooseMusicFolder(); };
        bottom.Children.Add(folderButton);
    }

    private Button MakeSettingButton()
    {
        Button button = MakeButton("", "#211F29", "#CAC9D1", new Thickness(10, 7, 10, 7));
        button.HorizontalContentAlignment = HorizontalAlignment.Left;
        button.FontSize = 11;
        button.Margin = new Thickness(0, 0, 0, 4);
        return button;
    }

    private void BuildLibrary(Grid root)
    {
        Grid main = new Grid { Margin = new Thickness(22, 20, 20, 12) };
        main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(main, 0);
        Grid.SetColumn(main, 1);
        root.Children.Add(main);

        // Header: page title on the left, view switch and search on the right.
        Grid header = new Grid { Margin = new Thickness(0, 0, 0, 16) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetRow(header, 0);
        main.Children.Add(header);
        StackPanel titleStack = new StackPanel();
        eyebrow = MakeText("", 10, "#9A8CD8", FontWeights.Bold);
        eyebrow.Margin = new Thickness(0, 0, 0, 5);
        titleStack.Children.Add(eyebrow);
        pageTitle = MakeText("", 26, "#F2F2F4", FontWeights.SemiBold);
        pageTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        titleStack.Children.Add(pageTitle);
        librarySummary = MakeText("", 12, "#898792", null);
        librarySummary.Margin = new Thickness(0, 3, 0, 0);
        librarySummary.TextTrimming = TextTrimming.CharacterEllipsis;
        titleStack.Children.Add(librarySummary);
        playlistActions = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, -8), Visibility = Visibility.Collapsed };
        playlistPlayButton = MakeButton("", "#AFA2EC", "#1B1730", new Thickness(14, 7, 14, 7));
        playlistPlayButton.FontWeight = FontWeights.SemiBold;
        playlistPlayButton.Click += delegate { if (currentPlaylist != null) PlayPlaylist(currentPlaylist, false); };
        playlistShuffleButton = MakeButton("", "#211F29", "#DEDDE3", new Thickness(14, 7, 14, 7));
        playlistShuffleButton.Click += delegate { if (currentPlaylist != null) PlayPlaylist(currentPlaylist, true); };
        playlistRenameButton = MakeButton("", "#211F29", "#DEDDE3", new Thickness(14, 7, 14, 7));
        playlistRenameButton.Click += delegate { if (currentPlaylist != null) RenamePlaylist(currentPlaylist); };
        playlistExportButton = MakeButton("", "#211F29", "#DEDDE3", new Thickness(14, 7, 14, 7));
        playlistExportButton.Click += delegate { if (currentPlaylist != null) ExportPlaylist(currentPlaylist); };
        playlistDeleteButton = MakeButton("", "#211F29", "#F0A3A3", new Thickness(14, 7, 14, 7));
        playlistDeleteButton.Click += delegate { if (currentPlaylist != null) DeletePlaylist(currentPlaylist); };
        playlistDownloadButton = MakeButton("", "#211F29", "#DEDDE3", new Thickness(14, 7, 14, 7));
        playlistDownloadButton.Click += delegate { if (currentPlaylist != null) SaveOffline(ResolvePlaylist(currentPlaylist)); };
        foreach (Button action in new[] { playlistPlayButton, playlistShuffleButton, playlistDownloadButton, playlistRenameButton, playlistExportButton, playlistDeleteButton })
        {
            action.Margin = new Thickness(0, 0, 8, 8);
            playlistActions.Children.Add(action);
        }
        titleStack.Children.Add(playlistActions);
        BuildCollabHeader(playlistActions, titleStack);
        offlineActions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
        offlineRemoveAllButton = MakeButton("", "#211F29", "#F0A3A3", new Thickness(14, 7, 14, 7));
        offlineRemoveAllButton.Click += delegate { RemoveAllOffline(); };
        offlineActions.Children.Add(offlineRemoveAllButton);
        titleStack.Children.Add(offlineActions);
        header.Children.Add(titleStack);

        StackPanel headerActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 0, 0, 0) };
        Grid.SetColumn(headerActions, 1);
        viewSwitch = new Border { Background = MakeBrush("#211F29"), CornerRadius = new CornerRadius(7), Padding = new Thickness(3), Margin = new Thickness(0, 0, 8, 0) };
        StackPanel viewButtons = new StackPanel { Orientation = Orientation.Horizontal };
        albumViewButton = MakeButton("", "Transparent", "#CAC9D1", new Thickness(11, 6, 11, 6));
        albumViewButton.Margin = new Thickness(0);
        albumViewButton.Click += delegate { SetViewMode("albums"); };
        trackViewButton = MakeButton("", "Transparent", "#CAC9D1", new Thickness(11, 6, 11, 6));
        trackViewButton.Margin = new Thickness(0);
        trackViewButton.Click += delegate { SetViewMode("tracks"); };
        viewButtons.Children.Add(albumViewButton);
        viewButtons.Children.Add(trackViewButton);
        viewSwitch.Child = viewButtons;
        headerActions.Children.Add(viewSwitch);
        Grid searchGrid = new Grid { Width = 210, Height = 36 };
        searchBox = new TextBox
        {
            Background = MakeBrush("#211F29"),
            Foreground = MakeBrush("#E9E9EC"),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(12, 8, 12, 8),
            CaretBrush = AccentBrush,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        searchHint = MakeText("", 12, "#787582", null);
        searchHint.Margin = new Thickness(14, 0, 0, 0);
        searchHint.VerticalAlignment = VerticalAlignment.Center;
        searchHint.IsHitTestVisible = false;
        searchGrid.Children.Add(searchBox);
        searchGrid.Children.Add(searchHint);
        headerActions.Children.Add(searchGrid);
        header.Children.Add(headerActions);
        searchBox.TextChanged += delegate
        {
            searchHint.Visibility = String.IsNullOrEmpty(searchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            RefreshTracks();
        };

        // Body: artist list on the left, albums or songs on the right.
        Grid content = new Grid();
        artistColumn = new ColumnDefinition { Width = new GridLength(210) };
        artistGapColumn = new ColumnDefinition { Width = new GridLength(14) };
        content.ColumnDefinitions.Add(artistColumn);
        content.ColumnDefinitions.Add(artistGapColumn);
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(content, 1);
        main.Children.Add(content);
        libraryContent = content;
        BuildRadioPanel(main);
        BuildYouTubePanel(main);
        BuildJamPanel(main);
        BuildAccountPanel(main);
        BuildHomePanel(main);

        artistPanel = new Border { Background = PanelBrush, CornerRadius = new CornerRadius(8), Padding = new Thickness(4, 10, 2, 4) };
        DockPanel artistDock = new DockPanel();
        artistHeading = MakeText("", 10, "#827F8B", FontWeights.Bold);
        artistHeading.Margin = new Thickness(10, 0, 0, 6);
        DockPanel.SetDock(artistHeading, Dock.Top);
        artistDock.Children.Add(artistHeading);
        artistList = MakeBrowserList();
        artistList.ItemTemplate = (DataTemplate)Application.Current.FindResource("ArtistRow");
        ScrollViewer.SetCanContentScroll(artistList, true);
        artistDock.Children.Add(artistList);
        artistPanel.Child = artistDock;
        content.Children.Add(artistPanel);
        artistList.SelectionChanged += delegate
        {
            if (updatingBrowser) return;
            ArtistItem item = artistList.SelectedItem as ArtistItem;
            selectedArtist = item == null ? null : item.Key;
            selectedAlbum = null;
            RefreshTracks(1);
        };

        Grid right = new Grid();
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(right, 2);
        content.Children.Add(right);

        BuildAlbumHeader(right);

        Grid sectionHeader = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        Grid.SetRow(sectionHeader, 1);
        right.Children.Add(sectionHeader);
        tracksHeading = MakeText("", 10, "#827F8B", FontWeights.Bold);
        tracksHeading.VerticalAlignment = VerticalAlignment.Center;
        sectionHeader.Children.Add(tracksHeading);
        trackCount = MakeText("0", 11, "#827F8B", null);
        trackCount.HorizontalAlignment = HorizontalAlignment.Right;
        sectionHeader.Children.Add(trackCount);

        Grid body = new Grid();
        Grid.SetRow(body, 2);
        right.Children.Add(body);
        BuildAlbumGrid(body);
        BuildTrackGrid(body);
        // Thin line that shows where dragged songs will land in a playlist.
        dropLayer = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
        Panel.SetZIndex(dropLayer, 3);
        dropLine = new Border { Height = 2, Background = AccentBrush, CornerRadius = new CornerRadius(1), Visibility = Visibility.Collapsed };
        dropLayer.Children.Add(dropLine);
        body.Children.Add(dropLayer);

        emptyState = new Border { Background = PanelBrush, CornerRadius = new CornerRadius(8) };
        Panel.SetZIndex(emptyState, 1);
        StackPanel emptyPanel = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 350
        };
        emptyTitle = MakeText("", 18, "#E9E9EC", FontWeights.SemiBold);
        emptyTitle.TextAlignment = TextAlignment.Center;
        emptyHint = MakeText("", 12, "#95939E", null);
        emptyHint.TextAlignment = TextAlignment.Center;
        emptyHint.TextWrapping = TextWrapping.Wrap;
        emptyHint.Margin = new Thickness(0, 8, 0, 0);
        emptyPanel.Children.Add(emptyTitle);
        emptyPanel.Children.Add(emptyHint);
        emptyState.Child = emptyPanel;
        body.Children.Add(emptyState);

        statusText = MakeText("", 10, "#6C6A76", null);
        statusText.Margin = new Thickness(0, 8, 0, 0);
        statusText.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetRow(statusText, 2);
        main.Children.Add(statusText);
    }

    // Large cover, title and play buttons shown above the song list when an album is opened.
    private void BuildAlbumHeader(Grid host)
    {
        albumHeader = new Grid { Margin = new Thickness(0, 0, 0, 16), Visibility = Visibility.Collapsed };
        albumHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        albumHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(albumHeader, 0);
        host.Children.Add(albumHeader);

        albumHeaderCover = new Border { Width = 136, Height = 136, CornerRadius = new CornerRadius(8), Background = MakeBrush("#211F29") };
        albumHeader.Children.Add(albumHeaderCover);

        StackPanel info = new StackPanel { Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(info, 1);
        albumHeader.Children.Add(info);
        albumHeaderKind = MakeText("", 10, "#9A8CD8", FontWeights.Bold);
        info.Children.Add(albumHeaderKind);
        albumHeaderTitle = MakeText("", 22, "#F2F2F4", FontWeights.SemiBold);
        albumHeaderTitle.TextWrapping = TextWrapping.Wrap;
        albumHeaderTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        albumHeaderTitle.MaxHeight = 60;
        albumHeaderTitle.Margin = new Thickness(0, 4, 0, 0);
        info.Children.Add(albumHeaderTitle);
        albumHeaderArtist = MakeText("", 13, "#BAB8C3", null);
        albumHeaderArtist.TextTrimming = TextTrimming.CharacterEllipsis;
        albumHeaderArtist.Margin = new Thickness(0, 3, 0, 0);
        info.Children.Add(albumHeaderArtist);
        albumHeaderDetail = MakeText("", 11.5, "#827F8B", null);
        albumHeaderDetail.Margin = new Thickness(0, 3, 0, 0);
        info.Children.Add(albumHeaderDetail);

        WrapPanel actions = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        albumPlayButton = MakeButton("", "#AFA2EC", "#1B1730", new Thickness(14, 7, 14, 7));
        albumPlayButton.FontWeight = FontWeights.SemiBold;
        albumPlayButton.Margin = new Thickness(0, 0, 8, 0);
        albumPlayButton.Click += delegate { AlbumItem album = OpenAlbumItem(); if (album != null) PlayAlbum(album, false); };
        albumShuffleButton = MakeButton("", "#25232F", "#DEDDE3", new Thickness(14, 7, 14, 7));
        albumShuffleButton.Margin = new Thickness(0, 0, 8, 0);
        albumShuffleButton.Click += delegate { AlbumItem album = OpenAlbumItem(); if (album != null) PlayAlbum(album, true); };
        albumBackButton = MakeButton("", "#25232F", "#DEDDE3", new Thickness(14, 7, 14, 7));
        albumBackButton.Margin = new Thickness(0);
        albumBackButton.Click += delegate { CloseAlbum(); };
        actions.Children.Add(albumPlayButton);
        actions.Children.Add(albumShuffleButton);
        actions.Children.Add(albumBackButton);
        info.Children.Add(actions);
    }

    // Grid of album and single covers, like the album view in MusicBee and foobar2000.
    private void BuildAlbumGrid(Grid host)
    {
        albumGrid = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Focusable = false
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(albumGrid, ScrollBarVisibility.Disabled);
        ScrollViewer.SetCanContentScroll(albumGrid, false);
        albumGrid.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(WrapPanel)));
        albumGrid.ItemTemplate = (DataTemplate)Application.Current.FindResource("AlbumTile");
        albumGrid.ItemContainerStyle = (Style)Application.Current.FindResource("BareItem");
        albumGrid.Resources["TileSize"] = 160.0;
        albumGrid.SizeChanged += delegate { UpdateTileSize(); };

        albumGrid.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs args)
        {
            albumDragged = false;
            albumDragCandidate = FindAncestor<ButtonBase>(args.OriginalSource as DependencyObject) == null
                ? DataContextOf(args.OriginalSource) as AlbumItem
                : null;
            dragOrigin = args.GetPosition(albumGrid);
        };
        albumGrid.PreviewMouseMove += delegate(object sender, MouseEventArgs args)
        {
            if (albumDragCandidate == null || args.LeftButton != MouseButtonState.Pressed || !MovedEnough(args.GetPosition(albumGrid))) return;
            List<Track> tracks = albumDragCandidate.Tracks.ToList();
            albumDragCandidate = null;
            albumDragged = true;
            StartTrackDrag(albumGrid, tracks);
        };
        albumGrid.PreviewMouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs args)
        {
            albumDragCandidate = null;
            if (albumDragged)
            {
                albumDragged = false;
                return;
            }
            if (FindAncestor<ButtonBase>(args.OriginalSource as DependencyObject) != null) return;
            AlbumItem album = DataContextOf(args.OriginalSource) as AlbumItem;
            if (album != null) OpenAlbum(album);
        };
        albumGrid.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(delegate(object sender, RoutedEventArgs args)
        {
            AlbumItem album = DataContextOf(args.OriginalSource) as AlbumItem;
            if (album != null) PlayAlbum(album, false);
        }));

        ContextMenu menu = new ContextMenu();
        albumMenuPlay = new MenuItem();
        albumMenuPlay.Click += delegate { if (contextAlbum != null) PlayAlbum(contextAlbum, false); };
        albumMenuPlayNext = new MenuItem();
        albumMenuPlayNext.Click += delegate
        {
            if (contextAlbum == null) return;
            queue.RemoveAll(contextAlbum.Tracks.Contains);
            queue.InsertRange(0, contextAlbum.Tracks);
            UpdateNext();
        };
        albumMenuQueue = new MenuItem();
        albumMenuQueue.Click += delegate
        {
            if (contextAlbum == null) return;
            queue.AddRange(contextAlbum.Tracks);
            UpdateNext();
        };
        albumMenuOpen = new MenuItem();
        albumMenuOpen.Click += delegate { if (contextAlbum != null) OpenAlbum(contextAlbum); };
        albumMenuAddToPlaylist = new MenuItem();
        menu.Items.Add(albumMenuPlay);
        menu.Items.Add(albumMenuPlayNext);
        menu.Items.Add(albumMenuQueue);
        menu.Items.Add(albumMenuAddToPlaylist);
        menu.Items.Add(new Separator());
        menu.Items.Add(albumMenuOpen);
        albumGrid.ContextMenu = menu;
        albumGrid.PreviewMouseRightButtonDown += delegate(object sender, MouseButtonEventArgs args)
        {
            contextAlbum = DataContextOf(args.OriginalSource) as AlbumItem;
        };
        albumGrid.ContextMenuOpening += delegate(object sender, ContextMenuEventArgs args)
        {
            if (contextAlbum == null)
            {
                args.Handled = true;
                return;
            }
            AlbumItem album = contextAlbum;
            FillPlaylistMenu(albumMenuAddToPlaylist, delegate { return album.Tracks.ToList(); });
        };
        host.Children.Add(albumGrid);
    }

    // Fits as many equal-width tiles per row as the space allows.
    private void UpdateTileSize()
    {
        double available = albumGrid.ActualWidth - 14;
        if (available <= 0) return;
        const double gap = 16;
        int columns = Math.Max(2, (int)((available + gap) / (108 + gap)));
        double size = Math.Floor((available - gap * columns) / columns);
        size = Math.Max(105, Math.Min(230, size));
        object current = albumGrid.Resources["TileSize"];
        if (!(current is double) || Math.Abs((double)current - size) > 0.5) albumGrid.Resources["TileSize"] = size;
    }

    private static T FindAncestor<T>(DependencyObject node) where T : DependencyObject
    {
        while (node != null)
        {
            T match = node as T;
            if (match != null) return match;
            node = node is Visual || node is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        }
        return null;
    }

    private static T FindDescendant<T>(DependencyObject node) where T : DependencyObject
    {
        if (node == null) return null;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(node, i);
            T match = child as T ?? FindDescendant<T>(child);
            if (match != null) return match;
        }
        return null;
    }

    private static object DataContextOf(object source)
    {
        FrameworkElement element = source as FrameworkElement;
        if (element != null) return element.DataContext;
        FrameworkContentElement content = source as FrameworkContentElement;
        return content == null ? null : content.DataContext;
    }

    private void BuildTrackGrid(Grid host)
    {
        trackGrid = new DataGrid
        {
            AutoGenerateColumns = false,
            CanUserAddRows = false,
            CanUserReorderColumns = true,
            CanUserResizeRows = false,
            CanUserSortColumns = true,
            IsReadOnly = true,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.None,
            Background = PanelBrush,
            RowBackground = PanelBrush,
            AlternatingRowBackground = PanelBrush,
            Foreground = MakeBrush("#DEDDE3"),
            BorderThickness = new Thickness(0),
            RowHeaderWidth = 0,
            SelectionMode = DataGridSelectionMode.Extended,
            SelectionUnit = DataGridSelectionUnit.FullRow,
            ItemsSource = visibleTracks,
            EnableRowVirtualization = true,
            FontSize = 12.5
        };
        VirtualizingPanel.SetIsVirtualizing(trackGrid, true);
        VirtualizingPanel.SetVirtualizationMode(trackGrid, VirtualizationMode.Recycling);

        trackGrid.Columns.Add(MakeColumn("#", "NumberDisplay", "TrackNo", new DataGridLength(44), true));
        trackGrid.Columns.Add(MakeColumn("TITLE", "Title", "Title", new DataGridLength(2.2, DataGridLengthUnitType.Star), false));
        trackGrid.Columns.Add(MakeColumn("ARTIST", "Artist", "Artist", new DataGridLength(1.3, DataGridLengthUnitType.Star), false));
        trackGrid.Columns.Add(MakeColumn("ALBUM", "Album", "Album", new DataGridLength(1.4, DataGridLengthUnitType.Star), false));
        trackGrid.Columns.Add(MakeColumn("YEAR", "YearText", "Year", new DataGridLength(56), false));
        trackGrid.Columns.Add(MakeColumn("FORMAT", "FormatShort", "FormatShort", new DataGridLength(96), false));
        trackGrid.Columns.Add(MakeColumn("TIME", "Duration", "DurationSeconds", new DataGridLength(62), true));

        trackGrid.RowStyle = new Style(typeof(DataGridRow));
        trackGrid.RowStyle.Setters.Add(new Setter(Control.BackgroundProperty, PanelBrush));
        trackGrid.RowStyle.Setters.Add(new Setter(Control.ForegroundProperty, MakeBrush("#DEDDE3")));
        trackGrid.RowStyle.Setters.Add(new Setter(FrameworkElement.HeightProperty, 36.0));
        trackGrid.RowStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        DataTrigger playing = new DataTrigger { Binding = new Binding("IsNowPlaying"), Value = true };
        playing.Setters.Add(new Setter(Control.ForegroundProperty, AccentBrush));
        playing.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        trackGrid.RowStyle.Triggers.Add(playing);
        Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Control.BackgroundProperty, MakeBrush("#25222F")));
        trackGrid.RowStyle.Triggers.Add(hover);
        Trigger selected = new Trigger { Property = DataGridRow.IsSelectedProperty, Value = true };
        selected.Setters.Add(new Setter(Control.BackgroundProperty, MakeBrush("#312B47")));
        trackGrid.RowStyle.Triggers.Add(selected);

        Style cellStyle = new Style(typeof(DataGridCell));
        cellStyle.Setters.Add(new Setter(Control.TemplateProperty, MakeCellTemplate(typeof(DataGridCell), new Thickness(10, 0, 10, 0))));
        cellStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        cellStyle.Setters.Add(new Setter(Control.ForegroundProperty, new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(DataGridRow), 1) }));
        cellStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        cellStyle.Setters.Add(new Setter(UIElement.FocusableProperty, false));
        trackGrid.CellStyle = cellStyle;

        Style headerStyle = new Style(typeof(DataGridColumnHeader));
        headerStyle.Setters.Add(new Setter(Control.ForegroundProperty, MakeBrush("#85838E")));
        headerStyle.Setters.Add(new Setter(Control.BackgroundProperty, PanelBrush));
        headerStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 0, 1)));
        headerStyle.Setters.Add(new Setter(Control.BorderBrushProperty, MakeBrush("#2B2837")));
        headerStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 10, 10, 10)));
        headerStyle.Setters.Add(new Setter(Control.FontSizeProperty, 10.5));
        headerStyle.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        headerStyle.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));
        trackGrid.ColumnHeaderStyle = headerStyle;

        trackView = CollectionViewSource.GetDefaultView(visibleTracks);
        ApplyDefaultSort();

        trackGrid.MouseDoubleClick += delegate(object sender, MouseButtonEventArgs args)
        {
            DependencyObject hit = args.OriginalSource as DependencyObject;
            while (hit != null && !(hit is DataGridRow) && !(hit is DataGridColumnHeader)) hit = VisualTreeHelper.GetParent(hit);
            DataGridRow row = hit as DataGridRow;
            if (row != null && row.Item is Track) PlayTrack((Track)row.Item, true);
        };

        ContextMenu menu = new ContextMenu();
        menuPlay = new MenuItem();
        menuPlay.Click += delegate
        {
            Track track = trackGrid.SelectedItem as Track;
            if (track != null) PlayTrack(track, true);
        };
        menuPlayNext = new MenuItem();
        menuPlayNext.Click += delegate
        {
            List<Track> selection = SelectedTracks();
            queue.RemoveAll(selection.Contains);
            queue.InsertRange(0, selection);
            UpdateNext();
        };
        menuQueue = new MenuItem();
        menuQueue.Click += delegate
        {
            foreach (Track track in SelectedTracks()) queue.Add(track);
            UpdateNext();
        };
        menuFavorite = new MenuItem();
        menuFavorite.Click += delegate
        {
            List<Track> selection = SelectedTracks();
            bool add = selection.Any(t => !favorites.Contains(t.Path));
            foreach (Track track in selection)
            {
                if (add) favorites.Add(track.Path);
                else favorites.Remove(track.Path);
            }
            RefreshTracks();
            SaveState();
        };
        menuOpenFolder = new MenuItem();
        menuOpenFolder.Click += delegate
        {
            Track track = trackGrid.SelectedItem as Track;
            if (track == null || !File.Exists(track.Path)) return;
            try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + track.Path + "\""); }
            catch { }
        };
        menuSongRadio = new MenuItem();
        menuSongRadio.Click += delegate
        {
            Track track = trackGrid.SelectedItem as Track;
            if (track != null) StartSongRadio(track);
        };
        menuAddToPlaylist = new MenuItem();
        menuRemoveFromPlaylist = new MenuItem();
        menuRemoveFromPlaylist.Click += delegate { RemoveSelectedFromPlaylist(); };
        menu.Items.Add(menuPlay);
        menu.Items.Add(menuPlayNext);
        menu.Items.Add(menuQueue);
        menuAddToJam = new MenuItem();
        menuAddToJam.Click += delegate { AddToJam(SelectedTracks(), false); };
        menu.Items.Add(menuAddToJam);
        menu.Items.Add(menuSongRadio);
        menu.Items.Add(menuAddToPlaylist);
        menu.Items.Add(menuRemoveFromPlaylist);
        menu.Items.Add(new Separator());
        menu.Items.Add(menuFavorite);
        SetupOfflineMenu(menu);
        menu.Items.Add(menuOpenFolder);
        trackGrid.ContextMenu = menu;
        trackGrid.ContextMenuOpening += delegate(object sender, ContextMenuEventArgs args)
        {
            if (trackGrid.SelectedItems.Count == 0)
            {
                args.Handled = true;
                return;
            }
            FillPlaylistMenu(menuAddToPlaylist, SelectedTracks);
            menuRemoveFromPlaylist.Visibility = IsPlaylistMode() ? Visibility.Visible : Visibility.Collapsed;
            menuAddToJam.Visibility = InJam ? Visibility.Visible : Visibility.Collapsed;
            menuAddToJam.Header = TJ("menuAddToJam");
        };

        // Dragging songs: onto a playlist in the sidebar, or up and down inside an open playlist.
        trackGrid.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs args)
        {
            trackDragPending = false;
            pendingSingleSelect = null;
            DataGridRow row = FindAncestor<DataGridRow>(args.OriginalSource as DependencyObject);
            if (row == null || args.ClickCount > 1) return;
            dragOrigin = args.GetPosition(trackGrid);
            trackDragPending = true;
            // Keep a multi-selection intact when pressing on one of its rows, so the whole group can be dragged.
            if (row.IsSelected && trackGrid.SelectedItems.Count > 1 && Keyboard.Modifiers == ModifierKeys.None)
            {
                pendingSingleSelect = row.Item as Track;
                args.Handled = true;
            }
        };
        trackGrid.PreviewMouseMove += delegate(object sender, MouseEventArgs args)
        {
            if (!trackDragPending || args.LeftButton != MouseButtonState.Pressed || !MovedEnough(args.GetPosition(trackGrid))) return;
            trackDragPending = false;
            pendingSingleSelect = null;
            List<Track> tracks = SelectedTracks();
            if (tracks.Count > 0) StartTrackDrag(trackGrid, tracks);
        };
        trackGrid.PreviewMouseLeftButtonUp += delegate
        {
            trackDragPending = false;
            if (pendingSingleSelect == null) return;
            trackGrid.SelectedItem = pendingSingleSelect;
            pendingSingleSelect = null;
        };
        trackGrid.DragOver += delegate(object sender, DragEventArgs args)
        {
            if (GetDraggedTracks(args) == null || !CanArrangePlaylist())
            {
                HideDropLine();
                return;
            }
            double lineY;
            int index = PlaylistDropIndex(args, out lineY);
            if (index < 0 || Double.IsNaN(lineY)) HideDropLine();
            else ShowDropLine(lineY);
            ScrollWhileDragging(args.GetPosition(trackGrid));
            args.Effects = index < 0 ? DragDropEffects.None : dragSourceElement == trackGrid ? DragDropEffects.Move : DragDropEffects.Copy;
            args.Handled = true;
        };
        trackGrid.DragLeave += delegate { HideDropLine(); };
        trackGrid.Drop += delegate(object sender, DragEventArgs args)
        {
            List<Track> tracks = GetDraggedTracks(args);
            HideDropLine();
            if (tracks == null || !CanArrangePlaylist()) return;
            double lineY;
            int index = PlaylistDropIndex(args, out lineY);
            args.Handled = true;
            if (index >= 0) PlaceInPlaylist(currentPlaylist, tracks, index, dragSourceElement == trackGrid);
        };
        host.Children.Add(trackGrid);
    }

    private static DataGridTextColumn MakeColumn(string header, string path, string sortPath, DataGridLength width, bool alignRight)
    {
        DataGridTextColumn column = new DataGridTextColumn
        {
            Header = header,
            Binding = new Binding(path),
            SortMemberPath = sortPath,
            Width = width
        };
        Style element = new Style(typeof(TextBlock));
        element.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
        element.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
        if (alignRight) element.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
        column.ElementStyle = element;
        return column;
    }

    private void ApplyDefaultSort()
    {
        trackView.SortDescriptions.Clear();
        trackView.SortDescriptions.Add(new SortDescription("AlbumArtist", ListSortDirection.Ascending));
        trackView.SortDescriptions.Add(new SortDescription("Year", ListSortDirection.Ascending));
        trackView.SortDescriptions.Add(new SortDescription("Album", ListSortDirection.Ascending));
        trackView.SortDescriptions.Add(new SortDescription("DiscNo", ListSortDirection.Ascending));
        trackView.SortDescriptions.Add(new SortDescription("TrackNo", ListSortDirection.Ascending));
        trackView.SortDescriptions.Add(new SortDescription("Title", ListSortDirection.Ascending));
    }

    private void BuildNowPlaying(Grid root)
    {
        Border panel = new Border { Background = MakeBrush("#18161E"), Padding = new Thickness(20, 22, 20, 16) };
        Grid.SetRow(panel, 0);
        Grid.SetColumn(panel, 2);
        root.Children.Add(panel);
        ScrollViewer scroller = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        panel.Child = scroller;
        StackPanel stack = new StackPanel();
        scroller.Content = stack;

        nowPlayingHeading = MakeText("", 10, "#9A8CD8", FontWeights.Bold);
        stack.Children.Add(nowPlayingHeading);
        Border art = new Border
        {
            Height = 260,
            Width = 260,
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(0, 16, 0, 16),
            HorizontalAlignment = HorizontalAlignment.Left,
            ClipToBounds = true,
            Background = new LinearGradientBrush(
                (Color)ColorConverter.ConvertFromString("#2A3050"),
                (Color)ColorConverter.ConvertFromString("#37304D"),
                35)
        };
        Grid artGrid = new Grid();
        coverPlaceholder = new Grid();
        coverPlaceholder.Children.Add(new Ellipse { Width = 175, Height = 175, Stroke = MakeBrush("#70FFFFFF"), StrokeThickness = 1 });
        coverPlaceholder.Children.Add(new Ellipse { Width = 120, Height = 120, Stroke = MakeBrush("#50FFFFFF"), StrokeThickness = 1 });
        coverPlaceholder.Children.Add(new Ellipse { Width = 64, Height = 64, Fill = MakeBrush("#28FFFFFF") });
        TextBlock musicNote = MakeText("♫", 42, "#EBE8FA", null);
        musicNote.HorizontalAlignment = HorizontalAlignment.Center;
        musicNote.VerticalAlignment = VerticalAlignment.Center;
        coverPlaceholder.Children.Add(musicNote);
        albumArtLabel = MakeText("", 9, "#BFBAD0", FontWeights.Bold);
        albumArtLabel.HorizontalAlignment = HorizontalAlignment.Center;
        albumArtLabel.VerticalAlignment = VerticalAlignment.Bottom;
        albumArtLabel.Margin = new Thickness(0, 0, 0, 18);
        coverPlaceholder.Children.Add(albumArtLabel);
        artGrid.Children.Add(coverPlaceholder);
        coverImage = new Image { Stretch = Stretch.UniformToFill, Visibility = Visibility.Collapsed };
        RenderOptions.SetBitmapScalingMode(coverImage, BitmapScalingMode.HighQuality);
        artGrid.Children.Add(coverImage);
        art.Child = artGrid;
        stack.Children.Add(art);

        nowTitle = MakeText("", 19, "#F2F1F3", FontWeights.SemiBold);
        nowTitle.TextWrapping = TextWrapping.Wrap;
        nowTitle.MaxHeight = 54;
        stack.Children.Add(nowTitle);
        nowArtist = MakeText("", 12, "#A6A4AD", null);
        nowArtist.Margin = new Thickness(0, 5, 0, 0);
        nowArtist.TextTrimming = TextTrimming.CharacterEllipsis;
        stack.Children.Add(nowArtist);
        nowAlbum = MakeText("", 11, "#73717D", null);
        nowAlbum.Margin = new Thickness(0, 3, 0, 0);
        nowAlbum.TextTrimming = TextTrimming.CharacterEllipsis;
        stack.Children.Add(nowAlbum);

        StackPanel techPanel = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        nowBadgeHost = new Border { Margin = new Thickness(0, 0, 0, 8) };
        techPanel.Children.Add(nowBadgeHost);
        techText = MakeText("", 10.5, "#AFA2EC", FontWeights.SemiBold);
        techText.TextWrapping = TextWrapping.Wrap;
        techPanel.Children.Add(techText);
        outputText = MakeText("", 10.5, "#8E8C97", null);
        outputText.Margin = new Thickness(0, 4, 0, 0);
        outputText.TextWrapping = TextWrapping.Wrap;
        techPanel.Children.Add(outputText);
        gainText = MakeText("", 10.5, "#8E8C97", null);
        gainText.Margin = new Thickness(0, 3, 0, 0);
        techPanel.Children.Add(gainText);
        stack.Children.Add(techPanel);

        favoriteButton = MakeButton("", "Transparent", "#B0ADB9", new Thickness(0, 6, 0, 6));
        favoriteButton.HorizontalContentAlignment = HorizontalAlignment.Left;
        favoriteButton.Margin = new Thickness(0, 10, 0, 0);
        favoriteButton.Click += ToggleFavorite;
        stack.Children.Add(favoriteButton);
        shareButton = MakeButton("", "Transparent", "#B0ADB9", new Thickness(0, 6, 0, 6));
        shareButton.HorizontalContentAlignment = HorizontalAlignment.Left;
        shareButton.Visibility = Visibility.Collapsed;
        shareButton.Click += delegate { ShareNowPlaying(); };
        stack.Children.Add(shareButton);

        stack.Children.Add(new Border { Height = 1, Background = MakeBrush("#2B2837"), Margin = new Thickness(0, 10, 0, 14) });
        upNextHeading = MakeText("", 10, "#85838E", FontWeights.Bold);
        stack.Children.Add(upNextHeading);
        nextTitle = MakeText("", 12, "#B0ADB9", null);
        nextTitle.Margin = new Thickness(0, 10, 0, 0);
        nextTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        stack.Children.Add(nextTitle);
        nextArtist = MakeText("", 11, "#76737F", null);
        nextArtist.Margin = new Thickness(0, 3, 0, 0);
        nextArtist.TextTrimming = TextTrimming.CharacterEllipsis;
        stack.Children.Add(nextArtist);

        queueHeading = MakeText("", 10, "#85838E", FontWeights.Bold);
        queueHeading.Margin = new Thickness(0, 22, 0, 8);
        stack.Children.Add(queueHeading);
        queueText = MakeText("", 11, "#8E8C97", null);
        queueText.TextWrapping = TextWrapping.Wrap;
        queueText.LineHeight = 18;
        stack.Children.Add(queueText);
        clearQueueButton = MakeButton("", "Transparent", "#9E9CA5", new Thickness(0, 4, 4, 4));
        clearQueueButton.HorizontalContentAlignment = HorizontalAlignment.Left;
        clearQueueButton.FontSize = 11;
        clearQueueButton.Margin = new Thickness(0, 4, 0, 0);
        clearQueueButton.Click += delegate
        {
            queue.Clear();
            UpdateNext();
        };
        stack.Children.Add(clearQueueButton);
    }

    private void BuildTransport(Grid root)
    {
        Border transport = new Border
        {
            Background = MakeBrush("#1B1A22"),
            BorderBrush = MakeBrush("#2A2735"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(22, 12, 22, 12)
        };
        Grid.SetRow(transport, 1);
        Grid.SetColumnSpan(transport, 3);
        root.Children.Add(transport);
        Grid layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(22) });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        transport.Child = layout;

        Grid seekRow = new Grid();
        Grid.SetRow(seekRow, 0);
        layout.Children.Add(seekRow);
        elapsedText = MakeText("0:00", 10, "#95939E", null);
        elapsedText.VerticalAlignment = VerticalAlignment.Center;
        seekRow.Children.Add(elapsedText);
        seekSlider = new Slider { Minimum = 0, Maximum = 1, Value = 0, Margin = new Thickness(48, 0, 48, 0), Height = 18, VerticalAlignment = VerticalAlignment.Center, IsMoveToPointEnabled = true };
        seekRow.Children.Add(seekSlider);
        durationText = MakeText("0:00", 10, "#95939E", null);
        durationText.HorizontalAlignment = HorizontalAlignment.Right;
        durationText.VerticalAlignment = VerticalAlignment.Center;
        seekRow.Children.Add(durationText);
        seekSlider.PreviewMouseLeftButtonDown += delegate { isSeeking = true; };
        seekSlider.PreviewMouseLeftButtonUp += delegate
        {
            if (JamSeek(seekSlider.Value)) { }
            else if (engine.IsActive) engine.Seek(TimeSpan.FromSeconds(seekSlider.Value));
            isSeeking = false;
        };

        Grid controls = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(controls, 1);
        layout.Children.Add(controls);

        StackPanel trackInfo = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Border smallArt = new Border
        {
            Width = 42,
            Height = 42,
            CornerRadius = new CornerRadius(6),
            Background = MakeBrush("#2B2640"),
            Margin = new Thickness(0, 0, 10, 0),
            ClipToBounds = true
        };
        Grid smallGrid = new Grid();
        miniPlaceholder = MakeText("♫", 19, "#C2B7F2", null);
        miniPlaceholder.HorizontalAlignment = HorizontalAlignment.Center;
        miniPlaceholder.VerticalAlignment = VerticalAlignment.Center;
        smallGrid.Children.Add(miniPlaceholder);
        miniCover = new Image { Stretch = Stretch.UniformToFill, Visibility = Visibility.Collapsed };
        RenderOptions.SetBitmapScalingMode(miniCover, BitmapScalingMode.HighQuality);
        smallGrid.Children.Add(miniCover);
        smallArt.Child = smallGrid;
        smallArt.Cursor = Cursors.Hand;
        smallArt.MouseLeftButtonUp += delegate { if (!IsLyricsOpen) ToggleLyrics(); };
        smallArt.MouseEnter += delegate { smallArt.ToolTip = TH("openPlayer"); };
        trackInfo.Children.Add(smallArt);
        StackPanel miniStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        miniTitle = MakeText("", 12, "#E7E6EA", FontWeights.SemiBold);
        miniTitle.MaxWidth = 260;
        miniTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        miniArtist = MakeText("", 10, "#898792", null);
        miniArtist.MaxWidth = 260;
        miniArtist.TextTrimming = TextTrimming.CharacterEllipsis;
        miniArtist.Margin = new Thickness(0, 3, 0, 0);
        miniStack.Children.Add(miniTitle);
        miniStack.Children.Add(miniArtist);
        trackInfo.Children.Add(miniStack);
        controls.Children.Add(trackInfo);

        StackPanel playback = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(playback, 1);
        controls.Children.Add(playback);
        shuffleButton = MakeButton("⤮", "Transparent", "#898792", new Thickness(10, 5, 10, 5));
        shuffleButton.FontSize = 18;
        shuffleButton.Click += delegate
        {
            shuffle = !shuffle;
            shufflePlayed.Clear();
            SetToggleColor(shuffleButton, shuffle);
            plannedNext = null;
            UpdateNext();
        };
        playback.Children.Add(shuffleButton);
        previousButton = MakeButton("⏮", "Transparent", "#DEDDE3", new Thickness(12, 7, 12, 7));
        previousButton.FontSize = 15;
        previousButton.Click += delegate { PlayPrevious(); };
        playback.Children.Add(previousButton);
        playButton = MakeButton("▶", "#AFA2EC", "#1B1730", new Thickness(0));
        playButton.Width = 44;
        playButton.Height = 44;
        playButton.FontSize = 17;
        playButton.HorizontalContentAlignment = HorizontalAlignment.Center;
        playButton.Margin = new Thickness(6, 0, 6, 0);
        playButton.Template = MakeRoundTemplate();
        playButton.Click += delegate { TogglePlayback(); };
        playback.Children.Add(playButton);
        nextButton = MakeButton("⏭", "Transparent", "#DEDDE3", new Thickness(12, 7, 12, 7));
        nextButton.FontSize = 15;
        nextButton.Click += delegate { PlayNextManual(); };
        playback.Children.Add(nextButton);
        repeatButton = MakeButton("↻", "Transparent", "#898792", new Thickness(10, 5, 10, 5));
        repeatButton.FontSize = 18;
        repeatButton.Click += delegate
        {
            repeatMode = (repeatMode + 1) % 3;
            UpdateRepeatButton();
            UpdateNext();
        };
        playback.Children.Add(repeatButton);

        StackPanel volumeStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(volumeStack, 2);
        controls.Children.Add(volumeStack);
        eqButton = MakeButton("EQ", "#211F29", "#B0ADB9", new Thickness(11, 6, 11, 6));
        eqButton.FontSize = 10.5;
        eqButton.FontWeight = FontWeights.Bold;
        eqButton.Margin = new Thickness(0, 0, 18, 0);
        eqButton.VerticalAlignment = VerticalAlignment.Center;
        eqButton.Click += delegate { ToggleEqualizerPanel(); };
        lyricsButton = MakeButton("", "#211F29", "#B0ADB9", new Thickness(11, 6, 11, 6));
        lyricsButton.FontSize = 10.5;
        lyricsButton.FontWeight = FontWeights.Bold;
        lyricsButton.Margin = new Thickness(0, 0, 8, 0);
        lyricsButton.VerticalAlignment = VerticalAlignment.Center;
        lyricsButton.Click += delegate { ToggleLyrics(); };
        volumeStack.Children.Add(MakeSleepButton());
        volumeStack.Children.Add(lyricsButton);
        volumeStack.Children.Add(eqButton);
        volumeLabel = MakeText("", 9, "#827F8B", FontWeights.Bold);
        volumeLabel.VerticalAlignment = VerticalAlignment.Center;
        volumeLabel.Margin = new Thickness(0, 0, 7, 0);
        volumeStack.Children.Add(volumeLabel);
        volumeSlider = new Slider { Width = 110, Minimum = 0, Maximum = 1, Value = 0.75, VerticalAlignment = VerticalAlignment.Center, IsMoveToPointEnabled = true };
        volumeStack.Children.Add(volumeSlider);
        volumeText = MakeText("75%", 10, "#95939E", null);
        volumeText.Width = 36;
        volumeText.TextAlignment = TextAlignment.Right;
        volumeText.VerticalAlignment = VerticalAlignment.Center;
        volumeText.Margin = new Thickness(5, 0, 0, 0);
        volumeStack.Children.Add(volumeText);
        volumeSlider.ValueChanged += delegate
        {
            engine.Volume = (float)volumeSlider.Value;
            volumeText.Text = ((int)Math.Round(volumeSlider.Value * 100)).ToString(CultureInfo.InvariantCulture) + "%";
        };
    }

    private static ControlTemplate MakeRoundTemplate()
    {
        FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(22));
        FrameworkElementFactory presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        ControlTemplate template = new ControlTemplate(typeof(Button));
        template.VisualTree = border;
        Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.88));
        template.Triggers.Add(hover);
        return template;
    }

    // ───── Equalizer panel ─────

    // A floating card above the transport bar, opened with the EQ button (or Ctrl+E).
    private void BuildEqualizerPanel(Grid root)
    {
        eqPanel = new Border
        {
            Background = MakeBrush("#1F1D27"),
            BorderBrush = MakeBrush("#363440"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(20, 16, 20, 16),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 18, 120),
            Visibility = Visibility.Collapsed,
            Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 4, Opacity = 0.55, Color = Colors.Black }
        };
        Grid.SetRowSpan(eqPanel, 2);
        Grid.SetColumnSpan(eqPanel, 3);
        Panel.SetZIndex(eqPanel, 50);
        root.Children.Add(eqPanel);

        StackPanel stack = new StackPanel();
        eqPanel.Child = stack;

        DockPanel header = new DockPanel();
        StackPanel actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(actions, Dock.Right);
        eqToggleButton = MakeButton("", "#26223A", "#D4CCF5", new Thickness(11, 6, 11, 6));
        eqToggleButton.Click += delegate
        {
            eqEnabled = !eqEnabled;
            ApplyEqualizer();
        };
        eqPresetButton = MakeButton("", "#2A2835", "#DEDDE3", new Thickness(11, 6, 11, 6));
        eqPresetButton.Click += delegate { ShowPresetMenu(); };
        eqResetButton = MakeButton("", "#2A2835", "#B0ADB9", new Thickness(11, 6, 11, 6));
        eqResetButton.Click += delegate
        {
            eqPreamp = 0;
            SetEqPreset("flat", false);
        };
        eqCloseButton = MakeButton("✕", "Transparent", "#B0ADB9", new Thickness(9, 5, 9, 5));
        eqCloseButton.Click += delegate { eqPanel.Visibility = Visibility.Collapsed; UpdateEqualizerControls(); };
        foreach (Button action in new[] { eqToggleButton, eqPresetButton, eqResetButton, eqCloseButton })
        {
            action.FontSize = 11.5;
            action.Margin = new Thickness(6, 0, 0, 0);
            actions.Children.Add(action);
        }
        header.Children.Add(actions);
        StackPanel titles = new StackPanel { Margin = new Thickness(0, 0, 24, 0) };
        eqHeading = MakeText("", 11, "#9A8CD8", FontWeights.Bold);
        eqHint = MakeText("", 10.5, "#76737F", null);
        eqHint.Margin = new Thickness(0, 4, 0, 0);
        titles.Children.Add(eqHeading);
        titles.Children.Add(eqHint);
        header.Children.Add(titles);
        stack.Children.Add(header);

        // dB scale, preamp, a divider, then the ten bands.
        eqBands = new Grid { Margin = new Thickness(0, 16, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        eqBands.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        eqBands.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
        eqBands.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(19) });
        for (int i = 0; i < eqSliders.Length; i++) eqBands.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
        stack.Children.Add(eqBands);

        Grid scale = new Grid { Height = 150, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 22, 4, 0) };
        string[] marks = { "+12", "0", "−12" };
        VerticalAlignment[] places = { VerticalAlignment.Top, VerticalAlignment.Center, VerticalAlignment.Bottom };
        for (int i = 0; i < marks.Length; i++)
        {
            TextBlock mark = MakeText(marks[i], 9.5, "#63616C", null);
            mark.HorizontalAlignment = HorizontalAlignment.Right;
            mark.VerticalAlignment = places[i];
            mark.Margin = new Thickness(0, i == 0 ? -1 : 0, 0, i == 2 ? -1 : 0);
            scale.Children.Add(mark);
        }
        eqBands.Children.Add(scale);

        StackPanel preamp = MakeEqColumn("PRE", out eqPreampSlider, out eqPreampValue, out eqPreampLabel);
        Grid.SetColumn(preamp, 1);
        eqBands.Children.Add(preamp);
        eqPreampSlider.ValueChanged += delegate
        {
            if (updatingEq) return;
            eqPreamp = eqPreampSlider.Value;
            eqEnabled = true;
            ApplyEqualizer();
        };

        Border divider = new Border { Width = 1, Background = MakeBrush("#2B2837"), Margin = new Thickness(9, 22, 9, 26) };
        Grid.SetColumn(divider, 2);
        eqBands.Children.Add(divider);

        for (int i = 0; i < eqSliders.Length; i++)
        {
            TextBlock ignored;
            StackPanel band = MakeEqColumn(EqBandLabels[i], out eqSliders[i], out eqValueTexts[i], out ignored);
            Grid.SetColumn(band, 3 + i);
            eqBands.Children.Add(band);
            int index = i;
            eqSliders[i].ValueChanged += delegate
            {
                if (updatingEq) return;
                eqGains[index] = eqSliders[index].Value;
                eqPreset = "custom";
                eqEnabled = true;
                ApplyEqualizer();
            };
        }
    }

    private StackPanel MakeEqColumn(string label, out Slider slider, out TextBlock valueText, out TextBlock labelText)
    {
        StackPanel column = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        valueText = MakeText("0", 10, "#CAC9D1", FontWeights.SemiBold);
        valueText.Height = 22;
        valueText.HorizontalAlignment = HorizontalAlignment.Center;
        column.Children.Add(valueText);
        Slider bandSlider = new Slider
        {
            Style = (Style)Application.Current.FindResource("EqSlider"),
            Height = 150,
            Minimum = -12,
            Maximum = 12,
            SmallChange = 0.5,
            LargeChange = 3,
            TickFrequency = 0.5,
            IsSnapToTickEnabled = true,
            IsMoveToPointEnabled = true,
            HorizontalAlignment = HorizontalAlignment.Center,
            Cursor = Cursors.Hand
        };
        bandSlider.PreviewMouseWheel += delegate(object sender, MouseWheelEventArgs args)
        {
            bandSlider.Value += args.Delta > 0 ? 0.5 : -0.5;
            args.Handled = true;
        };
        bandSlider.MouseDoubleClick += delegate(object sender, MouseButtonEventArgs args)
        {
            bandSlider.Value = 0;
            args.Handled = true;
        };
        column.Children.Add(bandSlider);
        labelText = MakeText(label, 10, "#898792", null);
        labelText.HorizontalAlignment = HorizontalAlignment.Center;
        labelText.Margin = new Thickness(0, 8, 0, 0);
        column.Children.Add(labelText);
        slider = bandSlider;
        return column;
    }

    private void ToggleEqualizerPanel()
    {
        eqPanel.Visibility = eqPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        UpdateEqualizerControls();
    }

    private void ShowPresetMenu()
    {
        ContextMenu menu = new ContextMenu { PlacementTarget = eqPresetButton, Placement = PlacementMode.Bottom };
        foreach (string key in EqPresetKeys)
        {
            string preset = key;
            MenuItem item = new MenuItem { Header = (key == eqPreset ? "✓   " : "      ") + T("preset." + key) };
            item.Click += delegate { SetEqPreset(preset, true); };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void SetEqPreset(string key, bool turnOn)
    {
        double[] values;
        if (!EqPresets.TryGetValue(key, out values)) return;
        Array.Copy(values, eqGains, eqGains.Length);
        eqPreset = key;
        if (turnOn) eqEnabled = true;
        ApplyEqualizer();
    }

    // Sends the settings to the audio engine (takes effect within a few milliseconds) and refreshes the UI.
    private void ApplyEqualizer()
    {
        engine.Equalizer.Update(eqEnabled, eqPreamp, eqGains);
        UpdateEqualizerControls();
        UpdateNowPlaying();
        ScheduleSave();
    }

    private void UpdateEqualizerControls()
    {
        if (eqPanel == null) return;
        updatingEq = true;
        eqPreampSlider.Value = eqPreamp;
        SetDbText(eqPreampValue, eqPreamp);
        for (int i = 0; i < eqSliders.Length; i++)
        {
            eqSliders[i].Value = eqGains[i];
            SetDbText(eqValueTexts[i], eqGains[i]);
        }
        updatingEq = false;
        eqToggleButton.Content = T(eqEnabled ? "eqOn" : "eqOff");
        eqToggleButton.Background = MakeBrush(eqEnabled ? "#26223A" : "#2A2835");
        eqToggleButton.Foreground = MakeBrush(eqEnabled ? "#D4CCF5" : "#B0ADB9");
        eqPresetButton.Content = String.Format(T("eqPresetLabel"), T("preset." + eqPreset));
        eqBands.Opacity = eqEnabled ? 1 : 0.5;
        bool shaping = engine.Equalizer.IsActive;
        bool open = eqPanel.Visibility == Visibility.Visible;
        eqButton.Background = MakeBrush(shaping ? "#26223A" : open ? "#2A2835" : "#211F29");
        eqButton.Foreground = MakeBrush(shaping ? "#D4CCF5" : "#B0ADB9");
    }

    private static void SetDbText(TextBlock text, double value)
    {
        text.Text = value == 0 ? "0" : value.ToString("+0.0;−0.0", CultureInfo.InvariantCulture);
        text.Foreground = MakeBrush(value == 0 ? "#827F8B" : "#D4CCF5");
    }

    private static double ClampDb(double value)
    {
        if (Double.IsNaN(value)) return 0;
        return Math.Max(-12, Math.Min(12, Math.Round(value * 2) / 2));
    }

    private void ScheduleSave()
    {
        saveTimer.Stop();
        saveTimer.Start();
    }

    // ───── Settings page ─────

    private Grid settingsLayer;
    private ScrollViewer settingsScroll;
    private StackPanel settingsContent;
    private TextBlock settingsTitle;
    private Button settingsCloseButton;

    private bool IsSettingsOpen
    {
        get { return settingsLayer != null && settingsLayer.Visibility == Visibility.Visible; }
    }

    // A card over the whole window (⚙ button or Ctrl+,). Its rows are rebuilt whenever a setting changes,
    // so it always shows the current values.
    private void BuildSettingsLayer(Grid root)
    {
        settingsLayer = new Grid { Background = MakeBrush("#A8000000"), Visibility = Visibility.Collapsed };
        Grid.SetRowSpan(settingsLayer, 2);
        Grid.SetColumnSpan(settingsLayer, 3);
        Panel.SetZIndex(settingsLayer, 90);
        settingsLayer.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs args)
        {
            if (args.OriginalSource == settingsLayer) CloseSettings();
        };
        root.Children.Add(settingsLayer);

        Border card = new Border
        {
            MaxWidth = 720,
            Margin = new Thickness(40, 26, 40, 26),
            Background = MakeBrush("#1F1D27"),
            BorderBrush = MakeBrush("#363440"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            VerticalAlignment = VerticalAlignment.Center,
            Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 4, Opacity = 0.6, Color = Colors.Black }
        };
        settingsLayer.Children.Add(card);
        DockPanel dock = new DockPanel();
        card.Child = dock;

        DockPanel header = new DockPanel { Margin = new Thickness(24, 16, 14, 12) };
        DockPanel.SetDock(header, Dock.Top);
        settingsCloseButton = MakeButton("✕", "Transparent", "#B0ADB9", new Thickness(10, 5, 10, 5));
        settingsCloseButton.FontSize = 13;
        settingsCloseButton.Margin = new Thickness(0);
        settingsCloseButton.Click += delegate { CloseSettings(); };
        DockPanel.SetDock(settingsCloseButton, Dock.Right);
        header.Children.Add(settingsCloseButton);
        settingsTitle = MakeText("", 18, "#F2F2F4", FontWeights.SemiBold);
        settingsTitle.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(settingsTitle);
        dock.Children.Add(header);
        Border line = new Border { Height = 1, Background = MakeBrush("#2B2837") };
        DockPanel.SetDock(line, Dock.Top);
        dock.Children.Add(line);

        settingsScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(24, 0, 24, 20),
            Focusable = false
        };
        settingsContent = new StackPanel();
        settingsScroll.Content = settingsContent;
        dock.Children.Add(settingsScroll);
    }

    private void ShowSettings()
    {
        if (eqPanel.Visibility == Visibility.Visible) ToggleEqualizerPanel();
        settingsLayer.Visibility = Visibility.Visible;
        RefreshSettings();
        settingsScroll.ScrollToTop();
        settingsCloseButton.Focus();
    }

    private void CloseSettings()
    {
        settingsLayer.Visibility = Visibility.Collapsed;
        settingsContent.Children.Clear();
    }

    private void RefreshSettings()
    {
        if (!IsSettingsOpen) return;
        double offset = settingsScroll.VerticalOffset;
        settingsTitle.Text = T("settingsTitle");
        settingsCloseButton.ToolTip = T("eqClose");
        settingsContent.Children.Clear();
        BuildSettingsContent();
        settingsScroll.ScrollToVerticalOffset(offset);
    }

    private void BuildSettingsContent()
    {
        AddSettingsHeading(T("settingsGeneral"));
        AddSettingsRow(T("settingsLanguage"), T("settingsLanguageHint"),
            MakeChoice(new[] { "English", "Bahasa Indonesia" }, language == "en" ? 0 : 1, delegate(int index)
            {
                language = index == 0 ? "en" : "id";
                ApplyLanguage();
                SaveState();
            }));

        AddSettingsHeading(T("settingsLibrary"));
        if (libraryFolders.Count == 0) AddSettingsNote(T("settingsNoFolders"));
        foreach (string folder in libraryFolders.ToList())
        {
            string path = folder;
            int songs = allTracks.Count(track => IsInFolder(track.Path, path));
            bool present = Directory.Exists(path);
            Button open = MakeSettingsAction(T("settingsOpen"), false);
            SetActionEnabled(open, present);
            open.Click += delegate { OpenFolder(path); };
            Button remove = MakeSettingsAction(T("settingsRemove"), true);
            remove.Click += delegate { ConfirmRemoveFolder(path); };
            AddSettingsRow(path, String.Format(T("songCount"), songs) + (present ? "" : "  ·  " + T("settingsFolderMissing")),
                MakeActionGroup(open, remove));
        }
        Button add = MakeSettingsAction(T("settingsAddFolder"), false);
        add.Background = MakeBrush("#AFA2EC");
        add.Foreground = MakeBrush("#1B1730");
        add.FontWeight = FontWeights.SemiBold;
        add.Click += delegate { ChooseMusicFolder(); };
        Button rescan = MakeSettingsAction(T("settingsRescan"), false);
        SetActionEnabled(rescan, activeScans == 0 && libraryFolders.Count > 0);
        rescan.Click += delegate { RescanLibrary(); };
        AddSettingsRow(String.Format(T("settingsLibrarySummary"), allTracks.Count),
            T(activeScans > 0 ? "scanning" : "settingsRescanHint"), MakeActionGroup(add, rescan));

        AddOnlineSettings();

        AddSettingsHeading(T("settingsPlayback"));
        AddSettingsRow(T("settingsOutput"), T("outputTip"),
            MakeChoice(new[] { T("settingsShared"), T("settingsExclusive") }, exclusiveOutput ? 1 : 0, delegate(int index)
            {
                if ((index == 1) != exclusiveOutput) ToggleOutputMode();
            }));
        AddSettingsRow("ReplayGain", T("gainTip"),
            MakeChoice(new[] { T("settingsGainTrack"), T("settingsGainAlbum"), T("settingsOff") },
                replayGainMode == "album" ? 1 : replayGainMode == "off" ? 2 : 0, delegate(int index)
                {
                    SetReplayGainMode(index == 1 ? "album" : index == 2 ? "off" : "track");
                }));
        AddSettingsRow(T("settingsGapless"), T("gaplessTip"), MakeSwitch(gapless, delegate { ToggleGapless(); }));
        Button equalizer = MakeSettingsAction(T("settingsOpenEq"), false);
        equalizer.Click += delegate
        {
            CloseSettings();
            if (eqPanel.Visibility != Visibility.Visible) ToggleEqualizerPanel();
        };
        AddSettingsRow(T("settingsEq"), eqEnabled ? String.Format(T("settingsEqOn"), T("preset." + eqPreset)) : T("settingsOff"), equalizer);

        AddSettingsHeading("DISCORD");
        AddSettingsRow(T("discordShow"), DiscordStatusText(), MakeSwitch(discordEnabled, delegate
        {
            discordEnabled = !discordEnabled;
            ApplyDiscordSettings();
        }));
        AddSettingsRow(T("discordCovers"), T("settingsCoversHint"), MakeSwitch(discordCovers, delegate
        {
            discordCovers = !discordCovers;
            ApplyDiscordSettings();
        }));
        AddSettingsRow(T("settingsDiscordButtons"), T("settingsDiscordButtonsHint"), MakeSwitch(discordButtons, delegate
        {
            discordButtons = !discordButtons;
            ApplyDiscordSettings();
        }));
        AddSettingsRow(TJ("jamDiscordInvite"), TJ("jamDiscordInviteHint"),
            MakeChoice(new[] { T("settingsOff"), TJ("jamDiscordLink"), TJ("jamDiscordButton") }, discordJamInvite, delegate(int chosen)
            {
                discordJamInvite = chosen;
                ApplyDiscordSettings();
            }));
        bool customId = discordAppId != DefaultDiscordAppId;
        Button change = MakeSettingsAction(T("settingsChange"), false);
        change.Click += delegate { PromptDiscordAppId(); };
        Button builtIn = null;
        if (customId)
        {
            builtIn = MakeSettingsAction(T("settingsUseBuiltIn"), false);
            builtIn.Click += delegate
            {
                discordAppId = DefaultDiscordAppId;
                ApplyDiscordSettings();
            };
        }
        AddSettingsRow("Application ID",
            customId ? String.Format(T("settingsCustomId"), discordAppId) : String.Format(T("settingsBuiltInId"), DefaultDiscordAppId),
            MakeActionGroup(change, builtIn));

        AddSettingsHeading(T("settingsAbout"));
        Button site = null;
        if (AppInfo.ProjectUrl.Length > 0)
        {
            site = MakeSettingsAction("GitHub", false);
            site.Click += delegate { OpenUrl(AppInfo.ProjectUrl); };
        }
        AddSettingsRow("Graxify " + AppInfo.Version, T("settingsAboutHint"), site);
        Button data = MakeSettingsAction(T("settingsOpen"), false);
        data.Click += delegate
        {
            try { Directory.CreateDirectory(dataDirectory); }
            catch { }
            OpenFolder(dataDirectory);
        };
        AddSettingsRow(T(AppInfo.Portable ? "settingsDataPortable" : "settingsData"), dataDirectory, data);
    }

    private void AddSettingsHeading(string text)
    {
        TextBlock heading = MakeText(text, 10, "#76737F", FontWeights.Bold);
        heading.Margin = new Thickness(2, settingsContent.Children.Count == 0 ? 16 : 22, 0, 8);
        settingsContent.Children.Add(heading);
    }

    private void AddSettingsNote(string text)
    {
        TextBlock note = MakeText(text, 12, "#8E8C97", null);
        note.TextWrapping = TextWrapping.Wrap;
        note.Margin = new Thickness(2, 0, 0, 8);
        settingsContent.Children.Add(note);
    }

    // One setting: its name and a short explanation on the left, the control on the right.
    private void AddSettingsRow(string label, string description, UIElement control)
    {
        Border box = new Border
        {
            Background = MakeBrush("#262330"),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 6)
        };
        Grid row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        box.Child = row;
        StackPanel text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        TextBlock name = MakeText(label, 13, "#E9E9EC", null);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        if (label.Length > 40) name.ToolTip = label;
        text.Children.Add(name);
        if (!String.IsNullOrEmpty(description))
        {
            TextBlock detail = MakeText(description, 11, "#8E8C97", null);
            detail.TextWrapping = TextWrapping.Wrap;
            detail.Margin = new Thickness(0, 3, 0, 0);
            text.Children.Add(detail);
        }
        row.Children.Add(text);
        if (control != null)
        {
            FrameworkElement element = control as FrameworkElement;
            if (element != null)
            {
                element.VerticalAlignment = VerticalAlignment.Center;
                element.Margin = new Thickness(16, 0, 0, 0);
            }
            System.Windows.Automation.AutomationProperties.SetName(control, label);
            Grid.SetColumn(control, 1);
            row.Children.Add(control);
        }
        settingsContent.Children.Add(box);
    }

    // A row of option buttons; the chosen one is highlighted.
    private StackPanel MakeChoice(string[] labels, int selected, Action<int> choose)
    {
        StackPanel panel = new StackPanel { Orientation = Orientation.Horizontal };
        for (int i = 0; i < labels.Length; i++)
        {
            int index = i;
            bool chosen = i == selected;
            Button option = MakeButton(labels[i], chosen ? "#26223A" : "#302E39", chosen ? "#D4CCF5" : "#B0ADB9", new Thickness(11, 6, 11, 6));
            option.FontSize = 12;
            option.Margin = new Thickness(i == 0 ? 0 : 4, 0, 0, 0);
            if (chosen) option.FontWeight = FontWeights.SemiBold;
            option.Click += delegate { if (index != selected) choose(index); };
            panel.Children.Add(option);
        }
        return panel;
    }

    // An on/off switch.
    private Button MakeSwitch(bool on, Action toggle)
    {
        Button button = new Button
        {
            Width = 42,
            Height = 24,
            Padding = new Thickness(3),
            Background = MakeBrush(on ? "#AFA2EC" : "#3C3947"),
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            FocusVisualStyle = null,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Template = MakeFlatTemplate(typeof(Button), "#000000", 12),
            ToolTip = T(on ? "settingsOn" : "settingsOff"),
            Content = new Ellipse
            {
                Width = 18,
                Height = 18,
                Fill = MakeBrush(on ? "#1B1730" : "#D7D5DC"),
                HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left
            }
        };
        button.Click += delegate { toggle(); };
        return button;
    }

    private Button MakeSettingsAction(string text, bool danger)
    {
        Button button = MakeButton(text, "#302E39", danger ? "#F0A0A0" : "#DEDDE3", new Thickness(12, 6, 12, 6));
        button.FontSize = 12;
        button.Margin = new Thickness(0);
        return button;
    }

    private static void SetActionEnabled(Button button, bool enabled)
    {
        button.IsEnabled = enabled;
        button.Opacity = enabled ? 1 : 0.4;
    }

    private static StackPanel MakeActionGroup(params Button[] buttons)
    {
        StackPanel panel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (Button button in buttons)
        {
            if (button == null) continue;
            if (panel.Children.Count > 0) button.Margin = new Thickness(6, 0, 0, 0);
            panel.Children.Add(button);
        }
        return panel;
    }

    private void OpenFolder(string folder)
    {
        try { System.Diagnostics.Process.Start("explorer.exe", "\"" + folder + "\""); }
        catch (Exception ex) { ShowMessage(ex.Message); }
    }

    private static bool IsInFolder(string path, string folder)
    {
        if (String.IsNullOrEmpty(path) || String.IsNullOrEmpty(folder)) return false;
        string prefix = folder.TrimEnd('\\', '/') + "\\";
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private void ConfirmRemoveFolder(string folder)
    {
        ShowDialog(T("removeFolderTitle"), String.Format(T("removeFolderMessage"), folder), null, T("settingsRemove"), true,
            delegate { RemoveFolder(folder); });
    }

    // Takes a folder out of the library. The files are not touched; favorites and playlists keep their
    // entries, so the songs come back if the folder is added again.
    private void RemoveFolder(string folder)
    {
        if (!knownFolders.Remove(folder)) return;
        libraryFolders.RemoveAll(other => String.Equals(other, folder, StringComparison.OrdinalIgnoreCase));
        // Songs that also sit inside another library folder (a parent or a subfolder) stay.
        List<Track> removed = allTracks.Where(track => IsInFolder(track.Path, folder)
            && !libraryFolders.Any(other => IsInFolder(track.Path, other))).ToList();
        RemoveTracks(removed);
        SaveState();
        ShowMessage(String.Format(T("folderRemoved"), folder));
    }

    private void RemoveTracks(List<Track> removed)
    {
        if (removed.Count > 0)
        {
            HashSet<Track> gone = new HashSet<Track>(removed);
            allTracks.RemoveAll(gone.Contains);
            foreach (Track track in gone)
            {
                knownPaths.Remove(track.Path);
                Track mapped;
                if (trackByPath.TryGetValue(track.Path, out mapped) && mapped == track) trackByPath.Remove(track.Path);
            }
            queue.RemoveAll(gone.Contains);
            history.RemoveAll(gone.Contains);
            playbackList.RemoveAll(gone.Contains);
            shufflePlayed.ExceptWith(gone);
            if (plannedNext != null && gone.Contains(plannedNext)) plannedNext = null;
            RefreshTracks();
            UpdateNext(true);
        }
        RefreshSettings();
    }

    // Picks up new songs and forgets ones whose files were deleted. Folders that are offline (an unplugged
    // drive) are left alone so their songs are not lost.
    private void RescanLibrary()
    {
        if (activeScans > 0) return;
        List<Track> snapshot = allTracks.ToList();
        List<string> folders = libraryFolders.ToList();
        activeScans++;
        SetStatus("scanning", "");
        RefreshSettings();
        Thread worker = new Thread(delegate()
        {
            List<string> online = folders.Where(Directory.Exists).ToList();
            List<Track> gone = new List<Track>();
            foreach (Track track in snapshot)
            {
                try
                {
                    if (online.Any(folder => IsInFolder(track.Path, folder)) && !File.Exists(track.Path)) gone.Add(track);
                }
                catch
                {
                }
            }
            Dispatcher.BeginInvoke(new Action(delegate
            {
                activeScans--;
                RemoveTracks(gone);
                foreach (string folder in libraryFolders.ToArray()) ScanFolder(folder);
                if (libraryFolders.Count == 0) SetStatus("ready", "");
                RefreshSettings();
            }));
        });
        worker.IsBackground = true;
        worker.Start();
    }

    // ───── In-window dialog ─────

    private void BuildDialogLayer(Grid root)
    {
        dialogLayer = new Grid { Background = MakeBrush("#A8000000"), Visibility = Visibility.Collapsed };
        Grid.SetRowSpan(dialogLayer, 2);
        Grid.SetColumnSpan(dialogLayer, 3);
        Panel.SetZIndex(dialogLayer, 100);
        dialogLayer.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs args)
        {
            if (args.OriginalSource == dialogLayer) CloseDialog();
        };
        root.Children.Add(dialogLayer);

        Border card = new Border
        {
            Width = 400,
            Background = MakeBrush("#1F1D27"),
            BorderBrush = MakeBrush("#363440"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(22, 20, 22, 18),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 4, Opacity = 0.6, Color = Colors.Black }
        };
        dialogLayer.Children.Add(card);
        StackPanel stack = new StackPanel();
        card.Child = stack;
        dialogTitle = MakeText("", 16, "#F2F2F4", FontWeights.SemiBold);
        dialogTitle.TextWrapping = TextWrapping.Wrap;
        stack.Children.Add(dialogTitle);
        dialogMessage = MakeText("", 12, "#A6A4AD", null);
        dialogMessage.TextWrapping = TextWrapping.Wrap;
        dialogMessage.Margin = new Thickness(0, 8, 0, 0);
        stack.Children.Add(dialogMessage);
        dialogInput = new TextBox
        {
            Background = MakeBrush("#2A2835"),
            Foreground = MakeBrush("#E9E9EC"),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(10, 8, 10, 8),
            CaretBrush = AccentBrush,
            SelectionBrush = AccentBrush,
            FontSize = 13,
            Margin = new Thickness(0, 14, 0, 0)
        };
        dialogInput.TextChanged += delegate { UpdateDialogButton(); };
        stack.Children.Add(dialogInput);
        StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        dialogCancelButton = MakeButton("", "#2A2835", "#DEDDE3", new Thickness(16, 8, 16, 8));
        dialogCancelButton.Margin = new Thickness(0);
        dialogCancelButton.Click += delegate { CloseDialog(); };
        dialogConfirmButton = MakeButton("", "#AFA2EC", "#1B1730", new Thickness(16, 8, 16, 8));
        dialogConfirmButton.FontWeight = FontWeights.SemiBold;
        dialogConfirmButton.Margin = new Thickness(8, 0, 0, 0);
        dialogConfirmButton.Click += delegate { ConfirmDialog(); };
        buttons.Children.Add(dialogCancelButton);
        buttons.Children.Add(dialogConfirmButton);
        stack.Children.Add(buttons);
    }

    // Shows a small dialog inside the window. With input == null it is a yes/no question.
    private void ShowDialog(string title, string message, string input, string confirmText, bool danger, Action<string> action)
    {
        ShowDialog(title, message, input, confirmText, danger, action, null);
    }

    // validate (optional) decides whether the typed text can be confirmed.
    private void ShowDialog(string title, string message, string input, string confirmText, bool danger, Action<string> action, Func<string, bool> validate)
    {
        dialogValidator = validate;
        discordDialogOpen = false;
        dialogTitle.Text = title;
        dialogMessage.Text = message ?? "";
        dialogMessage.Visibility = String.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        dialogInput.Visibility = input == null ? Visibility.Collapsed : Visibility.Visible;
        dialogInput.Text = input ?? "";
        dialogCancelButton.Content = T("dialogCancel");
        dialogConfirmButton.Content = confirmText;
        dialogConfirmButton.Background = MakeBrush(danger ? "#E06C6C" : "#AFA2EC");
        dialogConfirmButton.Foreground = MakeBrush(danger ? "#1A0D0D" : "#1B1730");
        dialogAction = action;
        dialogLayer.Visibility = Visibility.Visible;
        UpdateDialogButton();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate
        {
            if (dialogInput.Visibility == Visibility.Visible)
            {
                dialogInput.Focus();
                dialogInput.SelectAll();
            }
            else
            {
                dialogConfirmButton.Focus();
            }
        }));
    }

    private void UpdateDialogButton()
    {
        string typed = dialogInput.Text.Trim();
        bool ready = dialogInput.Visibility != Visibility.Visible
            || (typed.Length > 0 && (dialogValidator == null || dialogValidator(typed)));
        dialogConfirmButton.IsEnabled = ready;
        dialogConfirmButton.Opacity = ready ? 1 : 0.45;
    }

    private void ConfirmDialog()
    {
        if (!dialogConfirmButton.IsEnabled) return;
        Action<string> action = dialogAction;
        string value = dialogInput.Text.Trim();
        CloseDialog();
        if (action != null) action(value);
    }

    private void CloseDialog()
    {
        dialogLayer.Visibility = Visibility.Collapsed;
        dialogAction = null;
        dialogValidator = null;
        discordDialogOpen = false;
    }

    private bool IsDialogOpen
    {
        get { return dialogLayer != null && dialogLayer.Visibility == Visibility.Visible; }
    }

    // ───── Playlists ─────

    private bool IsPlaylistMode()
    {
        return libraryMode == "Playlist" && currentPlaylist != null;
    }

    private List<Track> ResolvePlaylist(PlaylistData playlist)
    {
        List<Track> tracks = new List<Track>();
        foreach (string path in playlist.Paths)
        {
            Track track;
            if (trackByPath.TryGetValue(path, out track)) tracks.Add(track);
        }
        return tracks;
    }

    // Sidebar entries: one button per playlist. Songs and albums can be dropped on them.
    private void RebuildPlaylistButtons()
    {
        if (playlistPanel == null) return;
        playlistPanel.Children.Clear();
        if (playlists.Count == 0)
        {
            TextBlock hint = MakeText(T("noPlaylistsHint"), 11, "#6C6A76", null);
            hint.TextWrapping = TextWrapping.Wrap;
            hint.LineHeight = 17;
            hint.Margin = new Thickness(4, 0, 4, 0);
            playlistPanel.Children.Add(hint);
            Button create = MakeButton("+  " + T("menuNewPlaylist"), "#211F29", "#AFA2EC", new Thickness(10, 7, 10, 7));
            create.HorizontalContentAlignment = HorizontalAlignment.Left;
            create.FontSize = 12;
            create.Margin = new Thickness(0, 8, 0, 0);
            create.Click += delegate { PromptNewPlaylist(null); };
            playlistPanel.Children.Add(create);
            return;
        }
        foreach (PlaylistData playlist in playlists)
        {
            PlaylistData captured = playlist;
            bool active = IsPlaylistMode() && currentPlaylist == playlist;
            string background = active ? "#26223A" : "Transparent";
            Button button = MakeButton("", background, active ? "#D4CCF5" : "#DEDDE3", new Thickness(12, 8, 10, 8));
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Margin = new Thickness(0, 0, 0, 3);
            button.ToolTip = playlist.Name;
            System.Windows.Automation.AutomationProperties.SetName(button, "Playlist: " + playlist.Name);
            DockPanel row = new DockPanel();
            TextBlock count = MakeText(playlist.Paths.Count.ToString(CultureInfo.InvariantCulture), 10.5, active ? "#9A8CD8" : "#73717D", null);
            count.VerticalAlignment = VerticalAlignment.Center;
            count.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(count, Dock.Right);
            row.Children.Add(count);
            TextBlock name = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            name.Inlines.Add(PlaylistGlyph(playlist));
            name.Inlines.Add(new System.Windows.Documents.Run(playlist.Name));
            row.Children.Add(name);
            button.Content = row;
            button.Click += delegate { OpenPlaylist(captured); };
            button.ContextMenu = MakePlaylistMenu(captured);
            button.DragOver += delegate(object sender, DragEventArgs args)
            {
                bool accepts = GetDraggedTracks(args) != null || args.Data.GetDataPresent(DataFormats.FileDrop);
                args.Effects = accepts ? DragDropEffects.Copy : DragDropEffects.None;
                if (accepts) button.Background = MakeBrush("#312B47");
                args.Handled = true;
            };
            button.DragLeave += delegate { button.Background = MakeBrush(background); };
            button.Drop += delegate(object sender, DragEventArgs args)
            {
                args.Handled = true;
                button.Background = MakeBrush(background);
                List<Track> tracks = GetDraggedTracks(args);
                if (tracks != null)
                {
                    AddToPlaylist(captured, tracks.Select(t => t.Path));
                }
                else if (args.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    // Files from Explorer: add them to the playlist and make sure their folders are in the library.
                    List<string> songs = CollectDroppedAudio((string[])args.Data.GetData(DataFormats.FileDrop));
                    foreach (string folder in songs.Select(System.IO.Path.GetDirectoryName).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
                    {
                        if (!libraryFolders.Any(root => folder.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) || String.Equals(folder, root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
                            RegisterFolder(folder);
                    }
                    if (songs.Count > 0) AddToPlaylist(captured, songs);
                }
            };
            playlistPanel.Children.Add(button);
        }
    }

    private ContextMenu MakePlaylistMenu(PlaylistData playlist)
    {
        ContextMenu menu = new ContextMenu();
        MenuItem play = new MenuItem { Header = T("menuPlay") };
        play.Click += delegate { PlayPlaylist(playlist, false); };
        MenuItem shuffled = new MenuItem { Header = T("menuShufflePlaylist") };
        shuffled.Click += delegate { PlayPlaylist(playlist, true); };
        MenuItem download = new MenuItem { Header = TO("offMenuSavePlaylist") };
        download.Click += delegate { SaveOffline(ResolvePlaylist(playlist)); };
        MenuItem rename = new MenuItem { Header = T("menuRenamePlaylist") };
        rename.Click += delegate { RenamePlaylist(playlist); };
        MenuItem export = new MenuItem { Header = T("menuExportPlaylist") };
        export.Click += delegate { ExportPlaylist(playlist); };
        MenuItem delete = new MenuItem { Header = T("menuDeletePlaylist") };
        delete.Click += delegate { DeletePlaylist(playlist); };
        menu.Items.Add(play);
        menu.Items.Add(shuffled);
        menu.Items.Add(download);
        menu.Items.Add(new Separator());
        menu.Items.Add(rename);
        menu.Items.Add(export);
        menu.Items.Add(new Separator());
        menu.Items.Add(delete);
        return menu;
    }

    // Fills a "Add to playlist" submenu: every playlist, then "New playlist…".
    private void FillPlaylistMenu(MenuItem parent, Func<List<Track>> tracks)
    {
        parent.Items.Clear();
        foreach (PlaylistData playlist in playlists)
        {
            PlaylistData target = playlist;
            MenuItem item = new MenuItem { Header = playlist.Name };
            item.IsEnabled = !(IsPlaylistMode() && currentPlaylist == playlist);
            item.Click += delegate { AddToPlaylist(target, tracks().Select(t => t.Path)); };
            parent.Items.Add(item);
        }
        if (playlists.Count > 0) parent.Items.Add(new Separator());
        MenuItem create = new MenuItem { Header = T("menuNewPlaylistWith") };
        create.Click += delegate { PromptNewPlaylist(tracks()); };
        parent.Items.Add(create);
    }

    private void OpenPlaylist(PlaylistData playlist)
    {
        SetLibraryMode("Playlist", playlist);
    }

    private string UniquePlaylistName(string name, PlaylistData except)
    {
        string baseName = String.IsNullOrWhiteSpace(name) ? T("newPlaylistDefault") : name.Trim();
        string candidate = baseName;
        for (int number = 2; playlists.Any(p => p != except && String.Equals(p.Name, candidate, StringComparison.CurrentCultureIgnoreCase)); number++)
            candidate = baseName + " (" + number + ")";
        return candidate;
    }

    private PlaylistData CreatePlaylist(string name)
    {
        PlaylistData playlist = new PlaylistData
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = UniquePlaylistName(name, null),
            Paths = new List<string>()
        };
        playlists.Add(playlist);
        return playlist;
    }

    private void PromptNewPlaylist(List<Track> tracks)
    {
        string message = tracks != null && tracks.Count > 0 ? String.Format(T("newPlaylistWithSongs"), tracks.Count) : null;
        ShowDialog(T("newPlaylistTitle"), message, UniquePlaylistName(T("newPlaylistDefault"), null), T("dialogCreate"), false, delegate(string name)
        {
            PlaylistData playlist = CreatePlaylist(name);
            if (tracks != null && tracks.Count > 0)
            {
                AddToPlaylist(playlist, tracks.Select(t => t.Path));
            }
            else
            {
                SaveState();
                OpenPlaylist(playlist);
            }
        });
    }

    private void RenamePlaylist(PlaylistData playlist)
    {
        ShowDialog(T("renamePlaylistTitle"), null, playlist.Name, T("dialogSave"), false, delegate(string name)
        {
            playlist.Name = UniquePlaylistName(name, playlist);
            SaveState();
            if (IsCollab(playlist)) CollabRenamed(playlist);
            ApplyPageLanguage();
            RebuildPlaylistButtons();
        });
    }

    private void DeletePlaylist(PlaylistData playlist)
    {
        ShowDialog(T("deletePlaylistTitle"), String.Format(T("deletePlaylistMessage"), playlist.Name), null, T("dialogDelete"), true, delegate
        {
            playlists.Remove(playlist);
            if (IsCollab(playlist)) CollabRemoved(playlist);
            SaveState();
            if (currentPlaylist == playlist) SetLibraryMode("Library");
            else RebuildPlaylistButtons();
            ShowMessage(String.Format(T("playlistDeleted"), playlist.Name));
        });
    }

    private void PlayPlaylist(PlaylistData playlist, bool shuffled)
    {
        List<Track> tracks = ResolvePlaylist(playlist);
        if (tracks.Count == 0) return;
        // "Play" keeps the shuffle button as the user set it; only "Shuffle" changes it.
        if (shuffled) shuffle = true;
        SetToggleColor(shuffleButton, shuffle);
        StartPlayback(tracks, shuffle ? tracks[random.Next(tracks.Count)] : tracks[0]);
    }

    // Appends songs to a playlist, skipping ones that are already in it.
    private void AddToPlaylist(PlaylistData playlist, IEnumerable<string> paths)
    {
        HashSet<string> present = new HashSet<string>(playlist.Paths, StringComparer.OrdinalIgnoreCase);
        int added = 0;
        int skipped = 0;
        foreach (string path in paths)
        {
            if (present.Add(path))
            {
                playlist.Paths.Add(path);
                added++;
            }
            else
            {
                skipped++;
            }
        }
        SaveState();
        RebuildPlaylistButtons();
        if (currentPlaylist == playlist && IsPlaylistMode()) RefreshTracks();
        string message = String.Format(T("addedToPlaylist"), added, playlist.Name);
        if (skipped > 0) message += String.Format(T("alreadyInPlaylist"), skipped);
        ShowMessage(message);
    }

    // Moves (or inserts) songs so they sit before the song at "index" in the playlist's visible order.
    private void PlaceInPlaylist(PlaylistData playlist, List<Track> tracks, int index, bool moving)
    {
        List<string> arranged = ArrangePaths(playlist.Paths, OrderedTracks().Select(t => t.Path).ToList(), tracks.Select(t => t.Path).ToList(), index);
        int added = arranged.Count - playlist.Paths.Count;
        playlist.Paths = arranged;
        SaveState();
        RebuildPlaylistButtons();
        RefreshTracks();
        trackGrid.SelectedItems.Clear();
        foreach (Track track in tracks)
        {
            if (visibleTracks.Contains(track)) trackGrid.SelectedItems.Add(track);
        }
        if (!moving && added > 0) ShowMessage(String.Format(T("addedToPlaylist"), added, playlist.Name));
    }

    private void RemoveSelectedFromPlaylist()
    {
        if (!IsPlaylistMode()) return;
        List<Track> selection = SelectedTracks();
        if (selection.Count == 0) return;
        int position = OrderedTracks().IndexOf(selection[0]);
        HashSet<string> remove = new HashSet<string>(selection.Select(t => t.Path), StringComparer.OrdinalIgnoreCase);
        currentPlaylist.Paths.RemoveAll(remove.Contains);
        SaveState();
        RebuildPlaylistButtons();
        RefreshTracks();
        List<Track> remaining = OrderedTracks();
        if (remaining.Count > 0)
        {
            Track next = remaining[Math.Max(0, Math.Min(position, remaining.Count - 1))];
            trackGrid.SelectedItem = next;
            trackGrid.ScrollIntoView(next);
        }
        ShowMessage(String.Format(T("removedFromPlaylist"), selection.Count, currentPlaylist.Name));
    }

    // Returns the playlist's paths with "dropped" placed at position "index" of the visible order, right
    // after the visible song before that position (or at the very top). Songs already in the playlist are
    // moved, new ones are inserted, and entries that are not in the library keep their place.
    private static List<string> ArrangePaths(List<string> paths, List<string> visibleOrder, List<string> dropped, int index)
    {
        HashSet<string> droppedSet = new HashSet<string>(dropped, StringComparer.OrdinalIgnoreCase);
        string predecessor = null;
        for (int i = Math.Min(index, visibleOrder.Count) - 1; i >= 0; i--)
        {
            if (!droppedSet.Contains(visibleOrder[i]))
            {
                predecessor = visibleOrder[i];
                break;
            }
        }
        List<string> result = paths.Where(path => !droppedSet.Contains(path)).ToList();
        int insertAt = 0;
        if (predecessor != null)
        {
            int found = result.FindIndex(path => String.Equals(path, predecessor, StringComparison.OrdinalIgnoreCase));
            insertAt = found < 0 ? result.Count : found + 1;
        }
        result.InsertRange(insertAt, dropped.Distinct(StringComparer.OrdinalIgnoreCase));
        return result;
    }

    // Alt+Up / Alt+Down: moves the selected songs one place up or down in the playlist.
    private void MoveSelectionInPlaylist(int direction)
    {
        List<Track> selection = SelectedTracks();
        if (selection.Count == 0) return;
        List<Track> order = OrderedTracks();
        int first = order.IndexOf(selection[0]);
        int last = order.IndexOf(selection[selection.Count - 1]);
        if (direction < 0 && first <= 0) return;
        if (direction > 0 && last >= order.Count - 1) return;
        PlaceInPlaylist(currentPlaylist, selection, direction < 0 ? first - 1 : last + 2, true);
        trackGrid.ScrollIntoView(selection[direction < 0 ? 0 : selection.Count - 1]);
        trackGrid.UpdateLayout();
        DataGridRow row = trackGrid.ItemContainerGenerator.ContainerFromItem(selection[0]) as DataGridRow;
        if (row != null) row.Focus();
    }

    // Songs can only be arranged by dragging while the playlist is shown in its own order.
    private bool CanArrangePlaylist()
    {
        return IsPlaylistMode() && trackView.SortDescriptions.Count == 0 && String.IsNullOrWhiteSpace(searchBox.Text);
    }

    private void ExportPlaylist(PlaylistData playlist)
    {
        Microsoft.Win32.SaveFileDialog dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = SafeFileName(playlist.Name),
            DefaultExt = ".m3u8",
            Filter = T("playlistSaveFilter"),
            AddExtension = true
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            string file = dialog.FileName;
            string content = BuildPlaylistText(playlist.Paths, trackByPath, System.IO.Path.GetDirectoryName(file));
            Encoding encoding = new UTF8Encoding(false);
            if (String.Equals(System.IO.Path.GetExtension(file), ".m3u", StringComparison.OrdinalIgnoreCase) &&
                Encoding.Default.GetString(Encoding.Default.GetBytes(content)) == content)
                encoding = Encoding.Default;
            File.WriteAllText(file, content, encoding);
            ShowMessage(String.Format(T("playlistExported"), file));
        }
        catch (Exception ex)
        {
            ShowMessage(String.Format(T("playlistFileError"), ex.Message));
        }
    }

    // Extended M3U text. Songs inside the playlist's own folder are written relative,
    // so the folder can be moved or copied as a whole.
    private static string BuildPlaylistText(List<string> paths, Dictionary<string, Track> lookup, string folder)
    {
        string prefix = folder.TrimEnd('\\') + "\\";
        StringBuilder text = new StringBuilder("#EXTM3U\r\n");
        foreach (string path in paths)
        {
            Track track;
            if (lookup.TryGetValue(path, out track))
            {
                text.Append("#EXTINF:").Append(((int)Math.Round(track.DurationSeconds)).ToString(CultureInfo.InvariantCulture))
                    .Append(',').Append(track.Artist).Append(" - ").Append(track.Title).Append("\r\n");
            }
            text.Append(path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? path.Substring(prefix.Length) : path).Append("\r\n");
        }
        return text.ToString();
    }

    private static string SafeFileName(string name)
    {
        foreach (char bad in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(bad, '_');
        return name;
    }

    private void ImportPlaylists()
    {
        Microsoft.Win32.OpenFileDialog dialog = new Microsoft.Win32.OpenFileDialog { Filter = T("playlistOpenFilter"), Multiselect = true };
        if (dialog.ShowDialog(this) != true) return;
        PlaylistData last = null;
        foreach (string file in dialog.FileNames)
        {
            string type = System.IO.Path.GetExtension(file).ToLowerInvariant();
            if (type == ".csv" || type == ".txt") ImportSongList(file);
            else last = ImportPlaylistFile(file) ?? last;
        }
        if (last != null) OpenPlaylist(last);
    }

    // Reads an .m3u / .m3u8 file into a new playlist.
    private PlaylistData ImportPlaylistFile(string file)
    {
        List<string> entries = new List<string>();
        try
        {
            string folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(file));
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in ReadPlaylistText(file).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = raw.Trim().TrimStart('﻿');
                if (line.Length == 0 || line.StartsWith("#")) continue;
                string path = ResolvePlaylistEntry(line, folder);
                if (path != null && seen.Add(path)) entries.Add(path);
            }
        }
        catch (Exception ex)
        {
            ShowMessage(String.Format(T("playlistFileError"), ex.Message));
            return null;
        }
        PlaylistData playlist = CreatePlaylist(System.IO.Path.GetFileNameWithoutExtension(file));
        playlist.Paths.AddRange(entries);
        SaveState();
        RebuildPlaylistButtons();
        int missing = entries.Count(path => !trackByPath.ContainsKey(path));
        string message = String.Format(T("playlistImported"), playlist.Name, entries.Count - missing);
        if (missing > 0) message += String.Format(T("importMissing"), missing);
        ShowMessage(message);
        return playlist;
    }

    private static string ReadPlaylistText(string file)
    {
        byte[] bytes = File.ReadAllBytes(file);
        try
        {
            return new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Default.GetString(bytes);
        }
    }

    private static string ResolvePlaylistEntry(string line, string folder)
    {
        try
        {
            if (line.StartsWith(Track.ServerPrefix, StringComparison.Ordinal)) return line;
            if (line.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return new Uri(line).LocalPath;
            if (line.Contains("://")) return null;
            if (line.StartsWith("\\") && !line.StartsWith("\\\\")) line = System.IO.Path.GetPathRoot(folder) + line.TrimStart('\\');
            string path = System.IO.Path.IsPathRooted(line) ? line : System.IO.Path.Combine(folder, line);
            return System.IO.Path.GetFullPath(path);
        }
        catch
        {
            return null;
        }
    }

    // Audio files from dropped files and folders (folders are searched, in name order).
    private static List<string> CollectDroppedAudio(string[] paths)
    {
        List<string> files = new List<string>();
        foreach (string path in paths)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    files.AddRange(Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                        .Where(f => AudioExtensions.Contains(System.IO.Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                        .OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
                }
                else if (File.Exists(path) && AudioExtensions.Contains(System.IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                {
                    files.Add(System.IO.Path.GetFullPath(path));
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
        return files;
    }

    // ───── Dragging songs ─────

    private bool MovedEnough(Point position)
    {
        return Math.Abs(position.X - dragOrigin.X) >= SystemParameters.MinimumHorizontalDragDistance ||
               Math.Abs(position.Y - dragOrigin.Y) >= SystemParameters.MinimumVerticalDragDistance;
    }

    private void StartTrackDrag(DependencyObject source, List<Track> tracks)
    {
        DataObject data = new DataObject();
        data.SetData(TrackDragFormat, tracks);
        dragSourceElement = source;
        try
        {
            DragDrop.DoDragDrop(source, data, DragDropEffects.Copy | DragDropEffects.Move);
        }
        finally
        {
            dragSourceElement = null;
            HideDropLine();
            RebuildPlaylistButtons();
        }
    }

    private static List<Track> GetDraggedTracks(DragEventArgs args)
    {
        return args.Data.GetDataPresent(TrackDragFormat) ? args.Data.GetData(TrackDragFormat) as List<Track> : null;
    }

    // Where dropped songs would land in the open playlist (-1 when over the column header).
    private int PlaylistDropIndex(DragEventArgs args, out double lineY)
    {
        lineY = Double.NaN;
        int count = trackGrid.Items.Count;
        Point point = args.GetPosition(trackGrid);
        DataGridRow row = FindAncestor<DataGridRow>(trackGrid.InputHitTest(point) as DependencyObject);
        if (row != null)
        {
            int index = trackGrid.ItemContainerGenerator.IndexFromContainer(row);
            bool after = args.GetPosition(row).Y > row.ActualHeight / 2;
            lineY = row.TranslatePoint(new Point(0, after ? row.ActualHeight : 0), dropLayer).Y;
            return index < 0 ? count : index + (after ? 1 : 0);
        }
        if (point.Y < 40 && count > 0) return -1;
        DataGridRow last = count == 0 ? null : trackGrid.ItemContainerGenerator.ContainerFromIndex(count - 1) as DataGridRow;
        if (last != null && last.IsVisible) lineY = last.TranslatePoint(new Point(0, last.ActualHeight), dropLayer).Y;
        return count;
    }

    private void ShowDropLine(double y)
    {
        dropLine.Width = Math.Max(0, trackGrid.ActualWidth - 16);
        Canvas.SetLeft(dropLine, 8);
        Canvas.SetTop(dropLine, y - 1);
        dropLine.Visibility = Visibility.Visible;
    }

    private void HideDropLine()
    {
        if (dropLine != null) dropLine.Visibility = Visibility.Collapsed;
    }

    private void ScrollWhileDragging(Point point)
    {
        ScrollViewer scroller = FindDescendant<ScrollViewer>(trackGrid);
        if (scroller == null) return;
        if (point.Y < 56) scroller.LineUp();
        else if (point.Y > trackGrid.ActualHeight - 28) scroller.LineDown();
    }

    // ───── Text ─────

    private static Dictionary<string, Dictionary<string, string>> CreateTexts()
    {
        Dictionary<string, string> en = new Dictionary<string, string>
        {
            { "windowTitle", "Graxify · Music player" }, { "brandSubtitle", "TUNE IN, ZONE OUT" },
            { "sidebarHeading", "LIBRARY" }, { "library", "♫    All music" }, { "favorites", "♡    Favorites" },
            { "queueHeading", "QUEUE" }, { "queueEmpty", "Empty. Right-click songs and choose Play next or Add to queue." },
            { "queueMore", "+ {0} more" }, { "clearQueue", "✕  Clear queue" },
            { "audioHeading", "AUDIO" },
            { "outputShared", "Output · WASAPI shared" }, { "outputExclusive", "Output · WASAPI exclusive" },
            { "outputTip", "Exclusive mode sends audio straight to the sound card without Windows mixing (bit-perfect). Other apps go silent while Graxify plays." },
            { "gainOff", "ReplayGain · off" }, { "gainTrack", "ReplayGain · track" }, { "gainAlbum", "ReplayGain · album" },
            { "gainTip", "Evens out loudness between songs using REPLAYGAIN tags." },
            { "gaplessOn", "Gapless · on" }, { "gaplessOff", "Gapless · off" },
            { "gaplessTip", "Plays the next song with no silence in between (when sample rates match)." },
            { "discordOn", "Discord · on" }, { "discordOff", "Discord · off" }, { "discordSetup", "Discord · set up…" },
            { "discordWaiting", "Discord · waiting for Discord" }, { "discordRejected", "Discord · ID rejected" },
            { "discordTip", "Shows the song you are playing on your Discord profile (\"Listening to …\"), like Spotify. Click for options." },
            { "discordStatusOn", "Connected: your profile shows what you play" },
            { "discordStatusOff", "Turned off" },
            { "discordStatusSetup", "Needs a Discord Application ID" },
            { "discordStatusWaiting", "Waiting for the Discord desktop app" },
            { "discordStatusRejected", "Discord rejected this Application ID" },
            { "discordStatusError", "Connected, but Discord said: {0}" },
            { "discordShow", "Show what I'm playing on Discord" },
            { "discordCovers", "Album covers (automatic)" },
            { "discordAppIdMenu", "Application ID…" },
            { "discordPortal", "Open the Discord Developer Portal" },
            { "discordIdTitle", "Discord Application ID" },
            { "discordIdMessage", "Discord shows \"Listening to\" plus the name of a Discord application. Create one named Graxify in the Discord Developer Portal (New Application), then copy the Application ID from its General Information page. It is filled in here by itself." },
            { "discordIdMessageSetup", "One-time setup. The Discord Developer Portal just opened in your browser (sign in with your Discord account if asked):\n\n1.  Click New Application, name it Graxify, and click Create.\n2.  Click Copy under Application ID.\n3.  Come back here: the ID fills in by itself. Click Save." },
            { "discordIdSave", "Save" },
            { "discordSpotify", "Find on Spotify" }, { "discordYouTube", "Find on YouTube" },
            { "settingsTip", "Settings (Ctrl+,)" }, { "settingsTitle", "Settings" },
            { "settingsGeneral", "GENERAL" }, { "settingsLanguage", "Language" },
            { "settingsLanguageHint", "The language of menus and buttons." },
            { "settingsLibrary", "MUSIC FOLDERS" },
            { "settingsNoFolders", "No music folders yet. Add one to fill your library." },
            { "settingsFolderMissing", "folder not found" },
            { "settingsOpen", "Open" }, { "settingsRemove", "Remove" },
            { "settingsAddFolder", "+  Add folder" }, { "settingsRescan", "⟳  Rescan" },
            { "settingsLibrarySummary", "{0} songs in your library" },
            { "settingsRescanHint", "Rescan finds new songs and drops the ones whose files were deleted." },
            { "removeFolderTitle", "Remove this folder from the library?" },
            { "removeFolderMessage", "{0}\n\nIts songs leave the library. The files stay on your disk, and playlists and favorites keep them for when you add the folder again." },
            { "folderRemoved", "Folder removed from the library · {0}" },
            { "settingsPlayback", "PLAYBACK" }, { "settingsOutput", "Audio output" },
            { "settingsShared", "Shared" }, { "settingsExclusive", "Exclusive" },
            { "settingsGainTrack", "Track" }, { "settingsGainAlbum", "Album" },
            { "settingsOn", "On" }, { "settingsOff", "Off" },
            { "settingsGapless", "Gapless playback" }, { "settingsEq", "Equalizer" }, { "settingsEqOn", "On · {0}" },
            { "settingsOpenEq", "Open equalizer" },
            { "settingsCoversHint", "Finds the album cover online. A cover that only exists inside your files is uploaded once to freeimage.host so Discord can show it (anyone with the link can see it)." },
            { "settingsDiscordButtons", "\"Find on Spotify / YouTube\" buttons" },
            { "settingsDiscordButtonsHint", "Buttons under your status that search for the song. Other people see them; you don't." },
            { "settingsChange", "Change…" }, { "settingsUseBuiltIn", "Use built-in" },
            { "settingsBuiltInId", "Built-in Graxify app ({0}): shows as \"Listening to Graxify\"." },
            { "settingsCustomId", "Your own Discord application: {0}" },
            { "settingsAbout", "ABOUT" },
            { "settingsAboutHint", "Free, open-source music player for Windows (MIT License). Audio by NAudio. Not affiliated with Discord." },
            { "settingsData", "Settings & data folder" }, { "settingsDataPortable", "Settings & data folder (portable)" },
            { "addFolder", "+   Add music folder" }, { "switchLanguage", "Language · English" },
            { "viewAlbums", "▦  Albums" }, { "viewTracks", "☰  Songs" },
            { "artistsHeading", "ARTISTS" }, { "albumsHeading", "ALBUMS & SINGLES" }, { "albumCount", "{0} albums" },
            { "allArtistsName", "All artists" }, { "allArtistsDetail", "{0} artists · {1} songs" },
            { "artistDetail", "{0} albums · {1} songs" }, { "artistDetailOne", "1 album · {1} songs" },
            { "kindAlbum", "ALBUM" }, { "kindSingle", "SINGLE" }, { "albumDetail", "{0} songs · {1}" }, { "singleDetail", "1 song · {0}" },
            { "playAlbum", "▶  Play" }, { "shuffleAlbum", "⤮  Shuffle" }, { "backToAlbums", "←  All albums" },
            { "playAlbumTip", "Play this album" }, { "menuPlayAlbum", "Play album" }, { "menuOpenAlbum", "Show songs" },
            { "searchHint", "Search music..." }, { "searchTooltip", "Search by title, artist, album, or genre (Ctrl+F)" },
            { "tracksHeading", "TRACKS" }, { "nowPlayingHeading", "NOW PLAYING" }, { "artLabel", "NO COVER" },
            { "upNextHeading", "UP NEXT" }, { "nothingPlaying", "Nothing playing" },
            { "chooseTrack", "Double-click a song to play" }, { "queueWaiting", "—" },
            { "queueComplete", "End of list" }, { "addFavorite", "♡   Add to favorites" },
            { "inFavorites", "♥   In favorites" }, { "titleColumn", "TITLE" }, { "artistColumn", "ARTIST" },
            { "albumColumn", "ALBUM" }, { "yearColumn", "YEAR" }, { "formatColumn", "FORMAT" }, { "timeColumn", "TIME" },
            { "artistHeading", "ALBUM ARTIST" }, { "albumHeading", "ALBUM" },
            { "allArtists", "All artists ({0})" }, { "allAlbums", "All albums ({0})" },
            { "noSongsTitle", "Your library is empty" },
            { "noSongsHint", "Choose Add music folder to find your songs." }, { "noFavoritesTitle", "No favorites yet" },
            { "noFavoritesHint", "Use the heart button on a song to save it here." },
            { "noResultsTitle", "No matching songs" }, { "noResultsHint", "Try a different title, artist, or album." },
            { "emptySummary", "Add a folder to get started" }, { "librarySummary", "{0} songs · {1} albums · {2}" },
            { "favoritesPage", "Favorites" }, { "libraryPage", "Music library" }, { "collection", "YOUR COLLECTION" },
            { "favoritesEyebrow", "YOUR FAVORITES" }, { "ready", "Ready" },
            { "scanning", "Scanning music folder..." }, { "folderStatus", "Library updated · {0}" },
            { "scanError", "Could not scan music folder · {0}" },
            { "playing", "Playing · {0}" }, { "paused", "Paused" }, { "stopped", "Playback finished" },
            { "fileMissing", "File not found · {0}" }, { "playbackFailure", "Playback failed · {0}" },
            { "loadError", "The saved library settings could not be read. Details: {0}" },
            { "saveError", "Could not save library settings: {0}" }, { "folderUnavailable", "Folder is unavailable: {0}" },
            { "exclusiveFallback", "Exclusive mode unavailable for this format, using shared" },
            { "gainApplied", "ReplayGain {0} dB" }, { "gainNone", "ReplayGain · no tags" }, { "gainDisabled", "ReplayGain · off" },
            { "unknownArtist", "Unknown artist" }, { "unknownAlbum", "Unknown album" },
            { "miniTitle", "GRAXIFY" }, { "miniReady", "Ready when you are" },
            { "playTip", "Play or pause (Space)" }, { "folderTip", "Add a music folder (Ctrl+O)" },
            { "trackTip", "Double-click to play · right-click for more" }, { "languageTip", "Change interface language" },
            { "shuffleTip", "Shuffle" }, { "previousTip", "Previous (Ctrl+Left)" }, { "nextTip", "Next (Ctrl+Right)" },
            { "repeatOff", "Repeat: off" }, { "repeatAll", "Repeat: all" }, { "repeatOne", "Repeat: this song" },
            { "volumeTip", "Volume" },
            { "menuPlay", "Play" }, { "menuPlayNext", "Play next" }, { "menuQueue", "Add to queue" },
            { "menuFavorite", "Add / remove favorite" }, { "menuOpenFolder", "Open file location" },
            { "folderDialog", "Choose a folder containing your music" }, { "songCount", "{0} songs" }, { "zeroSongs", "0 songs" },
            { "plainStatus", "{0}" },
            { "playlistsHeading", "PLAYLISTS" }, { "newPlaylistTip", "New playlist or import (Ctrl+N)" },
            { "menuNewPlaylist", "New playlist…" }, { "menuImportPlaylist", "Import a file (.m3u, .csv, .txt)…" },
            { "menuImportLink", "Import from Spotify, YouTube, Apple Music…" },
            { "importLinkTitle", "Import a playlist" },
            { "importLinkMessage", "Paste the link of a public playlist or album from Spotify, YouTube / YouTube Music or Apple Music. Each song is found on this PC or on YouTube Music. Spotify links give the first 100 songs; for longer playlists, export a CSV (for example with TuneMyMusic or Exportify) and import the file." },
            { "importLinkConfirm", "Import" }, { "importReading", "Reading the playlist…" },
            { "importProgress", "Finding the songs of {0} · {1} of {2}" }, { "importBusy", "A playlist is still being imported" },
            { "importDone", "Playlist imported · {0} · {1} of {2} songs found" }, { "importNotFound", " · {0} could not be found" },
            { "importNothing", "None of the songs could be found" }, { "importDefaultName", "Imported playlist" },
            { "menuImportHistory", "Import listening history…" },
            { "historyOpenFilter", "Listening history (Spotify, YouTube Music, Apple Music)|*.json;*.html;*.csv;*.zip|All files|*.*" },
            { "historyReading", "Reading your listening history…" },
            { "historyNothing", "No songs were found in these files. Pick the files from Spotify (StreamingHistory / Streaming_History_Audio .json), Google Takeout (watch-history .json or .html) or Apple (Play History Daily Tracks .csv), or the .zip itself" },
            { "historyPlaylistName", "Most played" },
            { "historyDone", "Listening history imported · {0} songs in Most played · {1} added to Recently played" },
            { "importNotPlaylist", "That link is not a playlist Graxify can read" },
            { "importPrivate", "That playlist is private or no longer exists" },
            { "noPlaylistsHint", "No playlists yet. Press + to make one, or right-click songs → Add to playlist." },
            { "playlistEyebrow", "PLAYLIST" }, { "playlistSummary", "{0} songs · {1}" }, { "playlistMissing", " · {0} not in library" },
            { "renamePlaylist", "Rename" }, { "exportPlaylist", "Export .m3u8" }, { "deletePlaylist", "Delete" },
            { "menuShufflePlaylist", "Shuffle play" }, { "menuRenamePlaylist", "Rename…" },
            { "menuExportPlaylist", "Export as .m3u8…" }, { "menuDeletePlaylist", "Delete playlist" },
            { "menuAddToPlaylist", "Add to playlist" }, { "menuNewPlaylistWith", "+  New playlist…" },
            { "menuRemoveFromPlaylist", "Remove from playlist" },
            { "newPlaylistTitle", "New playlist" }, { "newPlaylistDefault", "New playlist" },
            { "newPlaylistWithSongs", "The {0} selected songs will be added to it." },
            { "renamePlaylistTitle", "Rename playlist" }, { "deletePlaylistTitle", "Delete this playlist?" },
            { "deletePlaylistMessage", "“{0}” will be deleted. Your music files are not touched." },
            { "dialogCancel", "Cancel" }, { "dialogCreate", "Create" }, { "dialogSave", "Save" }, { "dialogDelete", "Delete" },
            { "addedToPlaylist", "Added {0} songs to {1}" }, { "alreadyInPlaylist", " · {0} were already there" },
            { "removedFromPlaylist", "Removed {0} songs from {1}" }, { "playlistDeleted", "Playlist deleted · {0}" },
            { "addedToFavorites", "Added {0} songs to favorites" },
            { "playlistExported", "Playlist exported · {0}" }, { "playlistImported", "Playlist imported · {0} · {1} songs" },
            { "importMissing", " · {0} are not in your library yet (add their folder to play them)" },
            { "playlistFileError", "Could not read or write the playlist · {0}" },
            { "playlistSaveFilter", "M3U8 playlist (*.m3u8)|*.m3u8|M3U playlist (*.m3u)|*.m3u" },
            { "playlistOpenFilter", "Playlists and song lists (*.m3u;*.m3u8;*.csv;*.txt)|*.m3u;*.m3u8;*.csv;*.txt" },
            { "noPlaylistSongsTitle", "This playlist is empty" },
            { "noPlaylistSongsHint", "Right-click songs or albums and choose Add to playlist, or drag them onto the playlist's name on the left." },
            { "playlistNotFoundTitle", "These songs are not in your library" },
            { "playlistNotFoundHint", "Add the folder that contains them with Add music folder." },
            { "playlistTrackTip", "Double-click to play · drag to reorder · Delete removes from the playlist" },
            { "eqTip", "Equalizer (Ctrl+E)" }, { "eqHeading", "EQUALIZER" },
            { "eqHint", "Double-click a slider to reset it · scroll for fine steps" },
            { "eqOn", "●  On" }, { "eqOff", "○  Off" }, { "eqToggleTip", "Turn the equalizer on or off" },
            { "eqPresetLabel", "Preset · {0}   ▾" }, { "eqReset", "Reset" }, { "eqClose", "Close (Esc)" },
            { "eqPreampTip", "Preamp lowers or raises everything. Lower it if boosted bands sound distorted." },
            { "preset.flat", "Flat" }, { "preset.custom", "Custom" }, { "preset.bassBoost", "Bass boost" },
            { "preset.bassCut", "Less bass" }, { "preset.trebleBoost", "Treble boost" }, { "preset.trebleCut", "Less treble" },
            { "preset.rock", "Rock" }, { "preset.pop", "Pop" }, { "preset.jazz", "Jazz" }, { "preset.classical", "Classical" },
            { "preset.electronic", "Electronic" }, { "preset.hiphop", "Hip-hop" }, { "preset.vocal", "Vocal" },
            { "preset.acoustic", "Acoustic" }, { "preset.loudness", "Loudness" }
        };
        Dictionary<string, string> id = new Dictionary<string, string>
        {
            { "windowTitle", "Graxify · Pemutar musik" }, { "brandSubtitle", "TUNE IN, ZONE OUT" },
            { "sidebarHeading", "PUSTAKA" }, { "library", "♫    Semua musik" }, { "favorites", "♡    Favorit" },
            { "queueHeading", "ANTREAN" }, { "queueEmpty", "Kosong. Klik kanan lagu lalu pilih Putar berikutnya atau Tambahkan ke antrean." },
            { "queueMore", "+ {0} lagi" }, { "clearQueue", "✕  Kosongkan antrean" },
            { "audioHeading", "AUDIO" },
            { "outputShared", "Output · WASAPI bersama" }, { "outputExclusive", "Output · WASAPI eksklusif" },
            { "outputTip", "Mode eksklusif mengirim audio langsung ke kartu suara tanpa mixer Windows (bit-perfect). Aplikasi lain tidak bersuara selama Graxify memutar." },
            { "gainOff", "ReplayGain · mati" }, { "gainTrack", "ReplayGain · per lagu" }, { "gainAlbum", "ReplayGain · per album" },
            { "gainTip", "Menyamakan kerasnya suara antar lagu memakai tag REPLAYGAIN." },
            { "gaplessOn", "Gapless · aktif" }, { "gaplessOff", "Gapless · mati" },
            { "gaplessTip", "Memutar lagu berikutnya tanpa jeda hening (jika sample rate sama)." },
            { "discordOn", "Discord · aktif" }, { "discordOff", "Discord · mati" }, { "discordSetup", "Discord · atur dulu…" },
            { "discordWaiting", "Discord · menunggu Discord" }, { "discordRejected", "Discord · ID ditolak" },
            { "discordTip", "Menampilkan lagu yang sedang diputar di profil Discord (\"Listening to …\"), seperti Spotify. Klik untuk pengaturan." },
            { "discordStatusOn", "Terhubung: profilmu menampilkan lagu yang diputar" },
            { "discordStatusOff", "Dimatikan" },
            { "discordStatusSetup", "Perlu Application ID Discord" },
            { "discordStatusWaiting", "Menunggu aplikasi Discord desktop" },
            { "discordStatusRejected", "Discord menolak Application ID ini" },
            { "discordStatusError", "Terhubung, tapi Discord bilang: {0}" },
            { "discordShow", "Tampilkan lagu di Discord" },
            { "discordCovers", "Cover album (otomatis)" },
            { "discordAppIdMenu", "Application ID…" },
            { "discordPortal", "Buka Discord Developer Portal" },
            { "discordIdTitle", "Application ID Discord" },
            { "discordIdMessage", "Discord menampilkan \"Listening to\" ditambah nama aplikasi Discord. Buat aplikasi bernama Graxify di Discord Developer Portal (New Application), lalu salin Application ID dari halaman General Information. ID-nya akan terisi sendiri di sini." },
            { "discordIdMessageSetup", "Setup sekali saja. Discord Developer Portal baru saja terbuka di browser (login dengan akun Discord-mu kalau diminta):\n\n1.  Klik New Application, beri nama Graxify, lalu Create.\n2.  Klik Copy di bawah Application ID.\n3.  Kembali ke sini: ID-nya terisi sendiri. Klik Simpan." },
            { "discordIdSave", "Simpan" },
            { "discordSpotify", "Cari di Spotify" }, { "discordYouTube", "Cari di YouTube" },
            { "settingsTip", "Pengaturan (Ctrl+,)" }, { "settingsTitle", "Pengaturan" },
            { "settingsGeneral", "UMUM" }, { "settingsLanguage", "Bahasa" },
            { "settingsLanguageHint", "Bahasa untuk menu dan tombol." },
            { "settingsLibrary", "FOLDER MUSIK" },
            { "settingsNoFolders", "Belum ada folder musik. Tambahkan satu untuk mengisi pustaka." },
            { "settingsFolderMissing", "folder tidak ditemukan" },
            { "settingsOpen", "Buka" }, { "settingsRemove", "Hapus" },
            { "settingsAddFolder", "+  Tambah folder" }, { "settingsRescan", "⟳  Pindai ulang" },
            { "settingsLibrarySummary", "{0} lagu di pustaka" },
            { "settingsRescanHint", "Pindai ulang menemukan lagu baru dan membuang lagu yang file-nya sudah dihapus." },
            { "removeFolderTitle", "Hapus folder ini dari pustaka?" },
            { "removeFolderMessage", "{0}\n\nLagu-lagunya keluar dari pustaka. File-nya tetap ada di disk, dan playlist serta favorit tetap menyimpannya kalau folder ini ditambahkan lagi." },
            { "folderRemoved", "Folder dihapus dari pustaka · {0}" },
            { "settingsPlayback", "PEMUTARAN" }, { "settingsOutput", "Output audio" },
            { "settingsShared", "Bersama" }, { "settingsExclusive", "Eksklusif" },
            { "settingsGainTrack", "Per lagu" }, { "settingsGainAlbum", "Per album" },
            { "settingsOn", "Aktif" }, { "settingsOff", "Mati" },
            { "settingsGapless", "Pemutaran gapless" }, { "settingsEq", "Equalizer" }, { "settingsEqOn", "Aktif · {0}" },
            { "settingsOpenEq", "Buka equalizer" },
            { "settingsCoversHint", "Mencari cover album secara online. Cover yang hanya ada di dalam file diunggah sekali ke freeimage.host agar bisa tampil di Discord (bisa dilihat siapa pun yang punya link-nya)." },
            { "settingsDiscordButtons", "Tombol \"Cari di Spotify / YouTube\"" },
            { "settingsDiscordButtonsHint", "Tombol di bawah status yang mencari lagu tersebut. Orang lain bisa melihatnya; kamu sendiri tidak." },
            { "settingsChange", "Ganti…" }, { "settingsUseBuiltIn", "Pakai bawaan" },
            { "settingsBuiltInId", "Aplikasi Graxify bawaan ({0}): tampil sebagai \"Listening to Graxify\"." },
            { "settingsCustomId", "Aplikasi Discord milikmu: {0}" },
            { "settingsAbout", "TENTANG" },
            { "settingsAboutHint", "Pemutar musik gratis dan open source untuk Windows (Lisensi MIT). Audio memakai NAudio. Tidak berafiliasi dengan Discord." },
            { "settingsData", "Folder pengaturan & data" }, { "settingsDataPortable", "Folder pengaturan & data (portable)" },
            { "addFolder", "+   Tambahkan folder musik" }, { "switchLanguage", "Bahasa · Indonesia" },
            { "viewAlbums", "▦  Album" }, { "viewTracks", "☰  Lagu" },
            { "artistsHeading", "ARTIS" }, { "albumsHeading", "ALBUM & SINGLE" }, { "albumCount", "{0} album" },
            { "allArtistsName", "Semua artis" }, { "allArtistsDetail", "{0} artis · {1} lagu" },
            { "artistDetail", "{0} album · {1} lagu" }, { "artistDetailOne", "1 album · {1} lagu" },
            { "kindAlbum", "ALBUM" }, { "kindSingle", "SINGLE" }, { "albumDetail", "{0} lagu · {1}" }, { "singleDetail", "1 lagu · {0}" },
            { "playAlbum", "▶  Putar" }, { "shuffleAlbum", "⤮  Acak" }, { "backToAlbums", "←  Semua album" },
            { "playAlbumTip", "Putar album ini" }, { "menuPlayAlbum", "Putar album" }, { "menuOpenAlbum", "Lihat daftar lagu" },
            { "searchHint", "Cari musik..." }, { "searchTooltip", "Cari judul, artis, album, atau genre (Ctrl+F)" },
            { "tracksHeading", "LAGU" }, { "nowPlayingHeading", "SEDANG DIPUTAR" }, { "artLabel", "TANPA COVER" },
            { "upNextHeading", "BERIKUTNYA" }, { "nothingPlaying", "Belum ada lagu" },
            { "chooseTrack", "Klik dua kali lagu untuk memutar" }, { "queueWaiting", "—" },
            { "queueComplete", "Akhir daftar" }, { "addFavorite", "♡   Tambahkan ke favorit" },
            { "inFavorites", "♥   Ada di favorit" }, { "titleColumn", "JUDUL" }, { "artistColumn", "ARTIS" },
            { "albumColumn", "ALBUM" }, { "yearColumn", "TAHUN" }, { "formatColumn", "FORMAT" }, { "timeColumn", "DURASI" },
            { "artistHeading", "ARTIS ALBUM" }, { "albumHeading", "ALBUM" },
            { "allArtists", "Semua artis ({0})" }, { "allAlbums", "Semua album ({0})" },
            { "noSongsTitle", "Pustaka musik masih kosong" },
            { "noSongsHint", "Pilih Tambahkan folder musik untuk mencari lagu." }, { "noFavoritesTitle", "Belum ada lagu favorit" },
            { "noFavoritesHint", "Tekan ikon hati pada lagu untuk menyimpannya di sini." },
            { "noResultsTitle", "Lagu tidak ditemukan" }, { "noResultsHint", "Coba judul, artis, atau album lain." },
            { "emptySummary", "Tambahkan folder untuk mulai mendengarkan" }, { "librarySummary", "{0} lagu · {1} album · {2}" },
            { "favoritesPage", "Favorit" }, { "libraryPage", "Pustaka musik" }, { "collection", "KOLEKSI MUSIK" },
            { "favoritesEyebrow", "LAGU FAVORIT" }, { "ready", "Siap" },
            { "scanning", "Memindai folder musik..." }, { "folderStatus", "Pustaka diperbarui · {0}" },
            { "scanError", "Folder musik gagal dipindai · {0}" },
            { "playing", "Memutar · {0}" }, { "paused", "Dijeda" }, { "stopped", "Pemutaran selesai" },
            { "fileMissing", "File tidak ditemukan · {0}" }, { "playbackFailure", "Gagal memutar · {0}" },
            { "loadError", "Pengaturan pustaka tersimpan tidak dapat dibaca. Detail: {0}" },
            { "saveError", "Pengaturan pustaka tidak dapat disimpan: {0}" }, { "folderUnavailable", "Folder tidak tersedia: {0}" },
            { "exclusiveFallback", "Mode eksklusif tidak tersedia untuk format ini, memakai mode bersama" },
            { "gainApplied", "ReplayGain {0} dB" }, { "gainNone", "ReplayGain · tidak ada tag" }, { "gainDisabled", "ReplayGain · mati" },
            { "unknownArtist", "Artis tidak diketahui" }, { "unknownAlbum", "Album tidak diketahui" },
            { "miniTitle", "GRAXIFY" }, { "miniReady", "Siap memutar musik" },
            { "playTip", "Putar atau jeda (Spasi)" }, { "folderTip", "Tambahkan folder musik (Ctrl+O)" },
            { "trackTip", "Klik dua kali untuk memutar · klik kanan untuk opsi lain" }, { "languageTip", "Ganti bahasa antarmuka" },
            { "shuffleTip", "Acak urutan" }, { "previousTip", "Sebelumnya (Ctrl+Kiri)" }, { "nextTip", "Berikutnya (Ctrl+Kanan)" },
            { "repeatOff", "Ulangi: mati" }, { "repeatAll", "Ulangi: semua" }, { "repeatOne", "Ulangi: lagu ini" },
            { "volumeTip", "Volume" },
            { "menuPlay", "Putar" }, { "menuPlayNext", "Putar berikutnya" }, { "menuQueue", "Tambahkan ke antrean" },
            { "menuFavorite", "Tambah / hapus favorit" }, { "menuOpenFolder", "Buka lokasi file" },
            { "folderDialog", "Pilih folder yang berisi musik Anda" }, { "songCount", "{0} lagu" }, { "zeroSongs", "0 lagu" },
            { "plainStatus", "{0}" },
            { "playlistsHeading", "PLAYLIST" }, { "newPlaylistTip", "Playlist baru atau impor (Ctrl+N)" },
            { "menuNewPlaylist", "Playlist baru…" }, { "menuImportPlaylist", "Impor file (.m3u, .csv, .txt)…" },
            { "menuImportLink", "Impor dari Spotify, YouTube, Apple Music…" },
            { "importLinkTitle", "Impor playlist" },
            { "importLinkMessage", "Tempel link playlist atau album publik dari Spotify, YouTube / YouTube Music, atau Apple Music. Tiap lagu dicari di PC ini atau di YouTube Music. Link Spotify memberi 100 lagu pertama; untuk playlist yang lebih panjang, ekspor CSV (misalnya lewat TuneMyMusic atau Exportify) lalu impor filenya." },
            { "importLinkConfirm", "Impor" }, { "importReading", "Membaca playlist…" },
            { "importProgress", "Mencari lagu {0} · {1} dari {2}" }, { "importBusy", "Masih ada playlist yang sedang diimpor" },
            { "importDone", "Playlist diimpor · {0} · {1} dari {2} lagu ditemukan" }, { "importNotFound", " · {0} tidak ditemukan" },
            { "importNothing", "Tidak ada lagu yang ditemukan" }, { "importDefaultName", "Playlist impor" },
            { "menuImportHistory", "Impor riwayat dengar…" },
            { "historyOpenFilter", "Riwayat dengar (Spotify, YouTube Music, Apple Music)|*.json;*.html;*.csv;*.zip|Semua file|*.*" },
            { "historyReading", "Membaca riwayat dengar…" },
            { "historyNothing", "Tidak ada lagu di file ini. Pilih file dari Spotify (StreamingHistory / Streaming_History_Audio .json), Google Takeout (watch-history .json atau .html) atau Apple (Play History Daily Tracks .csv), atau file .zip-nya langsung" },
            { "historyPlaylistName", "Paling sering diputar" },
            { "historyDone", "Riwayat dengar diimpor · {0} lagu di Paling sering diputar · {1} ditambahkan ke Baru diputar" },
            { "importNotPlaylist", "Link itu bukan playlist yang bisa dibaca Graxify" },
            { "importPrivate", "Playlist itu privat atau sudah tidak ada" },
            { "noPlaylistsHint", "Belum ada playlist. Tekan + untuk membuat, atau klik kanan lagu → Tambahkan ke playlist." },
            { "playlistEyebrow", "PLAYLIST" }, { "playlistSummary", "{0} lagu · {1}" }, { "playlistMissing", " · {0} tidak ada di pustaka" },
            { "renamePlaylist", "Ganti nama" }, { "exportPlaylist", "Ekspor .m3u8" }, { "deletePlaylist", "Hapus" },
            { "menuShufflePlaylist", "Putar acak" }, { "menuRenamePlaylist", "Ganti nama…" },
            { "menuExportPlaylist", "Ekspor ke .m3u8…" }, { "menuDeletePlaylist", "Hapus playlist" },
            { "menuAddToPlaylist", "Tambahkan ke playlist" }, { "menuNewPlaylistWith", "+  Playlist baru…" },
            { "menuRemoveFromPlaylist", "Hapus dari playlist" },
            { "newPlaylistTitle", "Playlist baru" }, { "newPlaylistDefault", "Playlist baru" },
            { "newPlaylistWithSongs", "{0} lagu yang dipilih akan dimasukkan ke playlist ini." },
            { "renamePlaylistTitle", "Ganti nama playlist" }, { "deletePlaylistTitle", "Hapus playlist ini?" },
            { "deletePlaylistMessage", "“{0}” akan dihapus. File musik Anda tidak ikut terhapus." },
            { "dialogCancel", "Batal" }, { "dialogCreate", "Buat" }, { "dialogSave", "Simpan" }, { "dialogDelete", "Hapus" },
            { "addedToPlaylist", "{0} lagu ditambahkan ke {1}" }, { "alreadyInPlaylist", " · {0} sudah ada" },
            { "removedFromPlaylist", "{0} lagu dihapus dari {1}" }, { "playlistDeleted", "Playlist dihapus · {0}" },
            { "addedToFavorites", "{0} lagu ditambahkan ke favorit" },
            { "playlistExported", "Playlist diekspor · {0}" }, { "playlistImported", "Playlist diimpor · {0} · {1} lagu" },
            { "importMissing", " · {0} belum ada di pustaka (tambahkan foldernya agar bisa diputar)" },
            { "playlistFileError", "Playlist gagal dibaca atau ditulis · {0}" },
            { "playlistSaveFilter", "Playlist M3U8 (*.m3u8)|*.m3u8|Playlist M3U (*.m3u)|*.m3u" },
            { "playlistOpenFilter", "Playlist dan daftar lagu (*.m3u;*.m3u8;*.csv;*.txt)|*.m3u;*.m3u8;*.csv;*.txt" },
            { "noPlaylistSongsTitle", "Playlist ini masih kosong" },
            { "noPlaylistSongsHint", "Klik kanan lagu atau album lalu pilih Tambahkan ke playlist, atau seret ke nama playlist di sebelah kiri." },
            { "playlistNotFoundTitle", "Lagu-lagu ini belum ada di pustaka" },
            { "playlistNotFoundHint", "Tambahkan folder yang berisi lagu-lagunya lewat Tambahkan folder musik." },
            { "playlistTrackTip", "Klik dua kali untuk memutar · seret untuk mengubah urutan · Delete untuk menghapus dari playlist" },
            { "eqTip", "Equalizer (Ctrl+E)" }, { "eqHeading", "EQUALIZER" },
            { "eqHint", "Klik dua kali slider untuk kembali ke 0 · scroll untuk langkah halus" },
            { "eqOn", "●  Aktif" }, { "eqOff", "○  Mati" }, { "eqToggleTip", "Nyalakan atau matikan equalizer" },
            { "eqPresetLabel", "Preset · {0}   ▾" }, { "eqReset", "Reset" }, { "eqClose", "Tutup (Esc)" },
            { "eqPreampTip", "Preamp menurunkan atau menaikkan semuanya. Turunkan jika band yang dinaikkan membuat suara pecah." },
            { "preset.flat", "Datar" }, { "preset.custom", "Kustom" }, { "preset.bassBoost", "Bass kuat" },
            { "preset.bassCut", "Bass dikurangi" }, { "preset.trebleBoost", "Treble kuat" }, { "preset.trebleCut", "Treble dikurangi" },
            { "preset.rock", "Rock" }, { "preset.pop", "Pop" }, { "preset.jazz", "Jazz" }, { "preset.classical", "Klasik" },
            { "preset.electronic", "Elektronik" }, { "preset.hiphop", "Hip-hop" }, { "preset.vocal", "Vokal" },
            { "preset.acoustic", "Akustik" }, { "preset.loudness", "Loudness" }
        };
        return new Dictionary<string, Dictionary<string, string>> { { "en", en }, { "id", id } };
    }

    private string T(string key)
    {
        string value;
        return Texts[language].TryGetValue(key, out value) ? value : OnlineTexts.Get(language, key);
    }

    private void ApplyLanguage()
    {
        ApplyLyricsLanguage();
        ApplyJamLanguage();
        brandSubtitle.Text = T("brandSubtitle");
        sidebarHeading.Text = T("sidebarHeading");
        libraryButton.Content = T("library");
        favoritesButton.Content = T("favorites");
        queueHeading.Text = T("queueHeading");
        clearQueueButton.Content = T("clearQueue");
        audioHeading.Text = T("audioHeading");
        outputButton.ToolTip = T("outputTip");
        gainButton.ToolTip = T("gainTip");
        gaplessButton.ToolTip = T("gaplessTip");
        folderButton.Content = T("addFolder");
        folderButton.ToolTip = T("folderTip");
        settingsButton.ToolTip = T("settingsTip");
        playlistHeading.Text = T("playlistsHeading");
        newPlaylistButton.ToolTip = T("newPlaylistTip");
        playlistPlayButton.Content = T("playAlbum");
        playlistShuffleButton.Content = T("shuffleAlbum");
        playlistRenameButton.Content = T("renamePlaylist");
        playlistExportButton.Content = T("exportPlaylist");
        playlistDeleteButton.Content = T("deletePlaylist");
        menuAddToPlaylist.Header = T("menuAddToPlaylist");
        menuRemoveFromPlaylist.Header = T("menuRemoveFromPlaylist");
        albumMenuAddToPlaylist.Header = T("menuAddToPlaylist");
        eqButton.ToolTip = T("eqTip");
        eqHeading.Text = T("eqHeading");
        eqHint.Text = T("eqHint");
        eqResetButton.Content = T("eqReset");
        eqCloseButton.ToolTip = T("eqClose");
        eqToggleButton.ToolTip = T("eqToggleTip");
        eqPreampLabel.ToolTip = T("eqPreampTip");
        eqPreampSlider.ToolTip = T("eqPreampTip");
        UpdateEqualizerControls();
        RebuildPlaylistButtons();
        albumViewButton.Content = T("viewAlbums");
        trackViewButton.Content = T("viewTracks");
        albumPlayButton.Content = T("playAlbum");
        albumShuffleButton.Content = T("shuffleAlbum");
        albumBackButton.Content = T("backToAlbums");
        albumMenuPlay.Header = T("menuPlayAlbum");
        albumMenuPlayNext.Header = T("menuPlayNext");
        albumMenuQueue.Header = T("menuQueue");
        albumMenuOpen.Header = T("menuOpenAlbum");
        searchHint.Text = T("searchHint");
        searchBox.ToolTip = T("searchTooltip");
        artistHeading.Text = T("artistsHeading");
        nowPlayingHeading.Text = T("nowPlayingHeading");
        albumArtLabel.Text = T("artLabel");
        upNextHeading.Text = T("upNextHeading");
        playButton.ToolTip = T("playTip");
        shuffleButton.ToolTip = T("shuffleTip");
        previousButton.ToolTip = T("previousTip");
        nextButton.ToolTip = T("nextTip");
        volumeLabel.Text = T("volumeTip").ToUpperInvariant();
        trackGrid.Columns[1].Header = T("titleColumn");
        trackGrid.Columns[2].Header = T("artistColumn");
        trackGrid.Columns[3].Header = T("albumColumn");
        trackGrid.Columns[4].Header = T("yearColumn");
        trackGrid.Columns[5].Header = T("formatColumn");
        trackGrid.Columns[6].Header = T("timeColumn");
        menuPlay.Header = T("menuPlay");
        menuPlayNext.Header = T("menuPlayNext");
        menuQueue.Header = T("menuQueue");
        menuFavorite.Header = T("menuFavorite");
        menuSongRadio.Header = T("ytSongRadio");
        menuOpenFolder.Header = T("menuOpenFolder");
        if (IsDialogOpen) CloseDialog();
        if (IsServerDialogOpen) CloseServerDialog();
        foreach (Track track in allTracks) LocalizeMissing(track);
        UpdateSettingButtons();
        UpdateRepeatButton();
        ApplyPageLanguage();
        SetStatus(statusKey, statusDetail);
        RefreshTracks();
    }

    private void LocalizeMissing(Track track)
    {
        if (track.ArtistMissing) track.Artist = T("unknownArtist");
        if (track.AlbumMissing) track.Album = T("unknownAlbum");
        track.RefreshText();
    }

    private void ApplyPageLanguage()
    {
        bool playlistMode = IsPlaylistMode();
        pageTitle.Text = playlistMode ? currentPlaylist.Name : libraryMode == "Favorites" ? T("favoritesPage") : IsOfflineMode ? TO("offPage") : T("libraryPage");
        eyebrow.Text = playlistMode ? T("playlistEyebrow") : libraryMode == "Favorites" ? T("favoritesEyebrow") : IsOfflineMode ? TO("offEyebrow") : T("collection");
        playlistActions.Visibility = playlistMode ? Visibility.Visible : Visibility.Collapsed;
        UpdateCollabHeader();
        offlineActions.Visibility = IsOfflineMode ? Visibility.Visible : Visibility.Collapsed;
        playlistDownloadButton.Content = TO("offMenuSavePlaylist");
        offlineRemoveAllButton.Content = TO("offRemoveAll");
        viewSwitch.Visibility = playlistMode ? Visibility.Collapsed : Visibility.Visible;
        artistPanel.Visibility = playlistMode ? Visibility.Collapsed : Visibility.Visible;
        artistColumn.Width = new GridLength(playlistMode ? 0 : 210);
        artistGapColumn.Width = new GridLength(playlistMode ? 0 : 14);
        trackGrid.ToolTip = T(playlistMode ? "playlistTrackTip" : "trackTip");
        libraryButton.Background = MakeBrush(libraryMode == "Library" ? "#26223A" : "Transparent");
        libraryButton.Foreground = MakeBrush(libraryMode == "Library" ? "#D4CCF5" : "#DEDDE3");
        favoritesButton.Background = MakeBrush(libraryMode == "Favorites" ? "#26223A" : "Transparent");
        favoritesButton.Foreground = MakeBrush(libraryMode == "Favorites" ? "#D4CCF5" : "#DEDDE3");
        UpdateRadioPage();
        UpdateYouTubePage();
        UpdateJamPage();
        UpdateOfflinePage();
        UpdateAccountPage();
        UpdateHomePage();
    }

    private void UpdateSettingButtons()
    {
        outputButton.Content = T(exclusiveOutput ? "outputExclusive" : "outputShared");
        gainButton.Content = T(replayGainMode == "off" ? "gainOff" : replayGainMode == "album" ? "gainAlbum" : "gainTrack");
        gaplessButton.Content = T(gapless ? "gaplessOn" : "gaplessOff");
        outputButton.Foreground = MakeBrush(exclusiveOutput ? "#D4CCF5" : "#CAC9D1");
        UpdateDiscordButton();
        RefreshSettings();
    }

    // ───── Discord Rich Presence ─────

    // Called four times a second. Sends a new "Listening to" card only when something visible changed:
    // another song, play/pause, a seek, a cover that just arrived, or the language.
    private void SyncDiscord()
    {
        if (discord == null) return;
        Track track = engine.IsActive ? currentTrack : null;
        // Nothing is built (and no cover is looked up online) unless Discord is set up and actually connected.
        bool connected = discordEnabled && DiscordPresence.IsValidClientId(discordAppId)
            && discord.Status == DiscordPresence.StatusConnected;
        if (!connected || track == null)
        {
            if (discordTrack != null || discordForce)
            {
                discordTrack = null;
                discordForce = false;
                discord.SetActivity(null);
            }
            return;
        }
        bool playing = engine.IsPlaying;
        double position = engine.Position.TotalSeconds;
        double duration = engine.Duration.TotalSeconds;
        if (duration <= 0) duration = track.DurationSeconds;
        long now = (long)(DateTime.UtcNow - UnixEpoch).TotalMilliseconds;
        long start = now - (long)(position * 1000);

        string cover = null;
        bool coverPending = false;
        if (discordCovers)
        {
            string key = OnlineCoverKey(track);
            DateTime checkedAt;
            if (!onlineCovers.TryGetValue(key, out cover))
            {
                RequestOnlineCover(track);
                coverPending = true;
            }
            else if (cover == null && onlineCoverChecked.TryGetValue(key, out checkedAt) && DateTime.UtcNow - checkedAt > TimeSpan.FromMinutes(30))
            {
                // Nothing was found last time (maybe offline); quietly try again now and then.
                RequestOnlineCover(track);
            }
        }
        string jamKey = DiscordJamKey();
        bool changed = discordForce || track != discordTrack || playing != discordPlaying || cover != discordCover || jamKey != discordJamKey
            || language != discordLanguage || (playing && Math.Abs(start - discordStart) > 2500);
        if (!changed) return;
        // Give the cover search a moment so a new song goes out once, with its picture.
        if (track != discordTrack && coverPending)
        {
            if (discordWaitTrack != track)
            {
                discordWaitTrack = track;
                discordWaitSince = DateTime.UtcNow;
                return;
            }
            if (DateTime.UtcNow - discordWaitSince < TimeSpan.FromSeconds(6)) return;
        }
        discordTrack = track;
        discordPlaying = playing;
        discordStart = start;
        discordCover = cover;
        discordLanguage = language;
        discordJamKey = jamKey;
        discordForce = false;
        long end = duration > 0 ? start + (long)(duration * 1000) : 0;
        discord.SetActivity(BuildDiscordActivity(track, playing, start, end, cover));
    }

    private string BuildDiscordActivity(Track track, bool playing, long start, long end, string cover)
    {
        string artist = track.Artist ?? "";
        StringBuilder json = new StringBuilder("{\"type\":2");
        bool invite = InJam && discordJamInvite > 0 && !String.IsNullOrEmpty(jamCode);
        json.Append(",\"details\":").Append(DiscordPresence.Json(DiscordPresence.Fit(track.Title, 128)));
        // In a Jam the code is in the status too, so anyone can join from Graxify on any device.
        string state = (playing ? "" : "⏸  ") + (invite ? DiscordPresence.Fit(artist, 100) + "  ·  Jam " + jamCode : artist);
        json.Append(",\"state\":").Append(DiscordPresence.Json(DiscordPresence.Fit(state, 128)));
        if (invite && discordJamInvite == 2)
        {
            // Discord's own Join button; it can't be sent together with link buttons.
            json.Append(",\"party\":{\"id\":").Append(DiscordPresence.Json("jam-" + jamCode))
                .Append(",\"size\":[").Append(Math.Max(1, JamMemberCount()).ToString(CultureInfo.InvariantCulture)).Append(",21]}");
            json.Append(",\"secrets\":{\"join\":").Append(DiscordPresence.Json(jamCode)).Append('}');
        }
        if (playing)
        {
            json.Append(",\"timestamps\":{\"start\":").Append(start.ToString(CultureInfo.InvariantCulture));
            if (end > start) json.Append(",\"end\":").Append(end.ToString(CultureInfo.InvariantCulture));
            json.Append('}');
        }
        if (!String.IsNullOrEmpty(cover))
        {
            json.Append(",\"assets\":{\"large_image\":").Append(DiscordPresence.Json(cover));
            if (!track.AlbumMissing && !String.IsNullOrWhiteSpace(track.Album))
                json.Append(",\"large_text\":").Append(DiscordPresence.Json(DiscordPresence.Fit(track.Album, 128)));
            json.Append('}');
        }
        string query = SearchQuery(((track.ArtistMissing || track.IsRadio ? "" : artist) + " " + track.Title).Trim(), 400);
        if (invite && discordJamInvite == 1)
        {
            json.Append(",\"buttons\":[{\"label\":").Append(DiscordPresence.Json(TJ("jamDiscordJoin")))
                .Append(",\"url\":").Append(DiscordPresence.Json("https://graxify.my.id/jam/?c=" + jamCode)).Append('}');
            if (discordButtons && query.Length > 0)
                json.Append(",{\"label\":").Append(DiscordPresence.Json(T("discordSpotify")))
                    .Append(",\"url\":").Append(DiscordPresence.Json("https://open.spotify.com/search/" + query)).Append('}');
            json.Append(']');
        }
        else if (discordButtons && query.Length > 0 && !(invite && discordJamInvite == 2))
        {
            json.Append(",\"buttons\":[{\"label\":").Append(DiscordPresence.Json(T("discordSpotify")))
                .Append(",\"url\":").Append(DiscordPresence.Json("https://open.spotify.com/search/" + query))
                .Append("},{\"label\":").Append(DiscordPresence.Json(T("discordYouTube")))
                .Append(",\"url\":").Append(DiscordPresence.Json("https://www.youtube.com/results?search_query=" + query))
                .Append("}]");
        }
        json.Append('}');
        return json.ToString();
    }

    // URL-encodes a search text, shortening it so the link stays within Discord's 512-character limit.
    private static string SearchQuery(string text, int maxEncoded)
    {
        while (text.Length > 0)
        {
            string encoded = Uri.EscapeDataString(text);
            if (encoded.Length <= maxEncoded) return encoded;
            int cut = Math.Max(1, text.Length - 8);
            if (Char.IsHighSurrogate(text[cut - 1])) cut--;
            text = text.Substring(0, cut).TrimEnd();
        }
        return "";
    }

    private static string OnlineCoverKey(Track track)
    {
        return track.AlbumMissing ? "path:" + track.Path : track.AlbumKey;
    }

    private void RequestOnlineCover(Track track)
    {
        string key = OnlineCoverKey(track);
        if (track.IsRadio)
        {
            // A station's logo is already online.
            onlineCovers[key] = track.LogoUrl != null && track.LogoUrl.StartsWith("https://") && track.LogoUrl.Length <= 256 ? track.LogoUrl : null;
            return;
        }
        if (!onlineCoverPending.Add(key)) return;
        string albumArtist = track.ArtistMissing ? "" : track.AlbumArtist;
        string album = track.AlbumMissing ? "" : track.Album;
        string artist = track.ArtistMissing ? "" : track.Artist;
        string title = track.Title;
        ThreadPool.QueueUserWorkItem(delegate
        {
            // The song's own cover first; a catalogue search only when it has none (or it cannot be uploaded).
            string url = null;
            try { url = CoverUploader.GetLink(TagReader.ReadCoverBytes(track)); }
            catch { url = null; }
            if (url == null)
            {
                try { url = OnlineCovers.Find(albumArtist, album, artist, title); }
                catch { url = null; }
            }
            Dispatcher.BeginInvoke(new Action(delegate
            {
                onlineCoverPending.Remove(key);
                onlineCoverChecked[key] = DateTime.UtcNow;
                string previous;
                // A failed retry keeps the picture that is already showing.
                if (url != null || !onlineCovers.TryGetValue(key, out previous)) onlineCovers[key] = url;
            }));
        });
    }

    private void UpdateDiscordButton()
    {
        if (discordButton == null) return;
        string status = discord == null ? DiscordPresence.StatusWaiting : discord.Status;
        string key;
        if (!discordEnabled) key = "discordOff";
        else if (!DiscordPresence.IsValidClientId(discordAppId)) key = "discordSetup";
        else if (status == DiscordPresence.StatusConnected) key = "discordOn";
        else if (status == DiscordPresence.StatusRejected) key = "discordRejected";
        else key = "discordWaiting";
        discordButton.Content = T(key);
        discordButton.Foreground = MakeBrush(key == "discordOn" ? "#D4CCF5" : key == "discordRejected" ? "#F0A0A0" : "#CAC9D1");
        discordButton.ToolTip = T("discordTip");
    }

    private string DiscordStatusText()
    {
        if (!discordEnabled) return T("discordStatusOff");
        if (!DiscordPresence.IsValidClientId(discordAppId)) return T("discordStatusSetup");
        string status = discord == null ? DiscordPresence.StatusWaiting : discord.Status;
        string error = discord == null ? "" : discord.LastError;
        if (status == DiscordPresence.StatusConnected)
            return String.IsNullOrEmpty(error) ? T("discordStatusOn") : String.Format(T("discordStatusError"), error);
        if (status == DiscordPresence.StatusRejected) return T("discordStatusRejected");
        return T("discordStatusWaiting");
    }

    private void ShowDiscordMenu()
    {
        ContextMenu menu = new ContextMenu { PlacementTarget = discordButton, Placement = PlacementMode.Top };
        menu.Items.Add(new MenuItem { Header = DiscordStatusText(), IsEnabled = false });
        menu.Items.Add(new Separator());
        MenuItem show = new MenuItem { Header = (discordEnabled ? "☑  " : "☐  ") + T("discordShow") };
        show.Click += delegate
        {
            discordEnabled = !discordEnabled;
            ApplyDiscordSettings();
            if (discordEnabled && !DiscordPresence.IsValidClientId(discordAppId)) PromptDiscordAppId();
        };
        menu.Items.Add(show);
        MenuItem covers = new MenuItem { Header = (discordCovers ? "☑  " : "☐  ") + T("discordCovers") };
        covers.Click += delegate
        {
            discordCovers = !discordCovers;
            ApplyDiscordSettings();
        };
        menu.Items.Add(covers);
        menu.Items.Add(new Separator());
        MenuItem appId = new MenuItem { Header = T("discordAppIdMenu") };
        appId.Click += delegate { PromptDiscordAppId(); };
        menu.Items.Add(appId);
        MenuItem portal = new MenuItem { Header = T("discordPortal") };
        portal.Click += delegate { OpenUrl("https://discord.com/developers/applications"); };
        menu.Items.Add(portal);
        menu.IsOpen = true;
    }

    // Opens the Discord Developer Portal in the browser and waits for the Application ID to be copied.
    private void StartDiscordSetup()
    {
        OpenUrl("https://discord.com/developers/applications");
        PromptDiscordAppId(true);
    }

    private void PromptDiscordAppId()
    {
        PromptDiscordAppId(false);
    }

    private void PromptDiscordAppId(bool portalOpened)
    {
        string copied = CopiedDiscordId();
        ShowDialog(T("discordIdTitle"), T(portalOpened ? "discordIdMessageSetup" : "discordIdMessage"), copied ?? discordAppId, T("discordIdSave"), false, delegate(string value)
        {
            discordAppId = value.Trim();
            discordEnabled = true;
            ApplyDiscordSettings();
        }, DiscordPresence.IsValidClientId);
        discordDialogOpen = true;
    }

    // An Application ID on the clipboard (from the portal's Copy button), or null.
    private static string CopiedDiscordId()
    {
        try
        {
            if (!Clipboard.ContainsText()) return null;
            string text = Clipboard.GetText().Trim();
            return DiscordPresence.IsValidClientId(text) ? text : null;
        }
        catch
        {
            return null;
        }
    }

    // Coming back from the browser with the ID copied fills it in by itself.
    private void FillCopiedDiscordId()
    {
        if (!discordDialogOpen || !IsDialogOpen) return;
        string copied = CopiedDiscordId();
        if (copied == null || copied == dialogInput.Text.Trim()) return;
        dialogInput.Text = copied;
        dialogInput.CaretIndex = copied.Length;
        dialogConfirmButton.Focus();
    }

    private void ApplyDiscordSettings()
    {
        if (discord != null) discord.Configure(discordEnabled, discordAppId);
        RegisterDiscordLaunch();
        discordForce = true;
        UpdateDiscordButton();
        RefreshSettings();
        SaveState();
        SyncDiscord();
    }

    private void OpenUrl(string url)
    {
        try { System.Diagnostics.Process.Start(url); }
        catch (Exception ex) { ShowMessage(ex.Message); }
    }

    private void UpdateRepeatButton()
    {
        repeatButton.Content = repeatMode == 2 ? "↻¹" : "↻";
        repeatButton.ToolTip = T(repeatMode == 0 ? "repeatOff" : repeatMode == 1 ? "repeatAll" : "repeatOne");
        SetToggleColor(repeatButton, repeatMode != 0);
    }

    private void SetStatus(string key, string detail)
    {
        statusKey = key;
        statusDetail = detail ?? "";
        string template = T(key);
        statusText.Text = String.IsNullOrEmpty(statusDetail) ? template : String.Format(template, statusDetail);
    }

    private void ShowMessage(string message)
    {
        SetStatus("plainStatus", message);
    }

    private void SetLibraryMode(string mode)
    {
        SetLibraryMode(mode, null);
    }

    // Library, Favorites, or one playlist. Playlists always open in their own order; the library's
    // column sorting is remembered and restored when going back.
    private void SetLibraryMode(string mode, PlaylistData playlist)
    {
        bool wasPlaylist = IsPlaylistMode();
        bool toPlaylist = mode == "Playlist" && playlist != null;
        bool switchesSearch = IsRadioMode != (mode == "Radio") || IsYouTubeMode != (mode == "YouTube") || IsJamMode != (mode == "Jam") || IsAccountMode != (mode == "Account") || (mode == "Home" && !IsHomeMode);
        if (toPlaylist)
        {
            if (!wasPlaylist)
            {
                librarySorts = trackView.SortDescriptions.ToList();
                libraryColumnSorts = trackGrid.Columns.ToDictionary(column => column, column => column.SortDirection);
            }
            trackView.SortDescriptions.Clear();
            foreach (DataGridColumn column in trackGrid.Columns) column.SortDirection = null;
        }
        else if (wasPlaylist)
        {
            trackView.SortDescriptions.Clear();
            if (librarySorts == null || librarySorts.Count == 0) ApplyDefaultSort();
            else foreach (SortDescription sort in librarySorts) trackView.SortDescriptions.Add(sort);
            if (libraryColumnSorts != null)
                foreach (KeyValuePair<DataGridColumn, ListSortDirection?> pair in libraryColumnSorts) pair.Key.SortDirection = pair.Value;
        }
        if (IsLyricsOpen) ToggleLyrics();
        libraryMode = toPlaylist ? "Playlist" : mode;
        currentPlaylist = toPlaylist ? playlist : null;
        selectedArtist = null;
        selectedAlbum = null;
        if ((toPlaylist || switchesSearch) && !String.IsNullOrEmpty(searchBox.Text)) searchBox.Text = "";
        ApplyPageLanguage();
        RebuildPlaylistButtons();
        RefreshTracks();
    }

    // ───── Library view ─────

    private void RefreshTracks()
    {
        RefreshTracks(2);
    }

    // level 2: everything (filters changed) · level 1: albums and songs (artist changed) · level 0: songs only (album opened/closed)
    private void RefreshTracks(int level)
    {
        if (trackGrid == null) return;
        if (IsRadioMode)
        {
            RefreshRadio();
            UpdateNowPlaying();
            return;
        }
        if (IsYouTubeMode)
        {
            RefreshYouTube();
            UpdateNowPlaying();
            return;
        }
        if (IsJamMode)
        {
            RefreshJamSearch();
            UpdateNowPlaying();
            return;
        }
        if (IsAccountMode)
        {
            RefreshAccountSearch();
            UpdateNowPlaying();
            return;
        }
        if (IsHomeMode)
        {
            RenderHome();
            UpdateNowPlaying();
            return;
        }
        if (level >= 2) RebuildArtists();
        if (level >= 1) RebuildAlbums();

        AlbumItem openAlbum = OpenAlbumItem();
        if (selectedAlbum != null && openAlbum == null) selectedAlbum = null;
        ReplaceVisibleTracks(openAlbum != null ? openAlbum.Tracks : currentByArtist);

        if (IsPlaylistMode())
        {
            List<Track> tracks = ResolvePlaylist(currentPlaylist);
            string summary = String.Format(T("playlistSummary"), tracks.Count, FormatTime(tracks.Sum(t => t.DurationSeconds)));
            int missing = currentPlaylist.Paths.Count - tracks.Count;
            if (missing > 0 && activeScans == 0) summary += String.Format(T("playlistMissing"), missing);
            librarySummary.Text = summary;
        }
        else if (IsOfflineMode)
        {
            librarySummary.Text = String.Format(TO("offSummary"), String.Format(T("songCount"), OfflineStore.Saved().Count), FormatSize(OfflineStore.Size()));
        }
        else if (allTracks.Count == 0)
        {
            librarySummary.Text = T("emptySummary");
        }
        else
        {
            int albumCount = allTracks.Select(t => t.AlbumKey).Distinct(StringComparer.CurrentCultureIgnoreCase).Count();
            double seconds = allTracks.Sum(t => t.DurationSeconds);
            librarySummary.Text = String.Format(T("librarySummary"), allTracks.Count, albumCount, FormatLongTime(seconds));
        }
        UpdateLibraryView();
        UpdateNowPlaying();
    }

    private void RebuildArtists()
    {
        string query = searchBox == null ? "" : searchBox.Text.Trim();
        IEnumerable<Track> candidates = IsPlaylistMode() ? ResolvePlaylist(currentPlaylist)
            : libraryMode == "Favorites" ? allTracks.Where(track => favorites.Contains(track.Path)).Concat(FavoriteYouTubeTracks())
            : IsOfflineMode ? OfflineTracks()
            : allTracks;
        currentBase = new List<Track>();
        foreach (Track track in candidates)
        {
            bool matchesQuery = String.IsNullOrWhiteSpace(query) ||
                Contains(track.Title, query) || Contains(track.Artist, query) ||
                Contains(track.Album, query) || Contains(track.AlbumArtist, query) || Contains(track.Genre, query);
            if (matchesQuery) currentBase.Add(track);
        }

        List<IGrouping<string, Track>> groups = currentBase
            .GroupBy(t => t.AlbumArtist ?? "", StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        if (selectedArtist != null && !groups.Any(g => String.Equals(g.Key, selectedArtist, StringComparison.CurrentCultureIgnoreCase)))
            selectedArtist = null;

        List<ArtistItem> items = new List<ArtistItem>();
        items.Add(new ArtistItem
        {
            Key = null,
            Name = T("allArtistsName"),
            Detail = String.Format(T("allArtistsDetail"), groups.Count, currentBase.Count),
            Initial = "♫"
        });
        foreach (IGrouping<string, Track> group in groups)
        {
            List<IGrouping<string, Track>> albums = group.GroupBy(t => t.AlbumKey, StringComparer.CurrentCultureIgnoreCase).ToList();
            IGrouping<string, Track> newest = albums
                .OrderByDescending(a => a.Any(t => t.CoverLength > 0))
                .ThenByDescending(a => a.Max(t => t.Year))
                .First();
            ArtistItem item = new ArtistItem
            {
                Key = group.Key,
                Name = group.Key,
                Detail = String.Format(T(albums.Count == 1 ? "artistDetailOne" : "artistDetail"), albums.Count, group.Count()),
                Initial = group.Key.Length > 0 ? group.Key.Substring(0, 1).ToUpper(CultureInfo.CurrentCulture) : "?",
                AvatarKey = newest.Key
            };
            ImageSource avatar;
            if (thumbCache.TryGetValue(newest.Key, out avatar)) item.Avatar = avatar;
            items.Add(item);
        }
        artistItems = items;

        updatingBrowser = true;
        artistList.ItemsSource = artistItems;
        artistList.SelectedItem = artistItems.FirstOrDefault(a => String.Equals(a.Key, selectedArtist, StringComparison.CurrentCultureIgnoreCase)) ?? artistItems[0];
        updatingBrowser = false;
    }

    private void RebuildAlbums()
    {
        currentByArtist = selectedArtist == null
            ? currentBase
            : currentBase.Where(t => String.Equals(t.AlbumArtist, selectedArtist, StringComparison.CurrentCultureIgnoreCase)).ToList();

        List<AlbumItem> albums = new List<AlbumItem>();
        foreach (IGrouping<string, Track> group in currentByArtist.GroupBy(t => t.AlbumKey, StringComparer.CurrentCultureIgnoreCase))
        {
            AlbumItem item;
            if (!albumItems.TryGetValue(group.Key, out item))
            {
                item = new AlbumItem(group.Key);
                albumItems[group.Key] = item;
            }
            item.Tracks = group.OrderBy(t => t.DiscNo).ThenBy(t => t.TrackNo).ThenBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            Track first = item.Tracks[0];
            item.Title = first.Album;
            item.Artist = first.AlbumArtist;
            item.Year = item.Tracks.Max(t => t.Year);
            item.PlayTip = T("playAlbumTip");
            item.Tooltip = item.Artist + "\n" + item.Title + (item.Year > 0 ? "  (" + item.Year + ")" : "") + "\n" + DescribeAlbum(item);
            item.IsNowPlaying = currentTrack != null && String.Equals(currentTrack.AlbumKey, item.Key, StringComparison.CurrentCultureIgnoreCase);
            ImageSource cover;
            if (thumbCache.TryGetValue(item.Key, out cover)) item.Cover = cover;
            item.NotifyAll();
            albums.Add(item);
        }
        if (selectedArtist == null)
        {
            albums = albums.OrderBy(a => a.Artist, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(a => a.Year).ThenBy(a => a.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        else
        {
            albums = albums.OrderBy(a => a.Year).ThenBy(a => a.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        shownAlbums = albums;
        albumGrid.ItemsSource = shownAlbums;

        // Load covers in display order, then the artist pictures.
        foreach (AlbumItem album in shownAlbums) RequestThumb(album.Key, album.CoverTrack);
        foreach (ArtistItem artist in artistItems)
        {
            AlbumItem source;
            if (artist.AvatarKey != null && albumItems.TryGetValue(artist.AvatarKey, out source)) RequestThumb(source.Key, source.CoverTrack);
        }
    }

    private string DescribeAlbum(AlbumItem album)
    {
        string length = FormatTime(album.TotalSeconds);
        return album.IsSingle ? String.Format(T("singleDetail"), length) : String.Format(T("albumDetail"), album.Tracks.Count, length);
    }

    private AlbumItem OpenAlbumItem()
    {
        if (selectedAlbum == null) return null;
        AlbumItem item;
        return albumItems.TryGetValue(selectedAlbum, out item) && shownAlbums.Contains(item) ? item : null;
    }

    // Shows the album grid, the song list, or an opened album, and fills the section header.
    private void UpdateLibraryView()
    {
        AlbumItem openAlbum = OpenAlbumItem();
        bool showGrid = viewMode == "albums" && openAlbum == null && !IsPlaylistMode();
        albumGrid.Visibility = showGrid ? Visibility.Visible : Visibility.Collapsed;
        trackGrid.Visibility = showGrid ? Visibility.Collapsed : Visibility.Visible;
        albumHeader.Visibility = openAlbum != null ? Visibility.Visible : Visibility.Collapsed;
        if (openAlbum != null)
        {
            albumHeaderKind.Text = T(openAlbum.IsSingle ? "kindSingle" : "kindAlbum");
            albumHeaderTitle.Text = openAlbum.Title;
            albumHeaderArtist.Text = openAlbum.Artist;
            albumHeaderDetail.Text = (openAlbum.Year > 0 ? openAlbum.Year + "  ·  " : "") + DescribeAlbum(openAlbum);
            ShowAlbumHeaderCover(openAlbum.Cover);
        }

        albumViewButton.Background = MakeBrush(viewMode == "albums" ? "#312B47" : "Transparent");
        albumViewButton.Foreground = MakeBrush(viewMode == "albums" ? "#D4CCF5" : "#B0ADB9");
        trackViewButton.Background = MakeBrush(viewMode == "tracks" ? "#312B47" : "Transparent");
        trackViewButton.Foreground = MakeBrush(viewMode == "tracks" ? "#D4CCF5" : "#B0ADB9");

        int shownCount = showGrid ? shownAlbums.Count : visibleTracks.Count;
        tracksHeading.Text = T(showGrid ? "albumsHeading" : "tracksHeading");
        trackCount.Text = showGrid
            ? String.Format(T("albumCount"), shownAlbums.Count)
            : (visibleTracks.Count == 0 ? T("zeroSongs") : String.Format(T("songCount"), visibleTracks.Count));

        emptyState.Visibility = shownCount == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (shownCount == 0)
        {
            int favoriteCount = allTracks.Count(track => favorites.Contains(track.Path));
            if (IsOfflineMode)
            {
                emptyTitle.Text = TO("offEmptyTitle");
                emptyHint.Text = TO("offEmptyHint");
            }
            else if (allTracks.Count == 0)
            {
                emptyTitle.Text = T("noSongsTitle");
                emptyHint.Text = T("noSongsHint");
            }
            else if (libraryMode == "Favorites" && favoriteCount == 0)
            {
                emptyTitle.Text = T("noFavoritesTitle");
                emptyHint.Text = T("noFavoritesHint");
            }
            else if (IsPlaylistMode() && String.IsNullOrWhiteSpace(searchBox.Text))
            {
                bool listed = currentPlaylist.Paths.Count > 0;
                emptyTitle.Text = T(listed ? "playlistNotFoundTitle" : "noPlaylistSongsTitle");
                emptyHint.Text = T(listed ? "playlistNotFoundHint" : "noPlaylistSongsHint");
            }
            else
            {
                emptyTitle.Text = T("noResultsTitle");
                emptyHint.Text = T("noResultsHint");
            }
        }
    }

    private void ShowAlbumHeaderCover(ImageSource cover)
    {
        albumHeaderCover.Background = cover == null
            ? MakeBrush("#211F29")
            : (Brush)new ImageBrush(cover) { Stretch = Stretch.UniformToFill };
    }

    private void SetViewMode(string mode)
    {
        viewMode = mode;
        selectedAlbum = null;
        RefreshTracks(0);
        SaveState();
    }

    private void OpenAlbum(AlbumItem album)
    {
        selectedAlbum = album.Key;
        RefreshTracks(0);
        trackGrid.ScrollIntoView(album.Tracks[0]);
    }

    private void CloseAlbum()
    {
        selectedAlbum = null;
        RefreshTracks(0);
    }

    private void PlayAlbum(AlbumItem album, bool shuffled)
    {
        List<Track> tracks = album.Tracks.ToList();
        if (tracks.Count == 0) return;
        if (shuffled) shuffle = true;
        SetToggleColor(shuffleButton, shuffle);
        Track start = shuffle ? tracks[random.Next(tracks.Count)] : tracks[0];
        StartPlayback(tracks, start);
    }

    // ───── Album cover thumbnails (loaded one at a time in the background) ─────

    private void RequestThumb(string key, Track track)
    {
        if (track == null || thumbCache.ContainsKey(key) || !thumbRequested.Add(key)) return;
        lock (thumbQueue)
        {
            thumbQueue.Enqueue(new KeyValuePair<string, Track>(key, track));
            if (thumbWorkerRunning) return;
            thumbWorkerRunning = true;
        }
        ThreadPool.QueueUserWorkItem(ThumbWorker);
    }

    private void ThumbWorker(object state)
    {
        while (true)
        {
            KeyValuePair<string, Track> job;
            lock (thumbQueue)
            {
                if (thumbQueue.Count == 0)
                {
                    thumbWorkerRunning = false;
                    return;
                }
                job = thumbQueue.Dequeue();
            }
            // Pictures are decoded at the size they are shown (the largest tile, on this screen), not bigger.
            ImageSource image = DecodeCover(TagReader.ReadCoverBytes(job.Value), PixelsFor(230));
            Dispatcher.BeginInvoke(new Action(delegate { ThumbLoaded(job.Key, image); }));
        }
    }

    private void ThumbLoaded(string key, ImageSource image)
    {
        thumbCache[key] = image;
        HomeThumbLoaded(key, image);
        AlbumItem album;
        if (albumItems.TryGetValue(key, out album)) album.Cover = image;
        foreach (ArtistItem artist in artistItems)
        {
            if (String.Equals(artist.AvatarKey, key, StringComparison.CurrentCultureIgnoreCase)) artist.Avatar = image;
        }
        if (selectedAlbum != null && String.Equals(selectedAlbum, key, StringComparison.CurrentCultureIgnoreCase)) ShowAlbumHeaderCover(image);
    }

    // A copy of the decoded pixels only. A BitmapImage keeps its whole source stream (an embedded cover can be several MB)
    // for as long as the picture lives; the copy lets that go.
    internal static BitmapSource Detached(BitmapSource source)
    {
        BitmapSource pixels = source.Format == PixelFormats.Bgra32 || source.Format == PixelFormats.Bgr32 || source.Format == PixelFormats.Pbgra32
            ? source : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int stride = pixels.PixelWidth * 4;
        byte[] buffer = new byte[stride * pixels.PixelHeight];
        pixels.CopyPixels(buffer, stride, 0);
        BitmapSource copy = BitmapSource.Create(pixels.PixelWidth, pixels.PixelHeight, 96, 96, pixels.Format, null, buffer, stride);
        copy.Freeze();
        return copy;
    }

    // Screen pixels per WPF unit (1.25 at 125 % scaling); read on the UI thread, used by the picture workers.
    private volatile float screenScale = 1f;

    private int PixelsFor(double units)
    {
        return (int)Math.Ceiling(units * Math.Max(1f, Math.Min(3f, screenScale)));
    }

    private static BitmapSource DecodeCover(byte[] data, int width)
    {
        if (data == null) return null;
        try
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
        catch
        {
            return null;
        }
    }


    // Swaps in a new list in one step (fast for large libraries) while keeping the user's column sort.
    private void ReplaceVisibleTracks(List<Track> tracks)
    {
        List<SortDescription> sorts = trackView.SortDescriptions.ToList();
        Dictionary<DataGridColumn, ListSortDirection?> directions = trackGrid.Columns.ToDictionary(column => column, column => column.SortDirection);
        visibleTracks = new ObservableCollection<Track>(tracks);
        trackGrid.ItemsSource = visibleTracks;
        trackView = CollectionViewSource.GetDefaultView(visibleTracks);
        using (trackView.DeferRefresh())
        {
            trackView.SortDescriptions.Clear();
            foreach (SortDescription sort in sorts) trackView.SortDescriptions.Add(sort);
        }
        foreach (KeyValuePair<DataGridColumn, ListSortDirection?> pair in directions) pair.Key.SortDirection = pair.Value;
        if (currentTrack != null && visibleTracks.Contains(currentTrack)) trackGrid.SelectedItem = currentTrack;
    }

    private static bool Contains(string text, string query)
    {
        return text != null && text.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0;
    }

    private List<Track> OrderedTracks()
    {
        return trackGrid.Items.OfType<Track>().ToList();
    }

    private List<Track> SelectedTracks()
    {
        List<Track> selected = trackGrid.SelectedItems.OfType<Track>().ToList();
        List<Track> ordered = OrderedTracks();
        selected.Sort((a, b) => ordered.IndexOf(a).CompareTo(ordered.IndexOf(b)));
        return selected;
    }

    // ───── Now playing panel ─────

    private void UpdateNowPlaying()
    {
        if (currentTrack == null)
        {
            Title = T("windowTitle");
            nowTitle.Text = T("nothingPlaying");
            nowArtist.Text = T("chooseTrack");
            nowAlbum.Text = "";
            techText.Text = "";
            outputText.Text = "";
            gainText.Text = "";
            miniTitle.Text = T("miniTitle");
            miniArtist.Text = T("miniReady");
            favoriteButton.Content = T("addFavorite");
            favoriteButton.Visibility = Visibility.Collapsed;
            nowBadgeHost.Child = null;
            shareButton.Visibility = Visibility.Collapsed;
            UpdateQueueText();
            ShowUpNext();
            UpdateFullPlayer();
            return;
        }

        Title = currentTrack.Title + " — " + currentTrack.Artist + "  ·  Graxify";
        nowTitle.Text = currentTrack.Title;
        nowArtist.Text = currentTrack.Artist;
        nowAlbum.Text = currentTrack.Year > 0 ? currentTrack.Album + " (" + currentTrack.Year + ")" : currentTrack.Album;
        miniTitle.Text = currentTrack.Title;
        miniArtist.Text = currentTrack.Artist;
        favoriteButton.Visibility = currentTrack.IsRadio ? Visibility.Collapsed : Visibility.Visible;
        favoriteButton.Content = favorites.Contains(currentTrack.Path) ? T("inFavorites") : T("addFavorite");
        techText.Text = DescribeFormat(currentTrack);
        string output = engine.OutputDescription;
        if (engine.Equalizer.IsActive) output = output.Replace(" · bit-perfect", "") + " · EQ";
        outputText.Text = engine.IsActive
            ? output + (engine.ExclusiveFellBack ? "\n" + T("exclusiveFallback") : "")
            : "";
        double appliedDb;
        AudioEngine.ComputeGain(currentTrack, replayGainMode, out appliedDb);
        if (replayGainMode == "off") gainText.Text = T("gainDisabled");
        else if (Double.IsNaN(appliedDb)) gainText.Text = T("gainNone");
        else gainText.Text = String.Format(T("gainApplied"), appliedDb.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture));
        nowBadgeHost.Child = QualityBadge(currentTrack, 9);
        shareButton.Visibility = Visibility.Visible;
        shareButton.Content = "↗   " + TH("share");
        shareButton.ToolTip = TH("shareTip");
        UpdateQueueText();
        ShowUpNext();
        UpdateFullPlayer();
    }

    private static string DescribeFormat(Track track)
    {
        List<string> parts = new List<string>();
        parts.Add(track.Format);
        if (track.Bits > 0) parts.Add(track.Bits + "-bit");
        if (track.SampleRate > 0) parts.Add(FormatKhz(track.SampleRate) + " kHz");
        if (track.Channels == 1) parts.Add("Mono");
        else if (track.Channels == 2) parts.Add("Stereo");
        else if (track.Channels > 2) parts.Add(track.Channels + "ch");
        if (track.Bitrate > 0) parts.Add(track.Bitrate.ToString("N0", CultureInfo.InvariantCulture) + " kbps");
        return String.Join("  ·  ", parts.ToArray());
    }

    private void ShowUpNext()
    {
        if (plannedNext == null)
        {
            nextTitle.Text = currentTrack == null ? T("queueWaiting") : currentTrack.IsRadio ? "—" : T("queueComplete");
            nextArtist.Text = "";
        }
        else
        {
            nextTitle.Text = plannedNext.Title;
            nextArtist.Text = plannedNext.Artist;
        }
    }

    private void UpdateQueueText()
    {
        if (queue.Count == 0)
        {
            queueText.Text = T("queueEmpty");
            queueText.Foreground = MakeBrush("#6C6A76");
            clearQueueButton.Visibility = Visibility.Collapsed;
            return;
        }
        StringBuilder builder = new StringBuilder();
        int shown = Math.Min(queue.Count, 6);
        for (int i = 0; i < shown; i++)
        {
            if (i > 0) builder.Append('\n');
            builder.Append(i + 1).Append(".  ").Append(queue[i].Title);
        }
        if (queue.Count > shown) builder.Append('\n').Append(String.Format(T("queueMore"), queue.Count - shown));
        queueText.Text = builder.ToString();
        queueText.Foreground = MakeBrush("#BAB8C3");
        clearQueueButton.Visibility = Visibility.Visible;
    }

    private void LoadCover(Track track)
    {
        coverTrack = track;
        string key = track.AlbumKey + "\u0002" + (track.IsRadio ? track.Path : track.IsServer || track.IsYouTube || track.IsAudius || track.IsJamendo ? track.CoverId : System.IO.Path.GetDirectoryName(track.Path));
        BitmapSource cached;
        if (coverCache.TryGetValue(key, out cached))
        {
            ShowCover(cached);
            return;
        }
        ThreadPool.QueueUserWorkItem(delegate
        {
            BitmapSource image = null;
            byte[] data = TagReader.ReadCoverBytes(track);
            if (data != null)
            {
                try
                {
                    BitmapImage bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.DecodePixelWidth = PixelsFor(260);
                    bitmap.StreamSource = new MemoryStream(data);
                    bitmap.EndInit();
                    image = Detached(bitmap);
                }
                catch
                {
                    image = null;
                }
            }
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (coverCache.Count > 48) coverCache.Clear();
                coverCache[key] = image;
                if (coverTrack == track) ShowCover(image);
            }));
        });
    }

    private void ShowCover(BitmapSource image)
    {
        coverImage.Source = image;
        miniCover.Source = image;
        Visibility hasImage = image == null ? Visibility.Collapsed : Visibility.Visible;
        coverImage.Visibility = hasImage;
        miniCover.Visibility = hasImage;
        coverPlaceholder.Visibility = image == null ? Visibility.Visible : Visibility.Collapsed;
        miniPlaceholder.Visibility = image == null ? Visibility.Visible : Visibility.Collapsed;
        ShowFullCover(image);
    }

    // ───── Settings ─────

    private void ToggleOutputMode()
    {
        exclusiveOutput = !exclusiveOutput;
        engine.Exclusive = exclusiveOutput;
        UpdateSettingButtons();
        RestartCurrent();
        SaveState();
    }

    private void CycleReplayGain()
    {
        SetReplayGainMode(replayGainMode == "track" ? "album" : replayGainMode == "album" ? "off" : "track");
    }

    private void SetReplayGainMode(string mode)
    {
        replayGainMode = mode;
        engine.ReplayGainMode = replayGainMode;
        engine.ApplyReplayGain();
        UpdateSettingButtons();
        UpdateNowPlaying();
        UpdateNext(true);
        SaveState();
    }

    private void ToggleGapless()
    {
        gapless = !gapless;
        engine.Gapless = gapless;
        UpdateSettingButtons();
        UpdateNext(true);
        SaveState();
    }

    private void RestartCurrent()
    {
        if (!engine.IsActive || currentTrack == null) return;
        bool wasPlaying = engine.IsPlaying;
        TimeSpan position = engine.Position;
        if (currentTrack.IsOnline)
        {
            PlayOnline(currentTrack, currentTrack.IsRadio ? TimeSpan.Zero : position, !wasPlaying, false);
            return;
        }
        try
        {
            engine.Play(currentTrack, position);
            if (!wasPlaying)
            {
                engine.Pause();
                playButton.Content = "▶";
            }
        }
        catch (Exception ex)
        {
            ShowPlaybackError(ex);
        }
    }

    // ───── Persistence ─────

    // The player used to be called Blessound (and Groove before that); carry the newest saved library over once.
    private void MigrateOldSettings()
    {
        try
        {
            // A portable copy starts with its own, fresh settings.
            if (AppInfo.Portable || File.Exists(dataFile)) return;
            foreach (string oldName in new[] { "Blessound", "Groove" })
            {
                string oldFile = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), oldName, "library.json");
                if (!File.Exists(oldFile)) continue;
                Directory.CreateDirectory(dataDirectory);
                File.Copy(oldFile, dataFile);
                return;
            }
        }
        catch
        {
        }
    }
    private PlayerState LoadState()
    {
        PlayerState state = new PlayerState();
        if (!File.Exists(dataFile)) return state;
        try
        {
            DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(PlayerState));
            using (FileStream stream = File.OpenRead(dataFile))
                state = (PlayerState)serializer.ReadObject(stream);
            if (state == null || state.Version != 1) throw new InvalidDataException("Unsupported library data version.");
            if (state.Folders == null) state.Folders = new List<string>();
            if (state.Favorites == null) state.Favorites = new List<string>();
            if (state.Playlists == null) state.Playlists = new List<PlaylistData>();
            state.Playlists.RemoveAll(p => p == null);
            foreach (PlaylistData playlist in state.Playlists)
            {
                if (String.IsNullOrEmpty(playlist.Id)) playlist.Id = Guid.NewGuid().ToString("N");
                if (String.IsNullOrWhiteSpace(playlist.Name)) playlist.Name = "Playlist";
                if (playlist.Paths == null) playlist.Paths = new List<string>();
                playlist.Paths.RemoveAll(String.IsNullOrWhiteSpace);
            }
            if (state.Language != "en" && state.Language != "id") state.Language = "id";
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "Pustaka tersimpan tidak dapat dibaca / Could not read saved library:\r\n\r\n" + ex.Message,
                "Graxify",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            state = new PlayerState();
        }
        return state;
    }

    private void SaveState()
    {
        try
        {
            Directory.CreateDirectory(dataDirectory);
            PlayerState state = new PlayerState
            {
                Language = language,
                Folders = new List<string>(libraryFolders),
                Favorites = new List<string>(favorites),
                OutputMode = exclusiveOutput ? "exclusive" : "shared",
                ReplayGain = replayGainMode,
                Gapless = gapless,
                Volume = volumeSlider == null ? 0.75 : volumeSlider.Value,
                View = viewMode,
                Playlists = playlists.ToList(),
                EqEnabled = eqEnabled,
                EqPreamp = eqPreamp,
                EqGains = eqGains.ToList(),
                EqPreset = eqPreset,
                DiscordEnabled = discordEnabled,
                // Only a custom ID is saved, so the built-in one can change with a new version.
                DiscordAppId = discordAppId == DefaultDiscordAppId ? "" : discordAppId,
                DiscordCovers = discordCovers,
                DiscordButtons = discordButtons,
                DiscordJamInvite = discordJamInvite
            };
            SaveOnlineState(state);
            string temporary = dataFile + ".tmp";
            DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(PlayerState));
            using (FileStream stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                serializer.WriteObject(stream, state);
            if (File.Exists(dataFile)) File.Replace(temporary, dataFile, null);
            else File.Move(temporary, dataFile);
        }
        catch (Exception ex)
        {
            SetStatus("saveError", ex.Message);
        }
    }

    // ───── Library scanning ─────

    private void ChooseMusicFolder()
    {
        using (Forms.FolderBrowserDialog dialog = new Forms.FolderBrowserDialog())
        {
            dialog.Description = T("folderDialog");
            dialog.ShowNewFolderButton = false;
            if (dialog.ShowDialog() != Forms.DialogResult.OK) return;
            RegisterFolder(dialog.SelectedPath);
        }
    }

    private void RegisterFolder(string folder)
    {
        if (!Directory.Exists(folder))
        {
            SetStatus("folderUnavailable", folder);
            return;
        }
        string normalized = System.IO.Path.GetFullPath(folder);
        if (knownFolders.Add(normalized))
        {
            libraryFolders.Add(normalized);
            SaveState();
        }
        ScanFolder(normalized);
        RefreshSettings();
    }

    private void ScanFolder(string folder)
    {
        if (!Directory.Exists(folder))
        {
            SetStatus("folderUnavailable", folder);
            return;
        }
        activeScans++;
        SetStatus("scanning", "");
        Thread worker = new Thread(delegate()
        {
            List<Track> found = new List<Track>();
            string scanError = null;
            try
            {
                ScanFolderContents(folder, found);
            }
            catch (Exception ex)
            {
                scanError = ex.Message;
            }
            Dispatcher.BeginInvoke(new Action(delegate()
            {
                activeScans--;
                foreach (Track track in found)
                {
                    if (!knownPaths.Add(track.Path)) continue;
                    LocalizeMissing(track);
                    allTracks.Add(track);
                    trackByPath[track.Path] = track;
                }
                RefreshTracks();
                RefreshSettings();
                if (scanError != null) SetStatus("scanError", scanError);
                else if (activeScans == 0) SetStatus("folderStatus", folder);
            }));
        });
        worker.IsBackground = true;
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
    }

    private static void ScanFolderContents(string root, List<Track> results)
    {
        Type shellType = Type.GetTypeFromProgID("Shell.Application");
        dynamic shell = null;
        Stack<string> pending = new Stack<string>();
        HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        pending.Push(root);
        try
        {
            while (pending.Count > 0)
            {
                string current = pending.Pop();
                string[] files;
                try { files = Directory.GetFiles(current); }
                catch (UnauthorizedAccessException) { continue; }
                catch (IOException) { continue; }
                object folderObject = null;
                try
                {
                    dynamic shellFolder = null;
                    foreach (string file in files)
                    {
                        string extension = System.IO.Path.GetExtension(file);
                        if (!AudioExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase)) continue;
                        long length = 0, ticks = 0;
                        try
                        {
                            FileInfo info = new FileInfo(file);
                            length = info.Length;
                            ticks = info.LastWriteTimeUtc.Ticks;
                        }
                        catch
                        {
                        }
                        seen.Add(file);
                        Track cached = ticks != 0 ? ScanCache.Find(file, length, ticks) : null;
                        if (cached != null)
                        {
                            results.Add(cached);
                            continue;
                        }
                        Track track = new Track { Path = file, Format = extension.TrimStart('.').ToUpperInvariant() };
                        bool parsed = false;
                        if (String.Equals(extension, ".flac", StringComparison.OrdinalIgnoreCase))
                        {
                            try { parsed = TagReader.ReadFlac(file, track); }
                            catch { parsed = false; }
                        }
                        if (!parsed)
                        {
                            if (shell == null && shellType != null) shell = Activator.CreateInstance(shellType);
                            if (shellFolder == null && shell != null)
                            {
                                shellFolder = shell.NameSpace(current);
                                folderObject = (object)shellFolder;
                            }
                            TagReader.ReadShell(shellFolder, file, track);
                        }
                        FinishTrack(track);
                        if (ticks != 0) ScanCache.Store(track, length, ticks);
                        results.Add(track);
                    }
                }
                finally
                {
                    if (folderObject != null && Marshal.IsComObject(folderObject)) Marshal.ReleaseComObject(folderObject);
                }
                string[] folders;
                try { folders = Directory.GetDirectories(current); }
                catch (UnauthorizedAccessException) { continue; }
                catch (IOException) { continue; }
                foreach (string child in folders) pending.Push(child);
            }
        }
        finally
        {
            if (shell != null && Marshal.IsComObject((object)shell)) Marshal.FinalReleaseComObject((object)shell);
        }
        ScanCache.Finish(root, seen);
    }

    private static void FinishTrack(Track track)
    {
        if (String.IsNullOrWhiteSpace(track.Title)) track.Title = System.IO.Path.GetFileNameWithoutExtension(track.Path);
        track.ArtistMissing = String.IsNullOrWhiteSpace(track.Artist);
        track.AlbumMissing = String.IsNullOrWhiteSpace(track.Album);
        if (track.ArtistMissing) track.Artist = Texts["id"]["unknownArtist"];
        if (track.AlbumMissing) track.Album = Texts["id"]["unknownAlbum"];
        if (track.Genre == null) track.Genre = "";
    }

    // ───── Playback ─────

    private void PlayTrack(Track track, bool fromView)
    {
        if (track == null) return;
        if (fromView)
        {
            StartPlayback(OrderedTracks(), track);
            return;
        }
        PlayCore(track, true);
    }

    // Starts a new play order (the visible list or one album) at the given song.
    private void StartPlayback(List<Track> list, Track start)
    {
        playbackList = list;
        shufflePlayed.Clear();
        failureStreak = 0;
        plannedNext = null;
        PlayCore(start, false);
    }

    private void PlayCore(Track track, bool skipOnFailure)
    {
        if (JamIntercept(track)) return;
        if (!track.IsOnline && !File.Exists(track.Path))
        {
            SetStatus("fileMissing", track.Path);
            return;
        }
        if (currentTrack != null && currentTrack != track)
        {
            history.Add(currentTrack);
            if (history.Count > 200) history.RemoveAt(0);
        }
        if (track.IsOnline)
        {
            PlayOnline(track, TimeSpan.Zero, false, skipOnFailure);
            return;
        }
        try
        {
            engine.Play(track, TimeSpan.Zero);
            failureStreak = 0;
        }
        catch (Exception ex)
        {
            HandleOpenFailure(track, ex, skipOnFailure);
        }
    }

    // Connects without blocking the window; the song shows as current right away.
    private void PlayOnline(Track track, TimeSpan startAt, bool paused, bool skipOnFailure)
    {
        if (currentTrack != null && currentTrack != track) currentTrack.IsNowPlaying = false;
        currentTrack = track;
        plannedNext = null;
        engine.PlayOnline(track, startAt, paused, delegate(Exception error)
        {
            HandleOpenFailure(track, error, skipOnFailure);
        });
        playButton.Content = paused ? "▶" : "❚❚";
        SetStatus("connectingTo", track.Title);
        LoadCover(track);
        MarkPlayingStation();
        UpdateNowPlaying();
        if (track.IsRadio && startAt == TimeSpan.Zero && !paused)
        {
            string id = track.Path.Substring(Track.RadioPrefix.Length);
            ThreadPool.QueueUserWorkItem(delegate { RadioBrowser.Click(id); });
        }
    }

    private void HandleOpenFailure(Track track, Exception error, bool skipOnFailure)
    {
        currentTrack = track;
        ShowPlaybackError(error);
        failureStreak++;
        if (!skipOnFailure || failureStreak >= 5 || track.IsRadio) return;
        plannedNext = null;
        Track next = ComputeNext();
        if (next != null && next != track) PlayCore(next, true);
    }

    // Highlights the album tile of the song that is playing (null clears it).
    private void MarkPlayingAlbum(Track track)
    {
        foreach (AlbumItem album in albumItems.Values)
        {
            album.IsNowPlaying = track != null && String.Equals(album.Key, track.AlbumKey, StringComparison.CurrentCultureIgnoreCase);
        }
    }

    private void HandleTrackStarted(Track track)
    {
        if (currentTrack != null && currentTrack != track) currentTrack.IsNowPlaying = false;
        if (currentTrack != null && currentTrack != track && history.LastOrDefault() != currentTrack)
            history.Add(currentTrack);
        currentTrack = track;
        track.IsNowPlaying = true;
        failureStreak = 0;
        MarkPlayingAlbum(track);
        MarkPlayingStation();
        int queued = queue.IndexOf(track);
        if (queued == 0) queue.RemoveAt(0);
        if (shuffle) shufflePlayed.Add(track);
        if (track.DurationSeconds <= 0)
        {
            track.DurationSeconds = engine.Duration.TotalSeconds;
        }
        playButton.Content = "❚❚";
        SetStatus("playing", track.IsOnline ? track.StationName ?? track.Title : track.Path);
        LoadCover(track);
        plannedNext = null;
        UpdateNext(true);
        ExtendWithAutoplay(track);
        LyricsTrackChanged();
        if (visibleTracks.Contains(track))
        {
            trackGrid.SelectedItem = track;
            trackGrid.ScrollIntoView(track);
        }
    }

    private void HandlePlaybackEnded()
    {
        if (JamEnded()) return;
        Track next = plannedNext ?? ComputeNext();
        if (next != null)
        {
            PlayTrack(next, false);
            return;
        }
        HandleStopped();
    }

    private void HandleStopped()
    {
        playButton.Content = "▶";
        MarkPlayingStation();
        if (currentTrack != null) currentTrack.IsNowPlaying = false;
        MarkPlayingAlbum(null);
        seekSlider.Value = 0;
        elapsedText.Text = "0:00";
        SetStatus("stopped", "");
        UpdateNowPlaying();
    }

    private void HandlePlaybackFailed(Exception error)
    {
        playButton.Content = "▶";
        ShowPlaybackError(error);
    }

    private void ShowPlaybackError(Exception error)
    {
        playButton.Content = "▶";
        SetStatus("playbackFailure", currentTrack != null && currentTrack.IsOnline ? DescribeOnlineError(error) : error.Message);
        MarkPlayingStation();
        UpdateNowPlaying();
    }

    // The songs to pick from. Shuffling a single would have nothing to shuffle, so it goes on with the whole library.
    private List<Track> PlayOrder()
    {
        bool radio = currentTrack != null && currentTrack.IsRadio;
        if (shuffle && !radio && playbackList.Count <= 1 && allTracks.Count > 1) return allTracks;
        return playbackList.Count > 0 ? playbackList : OrderedTracks();
    }

    // Decides what plays after the current song: queue first, then repeat/shuffle/list order.
    private Track ComputeNext()
    {
        // In a Jam the next song comes from the shared queue, never from here.
        if (InJam) return null;
        if (queue.Count > 0) return queue[0];
        // A station never ends by itself; Next then goes to the following station in the list.
        if (currentTrack == null || currentTrack.IsRadio) return null;
        if (repeatMode == 2) return currentTrack;
        List<Track> list = PlayOrder();
        if (list.Count == 0) return null;
        if (shuffle)
        {
            if (plannedNext != null && plannedNext != currentTrack && list.Contains(plannedNext)) return plannedNext;
            List<Track> candidates = list.Where(t => t != currentTrack && !shufflePlayed.Contains(t)).ToList();
            if (candidates.Count == 0)
            {
                if (repeatMode != 1) return null;
                shufflePlayed.Clear();
                candidates = list.Where(t => t != currentTrack).ToList();
                if (candidates.Count == 0) return currentTrack;
            }
            return candidates[random.Next(candidates.Count)];
        }
        int index = list.IndexOf(currentTrack);
        if (index < 0) return list[0];
        if (index + 1 < list.Count) return list[index + 1];
        return repeatMode == 1 ? list[0] : null;
    }

    private void UpdateNext()
    {
        UpdateNext(false);
    }

    private void UpdateNext(bool force)
    {
        Track next = ComputeNext();
        if (force || next != plannedNext)
        {
            plannedNext = next;
            engine.PrepareNext(currentTrack != null && currentTrack.IsRadio ? null : next);
        }
        UpdateNowPlaying();
    }

    private void TogglePlayback()
    {
        if (JamTogglePlayback()) return;
        if (engine.IsOpening || (engine.IsActive && currentTrack != null && currentTrack.IsRadio))
        {
            // Live radio cannot be paused: it stops here and reconnects to what is on air when resumed.
            engine.Stop();
            playButton.Content = "▶";
            MarkPlayingStation();
            SetStatus("paused", "");
            return;
        }
        if (!engine.IsActive)
        {
            if (currentTrack != null) PlayTrack(currentTrack, playbackList.Count == 0);
            else if (trackGrid.SelectedItem is Track) PlayTrack((Track)trackGrid.SelectedItem, true);
            else if (visibleTracks.Count > 0) PlayTrack(OrderedTracks()[0], true);
            return;
        }
        if (engine.IsPlaying)
        {
            engine.Pause();
            playButton.Content = "▶";
            SetStatus("paused", "");
        }
        else
        {
            engine.Resume();
            playButton.Content = "❚❚";
            if (currentTrack != null) SetStatus("playing", currentTrack.IsOnline ? currentTrack.Title : currentTrack.Path);
        }
    }

    private void PlayNextManual()
    {
        if (JamSkip(true)) return;
        Track next = plannedNext ?? ComputeNext();
        if (next == null || next == currentTrack)
        {
            List<Track> list = PlayOrder();
            int index = currentTrack == null ? -1 : list.IndexOf(currentTrack);
            if (list.Count == 0) return;
            next = list[(index + 1) % list.Count];
        }
        PlayTrack(next, false);
    }

    private void PlayPrevious()
    {
        if (JamSkip(false)) return;
        if (currentTrack == null) return;
        if (engine.IsActive && !currentTrack.IsRadio && engine.Position.TotalSeconds > 3)
        {
            engine.Seek(TimeSpan.Zero);
            return;
        }
        Track previous = null;
        if (shuffle && history.Count > 0)
        {
            previous = history[history.Count - 1];
            history.RemoveAt(history.Count - 1);
        }
        else
        {
            List<Track> list = PlayOrder();
            int index = list.IndexOf(currentTrack);
            if (index > 0) previous = list[index - 1];
            else if (list.Count > 0) previous = list[list.Count - 1];
        }
        if (previous == null) return;
        Track before = currentTrack;
        PlayTrack(previous, false);
        if (shuffle && history.Count > 0 && history[history.Count - 1] == before) history.RemoveAt(history.Count - 1);
    }

    private void ToggleFavorite(object sender, RoutedEventArgs args)
    {
        if (currentTrack == null || currentTrack.IsRadio) return;
        if (!favorites.Add(currentTrack.Path)) favorites.Remove(currentTrack.Path);
        RefreshTracks();
        SaveState();
    }

    private void SetToggleColor(Button button, bool active)
    {
        button.Foreground = active ? AccentBrush : MakeBrush("#898792");
    }

    private void UpdatePlaybackProgress(object sender, EventArgs args)
    {
        SyncDiscord();
        TickListening();
        bool radio = currentTrack != null && currentTrack.IsRadio;
        if (seekSlider.IsEnabled == radio) seekSlider.IsEnabled = !radio;
        if (radio)
        {
            seekSlider.Value = 0;
            elapsedText.Text = FormatTime(engine.Position.TotalSeconds);
            durationText.Text = T("live");
            return;
        }
        if (!engine.IsActive) return;
        double position = engine.Position.TotalSeconds;
        double duration = engine.Duration.TotalSeconds;
        if (duration <= 0 && currentTrack != null) duration = currentTrack.DurationSeconds;
        seekSlider.Maximum = Math.Max(1, duration);
        if (!isSeeking) seekSlider.Value = Math.Min(position, seekSlider.Maximum);
        elapsedText.Text = FormatTime(position);
        durationText.Text = FormatTime(duration);
    }

    public static string FormatTime(double seconds)
    {
        if (Double.IsNaN(seconds) || seconds < 0) seconds = 0;
        TimeSpan time = TimeSpan.FromSeconds(seconds);
        return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");
    }

    private static string FormatLongTime(double seconds)
    {
        TimeSpan time = TimeSpan.FromSeconds(seconds);
        if (time.TotalDays >= 1) return String.Format("{0}d {1}h {2}m", (int)time.TotalDays, time.Hours, time.Minutes);
        return String.Format("{0}h {1}m", (int)time.TotalHours, time.Minutes);
    }

    public static string FormatKhz(int sampleRate)
    {
        return (sampleRate / 1000.0).ToString("0.###", CultureInfo.InvariantCulture);
    }

    // ───── Input ─────

    private void HandleKeyDown(object sender, KeyEventArgs args)
    {
        bool control = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        bool typing = Keyboard.FocusedElement is TextBoxBase || Keyboard.FocusedElement is PasswordBox;
        if (IsServerDialogOpen)
        {
            if (args.Key == Key.Enter && !serverCancelButton.IsKeyboardFocused) ConnectServer();
            else if (args.Key == Key.Escape) CloseServerDialog();
            else return;
            args.Handled = args.Key == Key.Escape || !serverCancelButton.IsKeyboardFocused;
            return;
        }
        if (IsDialogOpen)
        {
            // While a dialog is open only Enter and Esc do something; other keys go to its text box.
            if (args.Key == Key.Enter)
            {
                ConfirmDialog();
                args.Handled = true;
            }
            else if (args.Key == Key.Escape)
            {
                CloseDialog();
                args.Handled = true;
            }
            return;
        }
        if (args.Key == Key.OemComma && control)
        {
            if (IsSettingsOpen) CloseSettings();
            else ShowSettings();
            args.Handled = true;
        }
        else if (args.Key == Key.Escape && IsSettingsOpen)
        {
            CloseSettings();
            args.Handled = true;
        }
        else if (args.Key == Key.E && control)
        {
            if (IsSettingsOpen) CloseSettings();
            ToggleEqualizerPanel();
            args.Handled = true;
        }
        else if (args.Key == Key.L && control)
        {
            ToggleLyrics();
            args.Handled = true;
        }
        else if (args.Key == Key.Escape && IsLyricsOpen && !typing)
        {
            ToggleLyrics();
            args.Handled = true;
        }
        else if (args.Key == Key.N && control)
        {
            PromptNewPlaylist(null);
            args.Handled = true;
        }
        else if (args.Key == Key.Escape && eqPanel.Visibility == Visibility.Visible && !typing)
        {
            ToggleEqualizerPanel();
            args.Handled = true;
        }
        else if (args.Key == Key.Delete && !typing && IsPlaylistMode() && trackGrid.IsKeyboardFocusWithin)
        {
            RemoveSelectedFromPlaylist();
            args.Handled = true;
        }
        else if (args.Key == Key.System && (args.SystemKey == Key.Up || args.SystemKey == Key.Down) && !typing && CanArrangePlaylist())
        {
            MoveSelectionInPlaylist(args.SystemKey == Key.Up ? -1 : 1);
            args.Handled = true;
        }
        else if (args.Key == Key.O && control)
        {
            ChooseMusicFolder();
            args.Handled = true;
        }
        else if (args.Key == Key.F && control)
        {
            searchBox.Focus();
            searchBox.SelectAll();
            args.Handled = true;
        }
        else if ((args.Key == Key.Space && !typing) || args.Key == Key.MediaPlayPause)
        {
            TogglePlayback();
            args.Handled = true;
        }
        else if ((args.Key == Key.Right && control && !typing) || args.Key == Key.MediaNextTrack)
        {
            PlayNextManual();
            args.Handled = true;
        }
        else if ((args.Key == Key.Left && control && !typing) || args.Key == Key.MediaPreviousTrack)
        {
            PlayPrevious();
            args.Handled = true;
        }
        else if (args.Key == Key.Enter && !typing && trackGrid.IsKeyboardFocusWithin && trackGrid.SelectedItem is Track)
        {
            PlayTrack((Track)trackGrid.SelectedItem, true);
            args.Handled = true;
        }
        else if (args.Key == Key.Enter && !typing && IsRadioMode && stationList.IsKeyboardFocusWithin && stationList.SelectedItem is StationItem)
        {
            PlayStation((StationItem)stationList.SelectedItem);
            args.Handled = true;
        }
        else if (args.Key == Key.Enter && !typing && albumGrid.IsKeyboardFocusWithin && albumGrid.SelectedItem is AlbumItem)
        {
            OpenAlbum((AlbumItem)albumGrid.SelectedItem);
            args.Handled = true;
        }
        else if (args.Key == Key.Escape && searchBox.IsKeyboardFocusWithin)
        {
            searchBox.Text = "";
            trackGrid.Focus();
            args.Handled = true;
        }
        else if ((args.Key == Key.Escape || args.Key == Key.Back) && !typing && selectedAlbum != null)
        {
            CloseAlbum();
            albumGrid.Focus();
            args.Handled = true;
        }
    }

    private void HandleDragOver(object sender, DragEventArgs args)
    {
        // Files from Explorer can be dropped anywhere; songs dragged inside the app only onto playlists.
        args.Effects = args.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        args.Handled = true;
    }

    // Dropped folders and songs join the library (and the open playlist); dropped .m3u/.m3u8 files become playlists.
    private void HandleDrop(object sender, DragEventArgs args)
    {
        if (!args.Data.GetDataPresent(DataFormats.FileDrop)) return;
        string[] paths = (string[])args.Data.GetData(DataFormats.FileDrop);
        PlaylistData imported = null;
        foreach (string path in paths)
        {
            string extension = System.IO.Path.GetExtension(path);
            if (File.Exists(path) && (String.Equals(extension, ".m3u", StringComparison.OrdinalIgnoreCase) || String.Equals(extension, ".m3u8", StringComparison.OrdinalIgnoreCase)))
                imported = ImportPlaylistFile(path) ?? imported;
            else if (Directory.Exists(path)) RegisterFolder(path);
            else if (File.Exists(path) && AudioExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
                RegisterFolder(System.IO.Path.GetDirectoryName(path));
        }
        if (imported != null) OpenPlaylist(imported);
        else if (IsPlaylistMode())
        {
            List<string> songs = CollectDroppedAudio(paths);
            if (songs.Count > 0) AddToPlaylist(currentPlaylist, songs);
        }
        args.Handled = true;
    }
}
