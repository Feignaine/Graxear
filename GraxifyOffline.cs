using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using NAudio.Wave;

// Songs saved to play without internet, like the offline mode of other streaming apps: YouTube Music songs and songs
// from the music server. They are kept in Graxify's data folder, scrambled with a key of this installation, so they are
// not music files that play anywhere else or can be shared; only Graxify plays them.
internal static class OfflineStore
{
    private const int PadSize = 4096;
    private static readonly object gate = new object();
    private static readonly HashSet<string> saved = new HashSet<string>(StringComparer.Ordinal);
    private static string folder;
    private static byte[] pad;

    public static string Folder { get { return folder; } }

    public static void Init(string dataDirectory)
    {
        folder = Path.Combine(dataDirectory, "Offline");
        Directory.CreateDirectory(folder);
        string keyFile = Path.Combine(folder, "key");
        byte[] key = File.Exists(keyFile) ? File.ReadAllBytes(keyFile) : null;
        if (key == null || key.Length < 16)
        {
            key = new byte[32];
            using (RandomNumberGenerator random = RandomNumberGenerator.Create()) random.GetBytes(key);
            File.WriteAllBytes(keyFile, key);
        }
        pad = new byte[PadSize];
        using (SHA256 sha = SHA256.Create())
        {
            for (int block = 0; block < PadSize / 32; block++)
            {
                byte[] input = key.Concat(BitConverter.GetBytes(block)).ToArray();
                Buffer.BlockCopy(sha.ComputeHash(input), 0, pad, block * 32, 32);
            }
        }
        string list = Path.Combine(folder, "saved.txt");
        lock (gate)
        {
            saved.Clear();
            if (File.Exists(list))
                foreach (string line in File.ReadAllLines(list, Encoding.UTF8))
                    if (line.Length > 0 && File.Exists(FileOf(line))) saved.Add(line);
        }
        // Pieces of songs that were still being saved when Graxify closed.
        foreach (string part in Directory.GetFiles(folder, "*.part"))
        {
            try { File.Delete(part); }
            catch { }
        }
    }

    public static bool CanSave(Track track)
    {
        return track != null && (track.IsYouTube || track.IsServer);
    }

    public static bool Has(string path)
    {
        if (folder == null || path == null) return false;
        lock (gate) return saved.Contains(path);
    }

    public static List<string> Saved()
    {
        lock (gate) return saved.ToList();
    }

    public static long Size()
    {
        try { return folder == null ? 0 : Directory.GetFiles(folder, "*.gxo").Sum(file => new FileInfo(file).Length); }
        catch { return 0; }
    }

    private static string FileOf(string path)
    {
        using (SHA1 sha = SHA1.Create())
        {
            string name = String.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(path)).Select(b => b.ToString("x2")));
            return Path.Combine(folder, name + ".gxo");
        }
    }

    private static void WriteList()
    {
        List<string> list;
        lock (gate) list = saved.ToList();
        File.WriteAllLines(Path.Combine(folder, "saved.txt"), list, new UTF8Encoding(false));
    }

    internal static void Scramble(byte[] buffer, int offset, int count, long position)
    {
        for (int i = 0; i < count; i++) buffer[offset + i] ^= pad[(int)((position + i) % PadSize)];
    }

    // Formats Windows plays itself are saved as they are; the server converts the others to MP3, like when streaming.
    private static readonly string[] PlayableFormats = { "FLAC", "MP3", "AAC", "WAV", "WMA", "ALAC" };

    // Saves one song. Blocks, so never call it on the UI thread. progress gets 0..1; cancelled is asked now and then.
    public static void Save(Track track, Action<double> progress, Func<bool> cancelled)
    {
        if (Has(track.Path)) return;
        HttpWebResponse response = null;
        if (track.IsYouTube)
        {
            string id = YouTubeMusic.IdOf(track);
            for (int attempt = 0; response == null; attempt++)
            {
                string url = YouTubeMusic.AudioUrl(id);
                Match size = Regex.Match(url, @"[?&]clen=(\d+)");
                if (size.Success) url += "&range=0-" + (Int64.Parse(size.Groups[1].Value, CultureInfo.InvariantCulture) - 1);
                HttpWebRequest request = Web.Create(url, 20000);
                request.UserAgent = YouTubeMusic.VisionAgent;
                try { response = (HttpWebResponse)request.GetResponse(); }
                catch (WebException ex)
                {
                    HttpWebResponse refused = ex.Response as HttpWebResponse;
                    if (attempt >= 2 || refused == null || ((int)refused.StatusCode != 403 && (int)refused.StatusCode != 410)) throw;
                    YouTubeMusic.Forget(id);
                    Thread.Sleep(400 * (attempt + 1));
                }
            }
        }
        else
        {
            ServerConfig config = ServerConfig.Current;
            if (config == null) throw new InvalidOperationException("No music server is connected.");
            string format = PlayableFormats.Contains(track.Format) ? "format=raw" : "format=mp3&maxBitRate=320";
            response = (HttpWebResponse)Web.Create(config.Api("stream", format + "&id=" + Uri.EscapeDataString(track.Path.Substring(Track.ServerPrefix.Length))), 20000).GetResponse();
        }
        string target = FileOf(track.Path);
        string part = target + ".part";
        using (response)
        {
            string type = (response.ContentType ?? "").ToLowerInvariant();
            if (type.Contains("json") || type.Contains("xml") || type.Contains("html")) throw new IOException("The song was not sent.");
            long length = response.ContentLength;
            long written = 0;
            using (Stream input = response.GetResponseStream())
            using (FileStream output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                byte[] buffer = new byte[65536];
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (cancelled()) break;
                    Scramble(buffer, 0, read, written);
                    output.Write(buffer, 0, read);
                    written += read;
                    if (length > 0) progress(Math.Min(1.0, (double)written / length));
                }
            }
            if (cancelled() || written == 0 || (length > 0 && written != length))
            {
                try { File.Delete(part); }
                catch { }
                if (cancelled()) return;
                throw new IOException("The download stopped before the end.");
            }
        }
        if (File.Exists(target)) File.Delete(target);
        File.Move(part, target);
        lock (gate) saved.Add(track.Path);
        WriteList();
    }

    public static void Remove(IEnumerable<string> paths)
    {
        foreach (string path in paths.ToList())
        {
            lock (gate) saved.Remove(path);
            try { File.Delete(FileOf(path)); }
            catch { }
        }
        WriteList();
    }

    public static void RemoveAll()
    {
        lock (gate) saved.Clear();
        foreach (string file in Directory.GetFiles(folder, "*.gxo").Concat(Directory.GetFiles(folder, "*.part")))
        {
            try { File.Delete(file); }
            catch { }
        }
        WriteList();
    }

    // A saved song, ready for the player.
    public static TrackSegment Open(TrackSegment segment)
    {
        Stream stream = new ScrambledFile(FileOf(segment.Track.Path));
        try
        {
            WaveStream reader = null;
            if (segment.Track.IsServer && segment.Track.Format == "FLAC")
            {
                try { reader = new FlacReader(stream, false); }
                catch (NotSupportedException) { }
                catch (InvalidDataException) { }
                if (reader == null) stream.Position = 0;
            }
            if (reader == null)
            {
                MediaFoundationReader.MediaFoundationReaderSettings settings = new MediaFoundationReader.MediaFoundationReaderSettings();
                settings.RequestFloatOutput = true;
                reader = new StreamMediaFoundationReader(stream, settings);
            }
            segment.Reader = reader;
            segment.Samples = reader.ToSampleProvider();
            segment.Saved = stream;
            return segment;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }
}

// Reads a saved song back as the original bytes.
internal sealed class ScrambledFile : Stream
{
    private readonly FileStream file;

    public ScrambledFile(string path)
    {
        file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 65536);
    }

    public override bool CanRead { get { return true; } }
    public override bool CanSeek { get { return true; } }
    public override bool CanWrite { get { return false; } }
    public override long Length { get { return file.Length; } }

    public override long Position
    {
        get { return file.Position; }
        set { file.Position = value; }
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        long at = file.Position;
        int read = file.Read(buffer, offset, count);
        if (read > 0) OfflineStore.Scramble(buffer, offset, read, at);
        return read;
    }

    public override long Seek(long offset, SeekOrigin origin) { return file.Seek(offset, origin); }
    public override void Flush() { }
    public override void SetLength(long value) { throw new NotSupportedException(); }
    public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }

    protected override void Dispose(bool disposing)
    {
        if (disposing) file.Dispose();
        base.Dispose(disposing);
    }
}

internal static class OfflineTexts
{
    private static readonly Dictionary<string, string> English = new Dictionary<string, string>
    {
        { "offNav", "⤓    Downloads" }, { "offPage", "Downloads" }, { "offEyebrow", "OFFLINE" },
        { "offMenuSave", "Download for offline" }, { "offMenuRemove", "Remove download" }, { "offMenuCancel", "Cancel download" },
        { "offMenuSavePlaylist", "Download playlist" },
        { "offStarted", "Downloading {0} songs for offline listening…" }, { "offProgress", "Downloading {0} of {1}: {2}" },
        { "offDone", "{0} songs ready to play offline" }, { "offFailed", "{0} songs could not be downloaded: {1}" },
        { "offRemoved", "Download removed" }, { "offNothing", "Only YouTube Music and music-server songs can be downloaded; songs on this PC already play offline." },
        { "offEmptyTitle", "Nothing downloaded yet" },
        { "offEmptyHint", "Right-click a YouTube Music or server song and choose Download for offline, or download a whole playlist from its menu. Downloaded songs play without internet. They stay inside Graxify; they are not music files." },
        { "offSummary", "{0} downloaded · {1}" }, { "offRemoveAll", "Remove all downloads" },
        { "offRemoveAllAsk", "Remove all {0} downloaded songs ({1})? You can download them again later." },
    };

    private static readonly Dictionary<string, string> Indonesian = new Dictionary<string, string>
    {
        { "offNav", "⤓    Download" }, { "offPage", "Download" }, { "offEyebrow", "OFFLINE" },
        { "offMenuSave", "Download untuk offline" }, { "offMenuRemove", "Hapus download" }, { "offMenuCancel", "Batalkan download" },
        { "offMenuSavePlaylist", "Download playlist" },
        { "offStarted", "Mendownload {0} lagu untuk diputar offline…" }, { "offProgress", "Mendownload {0} dari {1}: {2}" },
        { "offDone", "{0} lagu siap diputar offline" }, { "offFailed", "{0} lagu gagal didownload: {1}" },
        { "offRemoved", "Download dihapus" }, { "offNothing", "Hanya lagu YouTube Music dan music server yang bisa didownload; lagu di PC ini sudah bisa diputar offline." },
        { "offEmptyTitle", "Belum ada yang didownload" },
        { "offEmptyHint", "Klik kanan lagu YouTube Music atau server lalu pilih Download untuk offline, atau download satu playlist dari menunya. Lagu yang didownload bisa diputar tanpa internet. Disimpan di dalam Graxify, bukan sebagai file musik." },
        { "offSummary", "{0} didownload · {1}" }, { "offRemoveAll", "Hapus semua download" },
        { "offRemoveAllAsk", "Hapus semua {0} lagu yang didownload ({1})? Nanti bisa didownload lagi." },
    };

    public static string Get(string language, string key)
    {
        string text;
        if (language == "id" && Indonesian.TryGetValue(key, out text)) return text;
        return English.TryGetValue(key, out text) ? text : key;
    }
}

internal sealed partial class PlayerWindow
{
    private readonly object offlineGate = new object();
    private readonly List<Track> offlineQueue = new List<Track>();
    private Thread offlineWorker;
    private volatile Track offlineCurrent;
    private volatile bool offlineCancel;
    private int offlineTotal;
    private int offlineFinished;
    private Button offlineButton;
    private MenuItem menuOffline;

    private bool IsOfflineMode { get { return libraryMode == "Downloads"; } }

    private string TO(string key)
    {
        return OfflineTexts.Get(language, key);
    }

    private Button MakeOfflineButton()
    {
        offlineButton = MakeButton("", "Transparent", "#DEDDE3", new Thickness(12, 9, 12, 9));
        offlineButton.HorizontalContentAlignment = HorizontalAlignment.Left;
        offlineButton.Click += delegate { SetLibraryMode("Downloads"); };
        return offlineButton;
    }

    private void UpdateOfflinePage()
    {
        if (offlineButton == null) return;
        offlineButton.Content = TO("offNav");
        offlineButton.Background = MakeBrush(IsOfflineMode ? "#26223A" : "Transparent");
        offlineButton.Foreground = MakeBrush(IsOfflineMode ? "#D4CCF5" : "#DEDDE3");
        if (menuOffline != null) menuOffline.Header = TO("offMenuSave");
    }

    private IEnumerable<Track> OfflineTracks()
    {
        HashSet<string> paths = new HashSet<string>(OfflineStore.Saved());
        return allTracks.Where(track => paths.Contains(track.Path)).Concat(youTubeTracks.Values.Where(track => paths.Contains(track.Path)));
    }

    private bool OfflineBusy(Track track)
    {
        lock (offlineGate) return offlineCurrent == track || offlineQueue.Contains(track);
    }

    // The song menu: download, or remove the download of, the selected songs.
    private void SetupOfflineMenu(ContextMenu menu)
    {
        menuOffline = new MenuItem();
        menuOffline.Click += delegate
        {
            List<Track> selection = SelectedTracks().Where(OfflineStore.CanSave).ToList();
            if (selection.Count == 0)
            {
                ShowMessage(TO("offNothing"));
                return;
            }
            if (selection.All(track => OfflineStore.Has(track.Path) || OfflineBusy(track))) RemoveOffline(selection);
            else SaveOffline(selection);
        };
        menu.Items.Add(menuOffline);
        menu.Opened += delegate
        {
            List<Track> selection = SelectedTracks().Where(OfflineStore.CanSave).ToList();
            menuOffline.Visibility = selection.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            menuOffline.Header = selection.Count > 0 && selection.All(track => OfflineStore.Has(track.Path)) ? TO("offMenuRemove")
                : selection.Count > 0 && selection.All(track => OfflineStore.Has(track.Path) || OfflineBusy(track)) ? TO("offMenuCancel")
                : TO("offMenuSave");
        };
    }

    private void SaveOffline(IEnumerable<Track> tracks)
    {
        List<Track> wanted = tracks.Where(OfflineStore.CanSave).Select(track => track.IsYouTube ? RememberYouTube(track) : track)
            .Where(track => !OfflineStore.Has(track.Path) && !OfflineBusy(track)).Distinct().ToList();
        if (wanted.Count == 0)
        {
            if (!tracks.Any(OfflineStore.CanSave)) ShowMessage(TO("offNothing"));
            return;
        }
        SaveState(); // the YouTube songs are remembered with the downloads
        lock (offlineGate)
        {
            if (offlineWorker == null)
            {
                offlineTotal = 0;
                offlineFinished = 0;
            }
            offlineQueue.AddRange(wanted);
            offlineTotal += wanted.Count;
            if (offlineWorker != null) return;
            offlineWorker = new Thread(OfflineWork) { IsBackground = true, Name = "Graxify downloads" };
            offlineWorker.Start();
        }
        ShowMessage(String.Format(TO("offStarted"), wanted.Count));
    }

    private void OfflineWork()
    {
        int ready = 0, failed = 0;
        string problem = null;
        while (true)
        {
            Track track;
            int number;
            lock (offlineGate)
            {
                if (offlineQueue.Count == 0)
                {
                    offlineWorker = null;
                    offlineCurrent = null;
                    break;
                }
                track = offlineQueue[0];
                offlineQueue.RemoveAt(0);
                offlineCurrent = track;
                offlineCancel = false;
                number = ++offlineFinished;
            }
            int total = offlineTotal;
            Dispatcher.BeginInvoke(new Action(delegate { ShowMessage(String.Format(TO("offProgress"), number, total, track.Title)); }));
            try
            {
                OfflineStore.Save(track, delegate { }, () => offlineCancel);
                if (OfflineStore.Has(track.Path)) ready++;
            }
            catch (Exception ex)
            {
                failed++;
                problem = ex.Message;
            }
            Dispatcher.BeginInvoke(new Action(delegate { if (IsOfflineMode) RefreshTracks(); else trackGrid.Items.Refresh(); }));
        }
        int done = ready, bad = failed;
        string why = problem;
        Dispatcher.BeginInvoke(new Action(delegate
        {
            if (bad > 0) ShowMessage(String.Format(TO("offFailed"), bad, why));
            else if (done > 0) ShowMessage(String.Format(TO("offDone"), done));
            RefreshTracks();
        }));
    }

    private void RemoveOffline(IEnumerable<Track> tracks)
    {
        List<Track> list = tracks.ToList();
        lock (offlineGate)
        {
            offlineQueue.RemoveAll(list.Contains);
            if (offlineCurrent != null && list.Contains(offlineCurrent)) offlineCancel = true;
        }
        OfflineStore.Remove(list.Select(track => track.Path));
        ShowMessage(TO("offRemoved"));
        RefreshTracks();
    }

    private void RemoveAllOffline()
    {
        int count = OfflineStore.Saved().Count;
        if (count == 0) return;
        if (MessageBox.Show(this, String.Format(TO("offRemoveAllAsk"), count, FormatSize(OfflineStore.Size())), TO("offRemoveAll"),
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        lock (offlineGate)
        {
            offlineQueue.Clear();
            offlineCancel = true;
        }
        OfflineStore.RemoveAll();
        ShowMessage(TO("offRemoved"));
        RefreshTracks();
    }

    private static string FormatSize(long bytes)
    {
        if (bytes >= 1L << 30) return (bytes / (double)(1L << 30)).ToString("0.0", CultureInfo.CurrentCulture) + " GB";
        return (bytes / (double)(1L << 20)).ToString("0", CultureInfo.CurrentCulture) + " MB";
    }
}
