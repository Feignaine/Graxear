// Online features: streaming from a Subsonic-compatible music server (Navidrome, Jellyfin, Gonic…) and
// internet radio (radio-browser.info). The player itself is in GraxifyApp.cs.
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Net;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using NAudio.Wave;

// ───────────────────────────── HTTP and JSON helpers ─────────────────────────────

internal static class Web
{
    public static readonly string UserAgent = "Graxify/" + AppInfo.Version + " (Windows; +" + AppInfo.ProjectUrl + ")";

    static Web()
    {
        ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;  // TLS 1.2
        // The default of two connections per server would make covers wait for songs that are still downloading.
        ServicePointManager.DefaultConnectionLimit = Math.Max(16, ServicePointManager.DefaultConnectionLimit);
    }

    public static HttpWebRequest Create(string url, int timeout)
    {
        HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
        request.UserAgent = UserAgent;
        request.Timeout = timeout;
        request.ReadWriteTimeout = timeout * 2;
        return request;
    }

    public static byte[] GetBytes(string url, int timeout, int limit)
    {
        HttpWebRequest request = Create(url, timeout);
        request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
        using (WebResponse response = request.GetResponse())
        using (Stream stream = response.GetResponseStream())
        using (MemoryStream result = new MemoryStream())
        {
            byte[] buffer = new byte[32768];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                result.Write(buffer, 0, read);
                if (result.Length > limit)
                {
                    request.Abort();
                    throw new IOException("The reply is too large.");
                }
            }
            return result.ToArray();
        }
    }

    public static object GetJson(string url, int timeout)
    {
        return ParseJson(Encoding.UTF8.GetString(GetBytes(url, timeout, 64 * 1024 * 1024)));
    }

    public static object ParseJson(string text)
    {
        return new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue }.DeserializeObject(text);
    }

    public static object Child(object node, string key)
    {
        IDictionary<string, object> map = node as IDictionary<string, object>;
        object value;
        return map != null && map.TryGetValue(key, out value) ? value : null;
    }

    public static IEnumerable<object> Items(object node)
    {
        if (node is IDictionary<string, object>) return new[] { node };
        IEnumerable list = node as IEnumerable;
        return list == null || node is string ? new object[0] : list.Cast<object>();
    }

    public static string Text(object node, string key)
    {
        object value = Child(node, key);
        return value == null ? "" : Convert.ToString(value, CultureInfo.InvariantCulture).Trim();
    }

    public static double Number(object node, string key, double missing)
    {
        double value;
        return Double.TryParse(Text(node, key), NumberStyles.Float, CultureInfo.InvariantCulture, out value) ? value : missing;
    }

    public static int Int(object node, string key)
    {
        double value = Number(node, key, 0);
        return value > Int32.MinValue && value < Int32.MaxValue ? (int)value : 0;
    }

    public static long Long(object node, string key)
    {
        return (long)Number(node, key, 0);
    }
}

// ───────────────────────────── Music server (Subsonic / OpenSubsonic) ─────────────────────────────

// The password itself is never saved: only a salted token, which is what the Subsonic API asks for.
internal sealed class ServerConfig
{
    public string Url;
    public string User;
    public string Salt;
    public string Token;

    // The connected server. Song links are made from it when a song is opened.
    public static volatile ServerConfig Current;

    public string Host
    {
        get
        {
            Uri uri;
            return Uri.TryCreate(Url, UriKind.Absolute, out uri) ? uri.Host : Url;
        }
    }

    public static ServerConfig Create(string address, string user, string password)
    {
        byte[] random = new byte[8];
        using (RandomNumberGenerator generator = RandomNumberGenerator.Create()) generator.GetBytes(random);
        string salt = Hex(random);
        string token;
        using (MD5 md5 = MD5.Create()) token = Hex(md5.ComputeHash(Encoding.UTF8.GetBytes(password + salt)));
        return new ServerConfig { Url = NormalizeAddress(address), User = user.Trim(), Salt = salt, Token = token };
    }

    public static string NormalizeAddress(string address)
    {
        string url = address.Trim().TrimEnd('/');
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            url = "http://" + url;
        if (url.EndsWith("/rest", StringComparison.OrdinalIgnoreCase)) url = url.Substring(0, url.Length - 5);
        return url;
    }

    public string Api(string method, string parameters)
    {
        return Url + "/rest/" + method + ".view?u=" + Uri.EscapeDataString(User) + "&t=" + Token + "&s=" + Salt
            + "&v=1.16.1&c=Graxify&f=json" + (String.IsNullOrEmpty(parameters) ? "" : "&" + parameters);
    }

    private static string Hex(byte[] data)
    {
        return BitConverter.ToString(data).Replace("-", "").ToLowerInvariant();
    }
}

internal static class Subsonic
{
    private static readonly string[] SavedKeys =
    {
        "id", "title", "artist", "album", "displayAlbumArtist", "albumId", "duration", "track", "discNumber", "year", "genre",
        "suffix", "bitRate", "samplingRate", "bitDepth", "channelCount", "coverArt", "replayGain"
    };

    private static object Call(ServerConfig config, string method, string parameters)
    {
        object response = null;
        try { response = Web.Child(Web.GetJson(config.Api(method, parameters), 20000), "subsonic-response"); }
        catch (ArgumentException) { }  // not JSON at all
        if (response == null) throw new InvalidDataException("not-subsonic");
        if (Web.Text(response, "status") != "ok")
        {
            string message = Web.Text(Web.Child(response, "error"), "message");
            throw new IOException(message.Length > 0 ? message : "The server refused the request.");
        }
        return response;
    }

    public static void Ping(ServerConfig config)
    {
        Call(config, "ping", null);
    }

    // Every song on the server: one big search when the server allows it, otherwise album by album.
    public static List<object> LoadSongs(ServerConfig config)
    {
        const int Page = 500;
        List<object> songs = new List<object>();
        HashSet<string> seen = new HashSet<string>();
        for (int offset = 0; ; offset += Page)
        {
            object result = Web.Child(Call(config, "search3", "query=&artistCount=0&albumCount=0&songCount=" + Page + "&songOffset=" + offset), "searchResult3");
            List<object> page = Web.Items(Web.Child(result, "song")).ToList();
            int before = songs.Count;
            songs.AddRange(page.Where(song => seen.Add(Web.Text(song, "id"))));
            if (page.Count < Page || songs.Count == before) break;
        }
        if (songs.Count > 0) return songs;
        for (int offset = 0; ; offset += Page)
        {
            List<object> albums = Web.Items(Web.Child(Web.Child(Call(config, "getAlbumList2",
                "type=alphabeticalByName&size=" + Page + "&offset=" + offset), "albumList2"), "album")).ToList();
            foreach (object album in albums)
            {
                object full = Web.Child(Call(config, "getAlbum", "id=" + Uri.EscapeDataString(Web.Text(album, "id"))), "album");
                songs.AddRange(Web.Items(Web.Child(full, "song")).Where(song => seen.Add(Web.Text(song, "id"))));
            }
            if (albums.Count < Page) break;
        }
        return songs;
    }

    public static Track ToTrack(object song)
    {
        string id = Web.Text(song, "id");
        if (id.Length == 0 || Web.Text(song, "isVideo") == "True") return null;
        string albumArtist = Web.Text(song, "displayAlbumArtist");
        if (albumArtist.Length == 0) albumArtist = Web.Text(Web.Items(Web.Child(song, "albumArtists")).FirstOrDefault(), "name");
        object gain = Web.Child(song, "replayGain");
        Track track = new Track
        {
            Path = Track.ServerPrefix + id,
            Title = Web.Text(song, "title"),
            Artist = Web.Text(song, "artist"),
            AlbumArtistTag = albumArtist,
            Album = Web.Text(song, "album"),
            Genre = Web.Text(song, "genre"),
            Format = FormatName(Web.Text(song, "suffix")),
            Year = Web.Int(song, "year"),
            TrackNo = Web.Int(song, "track"),
            DiscNo = Web.Int(song, "discNumber"),
            SampleRate = Web.Int(song, "samplingRate"),
            Bits = Web.Int(song, "bitDepth"),
            Channels = Web.Int(song, "channelCount"),
            Bitrate = Web.Int(song, "bitRate"),
            DurationSeconds = Web.Number(song, "duration", 0),
            CoverId = Web.Text(song, "coverArt")
        };
        track.TrackPeak = Web.Number(gain, "trackPeak", Double.NaN);
        track.AlbumPeak = Web.Number(gain, "albumPeak", Double.NaN);
        track.TrackGain = Gain(gain, "trackGain", track.TrackPeak);
        track.AlbumGain = Gain(gain, "albumGain", track.AlbumPeak);
        if (track.Title.Length == 0) track.Title = id;
        return track;
    }

    // Some servers send 0 for "no ReplayGain tag" (with a peak of 0 or 1, or without one).
    private static double Gain(object node, string key, double peak)
    {
        double gain = Web.Number(node, key, Double.NaN);
        return gain == 0 && (Double.IsNaN(peak) || peak == 0 || peak == 1) ? Double.NaN : gain;
    }

    private static string FormatName(string suffix)
    {
        suffix = suffix.ToUpperInvariant();
        return suffix == "M4A" ? "AAC" : suffix;
    }

    // A small copy of the list, so the server's songs show up at once when Graxify starts.
    public static void SaveCache(string file, List<object> songs)
    {
        List<Dictionary<string, object>> saved = new List<Dictionary<string, object>>();
        foreach (object song in songs)
        {
            Dictionary<string, object> entry = new Dictionary<string, object>();
            foreach (string key in SavedKeys)
            {
                object value = Web.Child(song, key);
                if (value != null) entry[key] = value;
            }
            if (!entry.ContainsKey("displayAlbumArtist"))
                entry["displayAlbumArtist"] = Web.Text(Web.Items(Web.Child(song, "albumArtists")).FirstOrDefault(), "name");
            saved.Add(entry);
        }
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file));
        File.WriteAllText(file, new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue }.Serialize(saved));
    }

    public static List<object> LoadCache(string file)
    {
        return Web.Items(Web.ParseJson(File.ReadAllText(file))).ToList();
    }
}

// Cover pictures of server songs (kept on disk) and radio station logos.
internal static class OnlineArt
{
    private static readonly string Folder = System.IO.Path.Combine(AppInfo.DataDirectory, "server-covers");
    private static long retryAt;

    public static byte[] Read(Track track)
    {
        if (track.IsRadio) return ReadLogo(track.LogoUrl);
        if (String.IsNullOrEmpty(track.CoverId)) return null;
        ServerConfig config = ServerConfig.Current;
        if (track.IsYouTube || track.IsAudius || track.IsJamendo) config = null;
        else if (config == null) return null;
        string name;
        using (MD5 md5 = MD5.Create())
            name = BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes((config == null ? "youtube" : config.Url) + "\n" + track.CoverId))).Replace("-", "");
        string file = System.IO.Path.Combine(Folder, name);
        if (File.Exists(file)) return File.ReadAllBytes(file);
        // While the server cannot be reached, covers of local albums should not have to wait for it.
        if (DateTime.UtcNow.Ticks < Interlocked.Read(ref retryAt)) return null;
        byte[] data;
        string url = config == null ? track.CoverId : config.Api("getCoverArt", "size=600&id=" + Uri.EscapeDataString(track.CoverId));
        try { data = Web.GetBytes(url, 8000, 8 * 1024 * 1024); }
        catch (WebException ex)
        {
            if (ex.Response == null) Interlocked.Exchange(ref retryAt, DateTime.UtcNow.AddMinutes(1).Ticks);
            return null;
        }
        if (data.Length < 32 || data[0] == '{' || data[0] == '<') return null;
        Directory.CreateDirectory(Folder);
        string temporary = file + "." + Guid.NewGuid().ToString("N");
        File.WriteAllBytes(temporary, data);
        try { File.Move(temporary, file); }
        catch (IOException) { File.Delete(temporary); }
        return data;
    }

    public static byte[] ReadLogo(string url)
    {
        if (String.IsNullOrEmpty(url) || !url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return null;
        try { return Web.GetBytes(url, 6000, 3 * 1024 * 1024); }
        catch { return null; }
    }

    public static void Clear()
    {
        try { if (Directory.Exists(Folder)) Directory.Delete(Folder, true); }
        catch { }
    }
}

// ───────────────────────────── Streaming ─────────────────────────────

// A song on the server as a seekable stream. It downloads into a temporary file in the background while the
// decoder reads; a jump to a part that is not there yet makes the download continue from that place.
internal sealed class StreamDownload : Stream
{
    private const int BlockSize = 131072;
    private readonly object gate = new object();
    private readonly string url;
    private readonly string agent;
    // YouTube: the part of the file goes in the link ("&range=from-to"), not in a Range header, as its own apps do.
    private readonly long urlLength = -1;
    private readonly FileStream file;
    private readonly bool ranges;
    private readonly bool[] have;
    private long length;
    private long contiguous;
    private bool complete;
    private bool cancelled;
    private bool workerDone;
    private bool disposed;
    private int wanted;
    private Exception error;
    private HttpWebRequest active;
    private long position;

    public StreamDownload(string url) : this(url, null)
    {
    }

    // agent: the User-Agent the link was made for (YouTube links only work for the app that asked for them).
    public StreamDownload(string url, string agent)
    {
        this.url = url;
        this.agent = agent;
        Match size = agent == null ? Match.Empty : Regex.Match(url, @"[?&]clen=(\d+)");
        if (size.Success) urlLength = Int64.Parse(size.Groups[1].Value, CultureInfo.InvariantCulture);
        HttpWebResponse response = Open(0);
        try
        {
            string type = (response.ContentType ?? "").ToLowerInvariant();
            if (type.Contains("json") || type.Contains("xml") || type.Contains("html")) throw new IOException(ReadError(response));
            length = urlLength > 0 ? urlLength : response.ContentLength;
            ranges = urlLength > 0 || (response.StatusCode == HttpStatusCode.PartialContent && length > 0);
            if (ranges) have = new bool[(int)((length + BlockSize - 1) / BlockSize)];
            file = new FileStream(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "graxify-" + Guid.NewGuid().ToString("N") + ".tmp"),
                FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.DeleteOnClose);
        }
        catch
        {
            active.Abort();
            response.Close();
            throw;
        }
        Thread worker = new Thread(delegate() { Work(response); });
        worker.IsBackground = true;
        worker.Start();
    }

    public override bool CanRead { get { return true; } }
    public override bool CanSeek { get { return true; } }
    public override bool CanWrite { get { return false; } }

    public override long Length
    {
        get
        {
            lock (gate)
            {
                // Only converted songs have no known length; those have to arrive completely first.
                while (length < 0 && !complete && !cancelled && error == null) Monitor.Wait(gate);
                if (error != null && length < 0) throw new IOException(error.Message, error);
                return Math.Max(0, length);
            }
        }
    }

    public override long Position
    {
        get { return position; }
        set { position = Math.Max(0, value); }
    }

    private HttpWebResponse Open(long start)
    {
        bool inLink = urlLength > 0;
        HttpWebRequest request = Web.Create(inLink ? url + "&range=" + start + "-" + (urlLength - 1) : url, 20000);
        if (agent != null) request.UserAgent = agent;
        if (!inLink) request.AddRange(start);
        lock (gate)
        {
            if (cancelled) throw new OperationCanceledException();
            active = request;
        }
        return (HttpWebResponse)request.GetResponse();
    }

    private static string ReadError(HttpWebResponse response)
    {
        try
        {
            using (StreamReader reader = new StreamReader(response.GetResponseStream()))
            {
                string message = Web.Text(Web.Child(Web.Child(Web.ParseJson(reader.ReadToEnd()), "subsonic-response"), "error"), "message");
                if (message.Length > 0) return message;
            }
        }
        catch
        {
        }
        return "The server did not send the song.";
    }

    private void Work(HttpWebResponse response)
    {
        int failures = 0;
        int block = 0;
        try
        {
            while (true)
            {
                bool progressed = false;
                try
                {
                    if (ranges)
                    {
                        if (response == null) response = Open((long)block * BlockSize);
                        if (response.StatusCode != HttpStatusCode.PartialContent && urlLength <= 0) throw new IOException("The song changed on the server.");
                        progressed = ReceiveBlocks(response, block);
                    }
                    else
                    {
                        if (response == null)
                        {
                            contiguous = 0;
                            response = Open(0);
                        }
                        ReceiveAll(response);
                        return;
                    }
                }
                catch (Exception ex)
                {
                    lock (gate)
                    {
                        if (cancelled) return;
                        if (progressed) failures = 0;
                        // A song that is being read front to back cannot be restarted once parts of it were played.
                        if (++failures > 5 || !ranges)
                        {
                            error = ex;
                            Monitor.PulseAll(gate);
                            return;
                        }
                        Monitor.Wait(gate, 300 << failures);
                    }
                }
                finally
                {
                    if (active != null) active.Abort();
                    if (response != null) response.Close();
                    response = null;
                }
                if (progressed) failures = 0;
                lock (gate)
                {
                    if (cancelled) return;
                    block = NextMissing();
                    if (block < 0)
                    {
                        complete = true;
                        return;
                    }
                }
            }
        }
        finally
        {
            lock (gate)
            {
                workerDone = true;
                Monitor.PulseAll(gate);
                if (disposed) file.Dispose();
            }
        }
    }

    private int NextMissing()
    {
        for (int i = 0; i < have.Length; i++)
        {
            int block = (wanted + i) % have.Length;
            if (!have[block]) return block;
        }
        return -1;
    }

    // Stores blocks from one reply until it runs into a part that is already there, or the decoder jumps elsewhere.
    private bool ReceiveBlocks(HttpWebResponse response, int block)
    {
        byte[] buffer = new byte[BlockSize];
        bool any = false;
        Stream body = response.GetResponseStream();
        while (block < have.Length)
        {
            int size = (int)Math.Min(BlockSize, length - (long)block * BlockSize);
            int total = 0;
            while (total < size)
            {
                int read = body.Read(buffer, total, size - total);
                if (read <= 0)
                {
                    if (any) return true;
                    throw new IOException("The connection was closed.");
                }
                total += read;
            }
            lock (gate)
            {
                if (cancelled) return any;
                file.Position = (long)block * BlockSize;
                file.Write(buffer, 0, size);
                have[block] = true;
                any = true;
                Monitor.PulseAll(gate);
                block++;
                if (block >= have.Length || have[block]) return true;
                if (!have[wanted] && (wanted < block || wanted > block + 4)) return true;
            }
        }
        return any;
    }

    private void ReceiveAll(HttpWebResponse response)
    {
        byte[] buffer = new byte[32768];
        Stream body = response.GetResponseStream();
        int read;
        while ((read = body.Read(buffer, 0, buffer.Length)) > 0)
        {
            lock (gate)
            {
                if (cancelled) return;
                file.Position = contiguous;
                file.Write(buffer, 0, read);
                contiguous += read;
                Monitor.PulseAll(gate);
            }
        }
        lock (gate)
        {
            if (length > 0 && contiguous < length) throw new IOException("The connection was closed.");
            length = contiguous;
            complete = true;
        }
    }

    // Fills the whole request unless the song ends: Media Foundation takes a shorter read for the end of the file.
    public override int Read(byte[] buffer, int offset, int count)
    {
        int total = 0;
        while (total < count)
        {
            int read = ReadSome(buffer, offset + total, count - total);
            if (read <= 0) break;
            total += read;
        }
        return total;
    }

    private int ReadSome(byte[] buffer, int offset, int count)
    {
        lock (gate)
        {
            while (true)
            {
                if (cancelled || count <= 0 || (length >= 0 && position >= length)) return 0;
                long available;
                if (ranges)
                {
                    int block = (int)(position / BlockSize);
                    wanted = block;
                    available = have[block] ? Math.Min(length, (long)(block + 1) * BlockSize) - position : 0;
                }
                else
                {
                    available = contiguous - position;
                }
                if (available > 0)
                {
                    file.Position = position;
                    int read = file.Read(buffer, offset, (int)Math.Min(count, available));
                    position += read;
                    return read;
                }
                if (error != null) throw new IOException(error.Message, error);
                if (complete) return 0;
                Monitor.Wait(gate);
            }
        }
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        Position = origin == SeekOrigin.Begin ? offset : origin == SeekOrigin.Current ? position + offset : Length + offset;
        return position;
    }

    // Ends the download and wakes up a decoder that is waiting for data, so stopping never hangs.
    public void Cancel()
    {
        HttpWebRequest request;
        lock (gate)
        {
            cancelled = true;
            request = active;
            Monitor.PulseAll(gate);
        }
        if (request != null) ThreadPool.QueueUserWorkItem(delegate { request.Abort(); });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            Cancel();
            lock (gate)
            {
                disposed = true;
                if (workerDone) file.Dispose();
            }
        }
        base.Dispose(disposing);
    }

    public override void Flush() { }
    public override void SetLength(long value) { throw new NotSupportedException(); }
    public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
}

// Takes the song titles ("ICY metadata") out of a radio stream and passes on only the sound.
internal sealed class IcyStream : Stream
{
    private readonly Stream source;
    private readonly int interval;
    private readonly Action<string> title;
    private int untilMeta;
    private long position;

    public IcyStream(Stream source, int interval, Action<string> title)
    {
        this.source = source;
        this.interval = interval;
        this.title = title;
        untilMeta = interval;
    }

    // Always fills the whole request unless the stream ends; the MP3 frame reader relies on that.
    public override int Read(byte[] buffer, int offset, int count)
    {
        int total = 0;
        while (total < count)
        {
            if (interval > 0 && untilMeta == 0)
            {
                if (!ReadMeta()) break;
                untilMeta = interval;
            }
            int wanted = interval > 0 ? Math.Min(count - total, untilMeta) : count - total;
            int read = source.Read(buffer, offset + total, wanted);
            if (read <= 0) break;
            total += read;
            untilMeta -= read;
        }
        position += total;
        return total;
    }

    private bool ReadMeta()
    {
        int blocks = source.ReadByte();
        if (blocks < 0) return false;
        byte[] data = new byte[blocks * 16];
        int total = 0;
        while (total < data.Length)
        {
            int read = source.Read(data, total, data.Length - total);
            if (read <= 0) return false;
            total += read;
        }
        string found = ParseTitle(data);
        if (found != null) title(found);
        return true;
    }

    public static string ParseTitle(byte[] data)
    {
        string text;
        try { text = new UTF8Encoding(false, true).GetString(data); }
        catch (DecoderFallbackException) { text = Encoding.GetEncoding(1252).GetString(data); }
        const string Mark = "StreamTitle='";
        int start = text.IndexOf(Mark, StringComparison.OrdinalIgnoreCase);
        if (start < 0) return null;
        start += Mark.Length;
        int end = text.IndexOf("';", start, StringComparison.Ordinal);
        if (end < 0) end = text.TrimEnd('\0', '\'', ' ').Length;
        return end <= start ? "" : text.Substring(start, end - start).Trim();
    }

    public override bool CanRead { get { return true; } }
    public override bool CanSeek { get { return false; } }
    public override bool CanWrite { get { return false; } }
    public override long Length { get { throw new NotSupportedException(); } }
    public override long Position { get { return position; } set { throw new NotSupportedException(); } }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
    public override void SetLength(long value) { throw new NotSupportedException(); }
    public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
}

// An internet radio station. A background thread receives and decodes it into a few seconds of buffer; when the
// connection is slow the listener hears silence instead of the player stopping, and lost connections are reopened.
internal sealed class RadioStream : WaveStream
{
    private readonly string url;
    private readonly Action<string> title;
    private readonly ManualResetEvent ready = new ManualResetEvent(false);
    private volatile BufferedWaveProvider buffer;
    private volatile bool closed;
    private volatile Exception error;
    private volatile HttpWebRequest active;
    private long position;

    public RadioStream(string url, Action<string> title)
    {
        this.url = url;
        this.title = title;
        Thread worker = new Thread(Work);
        worker.IsBackground = true;
        worker.SetApartmentState(ApartmentState.MTA);
        worker.Start();
        bool started = ready.WaitOne(25000);
        if (started && buffer != null && buffer.BufferedBytes > 0) return;
        Exception problem = error ?? new TimeoutException("The station does not answer.");
        Dispose();
        throw problem;
    }

    public override WaveFormat WaveFormat { get { return buffer.WaveFormat; } }
    public override long Length { get { return 0; } }
    public override long Position { get { return position; } set { } }

    public override int Read(byte[] target, int offset, int count)
    {
        if (closed) return 0;
        Exception problem = error;
        if (problem != null && buffer.BufferedBytes == 0) throw new IOException(problem.Message, problem);
        int read = buffer.Read(target, offset, count);
        position += read;
        return read;
    }

    private void Work()
    {
        int failures = 0;
        bool direct = false;  // Windows opens the address itself: AAC stations and very old servers
        while (!closed)
        {
            DateTime began = DateTime.UtcNow;
            try
            {
                if (direct) PlayDirect();
                else if (!PlayMp3())
                {
                    direct = true;
                    continue;
                }
                throw new IOException("The station ended the stream.");
            }
            catch (Exception ex)
            {
                if (closed) return;
                bool first = buffer == null;
                // Servers that answer "ICY 200 OK" are not proper HTTP for .NET, but Windows understands them.
                WebException web = ex as WebException;
                if (!direct && first && (web == null || web.Status == WebExceptionStatus.ServerProtocolViolation))
                {
                    direct = true;
                    continue;
                }
                if (DateTime.UtcNow - began > TimeSpan.FromSeconds(30)) failures = 0;
                if (first || ++failures > 6)
                {
                    error = ex;
                    ready.Set();
                    return;
                }
                Thread.Sleep(Math.Min(8000, 500 << failures));
            }
        }
    }

    // False when the station is not MP3.
    private bool PlayMp3()
    {
        HttpWebRequest request = Web.Create(url, 12000);
        request.Headers.Add("Icy-MetaData", "1");
        active = request;
        using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
        {
            string type = (response.ContentType ?? "").ToLowerInvariant();
            if (!type.Contains("mpeg") || type.Contains("mpegurl"))
            {
                request.Abort();
                return false;
            }
            int interval;
            Int32.TryParse(response.Headers["icy-metaint"], out interval);
            IcyStream stream = new IcyStream(response.GetResponseStream(), interval, title);
            IMp3FrameDecompressor decoder = null;
            byte[] pcm = new byte[65536];
            try
            {
                int rate = 0;
                while (!closed)
                {
                    Mp3Frame frame = Mp3Frame.LoadFromStream(stream);
                    if (frame == null) break;
                    if (decoder == null)
                    {
                        rate = frame.SampleRate;
                        WaveFormat format = new Mp3WaveFormat(frame.SampleRate, frame.ChannelMode == ChannelMode.Mono ? 1 : 2, frame.FrameLength, frame.BitRate);
                        try { decoder = new AcmMp3FrameDecompressor(format); }
                        catch { decoder = new NAudio.FileFormats.Mp3.DmoMp3FrameDecompressor(format); }
                        if (!Prepare(decoder.OutputFormat)) throw new InvalidDataException("The station changed its sound format.");
                    }
                    if (frame.SampleRate != rate) continue;
                    int bytes;
                    try { bytes = decoder.DecompressFrame(frame, pcm, 0); }
                    catch (NAudio.MmException) { continue; }  // a damaged frame
                    Add(pcm, bytes);
                }
            }
            finally
            {
                if (decoder != null) decoder.Dispose();
                request.Abort();
            }
        }
        return true;
    }

    private void PlayDirect()
    {
        MediaFoundationReader.MediaFoundationReaderSettings settings = new MediaFoundationReader.MediaFoundationReaderSettings();
        settings.RequestFloatOutput = true;
        using (MediaFoundationReader reader = new MediaFoundationReader(url, settings))
        {
            if (!Prepare(reader.WaveFormat)) throw new InvalidDataException("The station changed its sound format.");
            byte[] data = new byte[reader.WaveFormat.AverageBytesPerSecond / 10 / reader.WaveFormat.BlockAlign * reader.WaveFormat.BlockAlign];
            int read;
            while (!closed && (read = reader.Read(data, 0, data.Length)) > 0) Add(data, read);
        }
    }

    // After a reconnect the sound has to continue in the format the output was opened with.
    private bool Prepare(WaveFormat format)
    {
        if (buffer != null)
            return buffer.WaveFormat.SampleRate == format.SampleRate && buffer.WaveFormat.Channels == format.Channels
                && buffer.WaveFormat.BitsPerSample == format.BitsPerSample;
        buffer = new BufferedWaveProvider(format) { BufferDuration = TimeSpan.FromSeconds(8), ReadFully = true, DiscardOnBufferOverflow = true };
        return true;
    }

    private void Add(byte[] data, int count)
    {
        while (!closed && buffer.BufferedBytes + count > buffer.BufferLength) Thread.Sleep(50);
        buffer.AddSamples(data, 0, count);
        if (buffer.BufferedDuration > TimeSpan.FromSeconds(1.2)) ready.Set();
    }

    protected override void Dispose(bool disposing)
    {
        closed = true;
        HttpWebRequest request = active;
        if (request != null) ThreadPool.QueueUserWorkItem(delegate { request.Abort(); });
        base.Dispose(disposing);
    }
}

internal static class OnlineAudio
{
    private static readonly string[] PlayableFormats = { "FLAC", "MP3", "AAC", "WAV", "WMA", "ALAC" };

    // Opens a server song or a radio station. Blocks until the first data is there, so never call it on the UI thread.
    public static TrackSegment Open(Track track, Action<Track, string> radioTitle)
    {
        TrackSegment segment = new TrackSegment { Track = track };
        if (track.IsRadio)
        {
            RadioStream radio = new RadioStream(track.StreamUrl, delegate(string title) { radioTitle(track, title); });
            segment.Reader = radio;
            segment.Samples = radio.ToSampleProvider();
            return segment;
        }
        // Saved for offline listening: plays from this PC, with or without internet.
        if (OfflineStore.Has(track.Path)) return OfflineStore.Open(segment);
        if (track.IsYouTube) return OpenYouTube(segment);
        if (track.IsAudius) return OpenMp3(segment, Audius.StreamUrl(Audius.IdOf(track)));
        if (track.IsJamendo) return OpenMp3(segment, Jamendo.StreamUrl(Jamendo.IdOf(track)));
        ServerConfig config = ServerConfig.Current;
        if (config == null) throw new InvalidOperationException("No music server is connected.");
        // The original file whenever Windows can play it; other formats are converted by the server.
        string format = PlayableFormats.Contains(track.Format) ? "format=raw" : "format=mp3&maxBitRate=320";
        StreamDownload download = new StreamDownload(config.Api("stream", format + "&id=" + Uri.EscapeDataString(track.Path.Substring(Track.ServerPrefix.Length))));
        try
        {
            WaveStream reader = null;
            if (track.Format == "FLAC")
            {
                try { reader = new FlacReader(download, false); }
                catch (NotSupportedException) { }
                catch (InvalidDataException) { }
                if (reader == null) download.Position = 0;
            }
            if (reader == null)
            {
                MediaFoundationReader.MediaFoundationReaderSettings settings = new MediaFoundationReader.MediaFoundationReaderSettings();
                settings.RequestFloatOutput = true;
                reader = new StreamMediaFoundationReader(download, settings);
            }
            segment.Reader = reader;
            segment.Samples = reader.ToSampleProvider();
            segment.Download = download;
            return segment;
        }
        catch
        {
            download.Dispose();
            throw;
        }
    }

    // An Audius or Jamendo song: MP3 from the link the service gives for streaming.
    private static TrackSegment OpenMp3(TrackSegment segment, string url)
    {
        StreamDownload download = new StreamDownload(url);
        try
        {
            MediaFoundationReader.MediaFoundationReaderSettings settings = new MediaFoundationReader.MediaFoundationReaderSettings();
            settings.RequestFloatOutput = true;
            WaveStream reader = new StreamMediaFoundationReader(download, settings);
            segment.Reader = reader;
            segment.Samples = reader.ToSampleProvider();
            segment.Download = download;
            return segment;
        }
        catch
        {
            download.Dispose();
            throw;
        }
    }

    // A YouTube Music song: AAC, which Windows plays itself. YouTube sometimes refuses a fresh link once, and links
    // run out after some hours, so a refused link is asked for again.
    private static TrackSegment OpenYouTube(TrackSegment segment)
    {
        string id = YouTubeMusic.IdOf(segment.Track);
        StreamDownload download = null;
        for (int attempt = 0; download == null; attempt++)
        {
            try { download = new StreamDownload(YouTubeMusic.AudioUrl(id), YouTubeMusic.VisionAgent); }
            catch (WebException ex)
            {
                HttpWebResponse response = ex.Response as HttpWebResponse;
                if (attempt >= 2 || response == null || ((int)response.StatusCode != 403 && (int)response.StatusCode != 410)) throw;
                YouTubeMusic.Forget(id);
                Thread.Sleep(400 * (attempt + 1));
            }
        }
        try
        {
            MediaFoundationReader.MediaFoundationReaderSettings settings = new MediaFoundationReader.MediaFoundationReaderSettings();
            settings.RequestFloatOutput = true;
            WaveStream reader = new StreamMediaFoundationReader(download, settings);
            segment.Reader = reader;
            segment.Samples = reader.ToSampleProvider();
            segment.Download = download;
            return segment;
        }
        catch
        {
            download.Dispose();
            throw;
        }
    }
}

// ───────────────────────────── Internet radio (radio-browser.info, a free community directory) ─────────────────────────────

[DataContract]
internal sealed class Station
{
    [DataMember] public string Id { get; set; }
    [DataMember] public string Name { get; set; }
    [DataMember] public string Url { get; set; }
    [DataMember] public string Logo { get; set; }
    [DataMember] public string Country { get; set; }
    [DataMember] public string Tags { get; set; }
    [DataMember] public string Codec { get; set; }
    [DataMember] public int Bitrate { get; set; }

    public static Station FromJson(object node)
    {
        Station station = new Station
        {
            Id = Web.Text(node, "stationuuid"),
            Name = Web.Text(node, "name"),
            Url = Web.Text(node, "url_resolved"),
            Logo = Web.Text(node, "favicon"),
            Country = Web.Text(node, "country"),
            Tags = Web.Text(node, "tags"),
            Codec = Web.Text(node, "codec").ToUpperInvariant(),
            Bitrate = Web.Int(node, "bitrate")
        };
        if (station.Url.Length == 0) station.Url = Web.Text(node, "url");
        if (station.Name.Length == 0) station.Name = station.Url;
        // Windows has no decoder for HLS playlists, Ogg or video streams.
        string url = station.Url.ToLowerInvariant();
        bool playable = Web.Int(node, "hls") == 0 && !url.Contains(".m3u8") && !url.Contains("chunklist") && !station.Codec.Contains(",")
            && (station.Codec.StartsWith("MP3") || station.Codec.StartsWith("AAC") || station.Codec == "UNKNOWN" || station.Codec == "");
        return station.Id.Length > 0 && station.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase) && playable ? station : null;
    }

    public Track ToTrack(string albumName)
    {
        return new Track
        {
            Path = Track.RadioPrefix + Id,
            Title = Name,
            Artist = Name,
            Album = albumName,
            Genre = "",
            Format = String.IsNullOrEmpty(Codec) || Codec == "UNKNOWN" ? "Radio" : Codec,
            Bitrate = Bitrate,
            StreamUrl = Url,
            LogoUrl = Logo,
            StationName = Name
        };
    }
}

internal static class RadioBrowser
{
    // radio-browser.info runs several mirrors; the first one that answers is used.
    private static readonly string[] Hosts = { "de1.api.radio-browser.info", "de2.api.radio-browser.info", "fi1.api.radio-browser.info", "nl1.api.radio-browser.info" };
    private static volatile string working;

    private static object Get(string path)
    {
        Exception last = null;
        string preferred = working;
        foreach (string host in Hosts.OrderBy(host => host == preferred ? 0 : 1))
        {
            try
            {
                object result = Web.GetJson("https://" + host + path, 10000);
                working = host;
                return result;
            }
            catch (Exception ex)
            {
                last = ex;
            }
        }
        throw last;
    }

    // With a country code: that country's stations. Without one: the whole world. Most listened to first.
    public static List<Station> Search(string query, string country)
    {
        string path = query.Length == 0 && country == null
            ? "/json/stations/topclick/200?hidebroken=true"
            : "/json/stations/search?hidebroken=true&order=clickcount&reverse=true&limit=" + (country == "ID" ? 500 : 200)
                + (query.Length > 0 ? "&name=" + Uri.EscapeDataString(query) : "") + (country != null ? "&countrycode=" + country : "");
        List<Station> stations = Web.Items(Get(path)).Select(Station.FromJson).Where(station => station != null)
            .GroupBy(station => station.Id).Select(group => group.First()).ToList();
        return country == "ID" ? FeaturedFirst(stations) : stations;
    }

    // The best-known Indonesian stations (Prambors, I-Radio, Jak FM...) come first, in this order.
    private static readonly Regex[] Featured =
    {
        new Regex(@"prambors", RegexOptions.IgnoreCase),
        new Regex(@"\bi-?radio\b|iradio", RegexOptions.IgnoreCase),
        new Regex(@"\bjak\s*(fm|101)", RegexOptions.IgnoreCase),
        new Regex(@"\bgen\s*(98|fm)", RegexOptions.IgnoreCase),
        new Regex(@"\bdelta\s*fm", RegexOptions.IgnoreCase),
        new Regex(@"hard\s*rock\s*fm", RegexOptions.IgnoreCase),
        new Regex(@"elshinta", RegexOptions.IgnoreCase),
        new Regex(@"\brri\b", RegexOptions.IgnoreCase),
        new Regex(@"\bhot\s*93", RegexOptions.IgnoreCase),
        new Regex(@"\bkis\s*(95|fm)", RegexOptions.IgnoreCase),
        new Regex(@"\bmost\s*(105|fm)", RegexOptions.IgnoreCase),
        new Regex(@"trijaya", RegexOptions.IgnoreCase),
        new Regex(@"^\s*v\s*radio", RegexOptions.IgnoreCase),
        new Regex(@"\bardan\b", RegexOptions.IgnoreCase),
        new Regex(@"suara\s*surabaya", RegexOptions.IgnoreCase),
        new Regex(@"\boz\s*radio", RegexOptions.IgnoreCase),
        new Regex(@"\bfemale\s*(radio|fm)", RegexOptions.IgnoreCase),
        new Regex(@"\btrax\s*fm", RegexOptions.IgnoreCase),
        new Regex(@"\bmustang\b", RegexOptions.IgnoreCase),
        new Regex(@"\bsonora\b", RegexOptions.IgnoreCase),
        new Regex(@"\bsmart\s*fm", RegexOptions.IgnoreCase),
        new Regex(@"\bglobal\s*radio", RegexOptions.IgnoreCase),
        new Regex(@"swaragama", RegexOptions.IgnoreCase),
        new Regex(@"\bradio\s*dangdut\s*indonesia|\brdi\b", RegexOptions.IgnoreCase)
    };

    // One station per well-known name (the most listened-to copy), then the others.
    private static List<Station> FeaturedFirst(List<Station> stations)
    {
        HashSet<string> urls = new HashSet<string>();
        List<Station> unique = stations.Where(s => urls.Add(s.Url.Split('?')[0].TrimEnd('/', ';').ToLowerInvariant())).ToList();
        List<Station> top = Featured.Select(pattern => unique.FirstOrDefault(s => pattern.IsMatch(s.Name))).Where(s => s != null).Distinct().ToList();
        return top.Concat(unique.Where(s => !top.Contains(s))).ToList();
    }

    // Counts a listen, as the directory asks apps to do.
    public static void Click(string id)
    {
        try { Get("/json/url/" + Uri.EscapeDataString(id)); }
        catch { }
    }
}

// One row in the station list.
internal sealed class StationItem : INotifyPropertyChanged
{
    private readonly Dispatcher dispatcher;
    private readonly Func<byte[], ImageSource> decode;
    private ImageSource logo;
    private bool logoRequested;
    private bool saved;
    private bool playing;

    public StationItem(Station station, Dispatcher dispatcher, Func<byte[], ImageSource> decode)
    {
        Station = station;
        this.dispatcher = dispatcher;
        this.decode = decode;
    }

    public Station Station { get; private set; }
    public string Name { get { return Station.Name; } }
    public string StarTip { get; set; }

    public string Detail
    {
        get
        {
            List<string> parts = new List<string>();
            parts.Add(Station.Country);
            parts.Add((Station.Codec == "UNKNOWN" ? "" : Station.Codec) + (Station.Bitrate > 0 ? " " + Station.Bitrate + " kbps" : ""));
            parts.Add(String.Join(", ", (Station.Tags ?? "").Split(',').Where(tag => tag.Trim().Length > 0).Take(3).ToArray()));
            return String.Join("  ·  ", parts.Where(part => !String.IsNullOrWhiteSpace(part)).Select(part => part.Trim()).ToArray());
        }
    }

    public bool Saved
    {
        get { return saved; }
        set
        {
            saved = value;
            Notify("Star");
            Notify("StarColor");
        }
    }

    public bool Playing
    {
        get { return playing; }
        set
        {
            if (playing == value) return;
            playing = value;
            Notify("NameColor");
        }
    }

    public string Star { get { return saved ? "★" : "☆"; } }
    public string StarColor { get { return saved ? "#ACB2ED" : "#7D878D"; } }
    public string NameColor { get { return playing ? "#ACB2ED" : "#E8EAEC"; } }

    // Fetched the first time the row is actually on screen.
    public ImageSource Logo
    {
        get
        {
            if (!logoRequested)
            {
                logoRequested = true;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    ImageSource image = decode(OnlineArt.ReadLogo(Station.Logo));
                    if (image == null) return;
                    dispatcher.BeginInvoke(new Action(delegate
                    {
                        logo = image;
                        Notify("Logo");
                    }));
                });
            }
            return logo;
        }
    }

    public override string ToString()
    {
        return Name;
    }

    private void Notify(string name)
    {
        PropertyChangedEventHandler handler = PropertyChanged;
        if (handler != null) handler(this, new PropertyChangedEventArgs(name));
    }

    public event PropertyChangedEventHandler PropertyChanged;
}

// ───────────────────────────── Interface ─────────────────────────────

internal sealed partial class PlayerWindow
{
    private const string StationTemplate = @"
<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
  <Grid Height='52'>
    <Grid.ColumnDefinitions>
      <ColumnDefinition Width='44'/><ColumnDefinition Width='*'/><ColumnDefinition Width='Auto'/>
    </Grid.ColumnDefinitions>
    <Border Width='42' Height='42' CornerRadius='6' Background='#2A3035'>
      <TextBlock Text='♫' FontSize='17' Foreground='#5C666C' HorizontalAlignment='Center' VerticalAlignment='Center'/>
    </Border>
    <Border Width='42' Height='42' CornerRadius='6'>
      <Border.Background><ImageBrush ImageSource='{Binding Logo}' Stretch='Uniform'/></Border.Background>
    </Border>
    <StackPanel Grid.Column='1' VerticalAlignment='Center' Margin='12,0,8,0'>
      <TextBlock Text='{Binding Name}' FontSize='13' Foreground='{Binding NameColor}' TextTrimming='CharacterEllipsis'/>
      <TextBlock Text='{Binding Detail}' FontSize='10.5' Foreground='#7D878D' TextTrimming='CharacterEllipsis' Margin='0,3,0,0'/>
    </StackPanel>
    <Button Grid.Column='2' Content='{Binding Star}' Foreground='{Binding StarColor}' ToolTip='{Binding StarTip}' FontSize='18' Cursor='Hand' Focusable='False'>
      <Button.Template>
        <ControlTemplate TargetType='Button'>
          <Border Background='Transparent' Padding='12,6'><ContentPresenter/></Border>
        </ControlTemplate>
      </Button.Template>
    </Button>
  </Grid>
</DataTemplate>";

    private ServerConfig server;
    private bool serverBusy;
    private string serverError;
    private string ServerCacheFile { get { return System.IO.Path.Combine(dataDirectory, "server-library.json"); } }

    private Grid serverLayer;
    private TextBlock serverTitle;
    private TextBlock serverHint;
    private TextBlock serverMessage;
    private TextBlock serverAddressLabel;
    private TextBlock serverUserLabel;
    private TextBlock serverPasswordLabel;
    private TextBox serverAddress;
    private TextBox serverUser;
    private PasswordBox serverPassword;
    private Button serverCancelButton;
    private Button serverConnectButton;
    private int serverAttempt;

    private readonly List<Station> savedStations = new List<Station>();
    private List<StationItem> stationItems = new List<StationItem>();
    private readonly DispatcherTimer radioTimer = new DispatcherTimer();
    private Button radioButton;
    private Grid radioPanel;
    private StackPanel radioChoices;
    private ListBox stationList;
    private TextBlock radioNote;
    private Button radioRetryButton;
    private int radioMode;
    private RegionInfo radioCountry;
    private int radioRequest;
    private string radioShown;
    private string radioProblem;

    private bool IsRadioMode { get { return libraryMode == "Radio"; } }
    private bool IsServerDialogOpen { get { return serverLayer != null && serverLayer.Visibility == Visibility.Visible; } }

    private void RunInBackground<TResult>(Func<TResult> work, Action<TResult> done, Action<Exception> failed)
    {
        ThreadPool.QueueUserWorkItem(delegate
        {
            TResult result = default(TResult);
            Exception problem = null;
            try { result = work(); }
            catch (Exception ex) { problem = ex; }
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (problem == null) done(result);
                else failed(problem);
            }));
        });
    }

    private string DescribeOnlineError(Exception error)
    {
        WebException web = error as WebException ?? error.InnerException as WebException;
        if (error is TimeoutException) return T("errorConnect");
        if (error is YouTubeBlockedException) return T("ytBlocked");
        if (error.Message == "not-subsonic" || error is UriFormatException) return T("errorNotSubsonic");
        if (error is System.Runtime.InteropServices.COMException) return T("errorFormat");
        if (web == null) return error.Message;
        switch (web.Status)
        {
            case WebExceptionStatus.NameResolutionFailure: return T("errorHost");
            case WebExceptionStatus.ConnectFailure:
            case WebExceptionStatus.Timeout: return T("errorConnect");
            case WebExceptionStatus.TrustFailure:
            case WebExceptionStatus.SecureChannelFailure: return T("errorSsl");
            case WebExceptionStatus.ProtocolError:
                HttpWebResponse response = web.Response as HttpWebResponse;
                return response != null && response.StatusCode == HttpStatusCode.NotFound ? T("errorNotSubsonic") : web.Message;
            default: return web.Message;
        }
    }

    private void LoadOnlineState()
    {
        if (!String.IsNullOrEmpty(savedState.ServerUrl) && !String.IsNullOrEmpty(savedState.ServerToken))
        {
            server = new ServerConfig { Url = savedState.ServerUrl, User = savedState.ServerUser ?? "", Salt = savedState.ServerSalt ?? "", Token = savedState.ServerToken };
            ServerConfig.Current = server;
        }
        if (savedState.Stations != null)
            savedStations.AddRange(savedState.Stations.Where(s => s != null && !String.IsNullOrEmpty(s.Id) && !String.IsNullOrEmpty(s.Url)));
        try { radioCountry = new RegionInfo(String.IsNullOrEmpty(savedState.RadioCountry) ? "ID" : savedState.RadioCountry); }
        catch (ArgumentException) { radioCountry = RegionInfo.CurrentRegion; }
        engine.RadioTitle += HandleRadioTitle;
        LoadYouTubeState();
        radioTimer.Interval = TimeSpan.FromMilliseconds(450);
        radioTimer.Tick += delegate
        {
            radioTimer.Stop();
            LoadStations(false);
        };
    }

    private void SaveOnlineState(PlayerState state)
    {
        state.Stations = savedStations.ToList();
        state.RadioCountry = radioCountry.TwoLetterISORegionName;
        SaveYouTubeState(state);
        if (server == null) return;
        state.ServerUrl = server.Url;
        state.ServerUser = server.User;
        state.ServerSalt = server.Salt;
        state.ServerToken = server.Token;
    }

    // ───── Music server ─────

    private void StartServer()
    {
        if (server == null) return;
        string cache = ServerCacheFile;
        RunInBackground(delegate { return ToTracks(Subsonic.LoadCache(cache)); },
            delegate(List<Track> tracks)
            {
                if (server != null) MergeServerTracks(tracks);
                RefreshServer(true);
            },
            delegate { RefreshServer(true); });
    }

    private static List<Track> ToTracks(List<object> songs)
    {
        List<Track> tracks = songs.Select(Subsonic.ToTrack).Where(track => track != null).ToList();
        foreach (Track track in tracks) FinishTrack(track);
        return tracks;
    }

    private void RefreshServer(bool quiet)
    {
        ServerConfig config = server;
        if (config == null || serverBusy) return;
        serverBusy = true;
        serverError = null;
        RefreshSettings();
        string cache = ServerCacheFile;
        RunInBackground(delegate
            {
                List<object> songs = Subsonic.LoadSongs(config);
                if (ServerConfig.Current == config)
                {
                    try { Subsonic.SaveCache(cache, songs); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                return ToTracks(songs);
            },
            delegate(List<Track> tracks)
            {
                serverBusy = false;
                if (server != config)
                {
                    if (server == null) DeleteServerFiles();
                    else RefreshServer(quiet);
                    return;
                }
                MergeServerTracks(tracks);
                if (!quiet) ShowMessage(String.Format(T("serverLoaded"), tracks.Count));
            },
            delegate(Exception error)
            {
                serverBusy = false;
                if (server != config)
                {
                    if (server != null) RefreshServer(quiet);
                    return;
                }
                serverError = DescribeOnlineError(error);
                if (!quiet) ShowMessage(T("serverOffline") + ": " + serverError);
                RefreshSettings();
            });
    }

    // Songs that are still there keep their Track object, so what is playing, the queue and selections survive a refresh.
    private void MergeServerTracks(List<Track> tracks)
    {
        HashSet<string> present = new HashSet<string>(tracks.Select(track => track.Path), StringComparer.OrdinalIgnoreCase);
        List<Track> gone = allTracks.Where(track => track.IsServer && !present.Contains(track.Path)).ToList();
        if (gone.Count > 0) RemoveTracks(gone);
        foreach (Track track in tracks)
        {
            Track known;
            if (trackByPath.TryGetValue(track.Path, out known))
            {
                known.CopyTagsFrom(track);
                LocalizeMissing(known);
                continue;
            }
            if (!knownPaths.Add(track.Path)) continue;
            LocalizeMissing(track);
            allTracks.Add(track);
            trackByPath[track.Path] = track;
        }
        RefreshTracks();
        RefreshSettings();
    }

    private void DisconnectServer()
    {
        server = null;
        serverError = null;
        ServerConfig.Current = null;
        if (currentTrack != null && currentTrack.IsServer)
        {
            engine.Stop();
            HandleStopped();
        }
        RemoveTracks(allTracks.Where(track => track.IsServer).ToList());
        DeleteServerFiles();
        SaveState();
        ShowMessage(T("serverDisconnected"));
    }

    private void DeleteServerFiles()
    {
        try { File.Delete(ServerCacheFile); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        OnlineArt.Clear();
    }

    private void AddOnlineSettings()
    {
        AddSettingsHeading(T("onlineHeading"));
        AddYouTubeSettings();
        if (server == null)
        {
            Button connect = MakeSettingsAction(T("connect"), false);
            connect.Background = MakeBrush("#ACB2ED");
            connect.Foreground = MakeBrush("#17182D");
            connect.FontWeight = FontWeights.SemiBold;
            connect.Click += delegate { ShowServerDialog(); };
            AddSettingsRow(T("musicServer"), T("musicServerHint"), connect);
            return;
        }
        Button refresh = MakeSettingsAction(T("refresh"), false);
        SetActionEnabled(refresh, !serverBusy);
        refresh.Click += delegate { RefreshServer(false); };
        Button disconnect = MakeSettingsAction(T("disconnect"), true);
        disconnect.Click += delegate
        {
            ShowDialog(T("disconnectTitle"), T("disconnectMessage"), null, T("disconnect"), true, delegate { DisconnectServer(); });
        };
        string status = serverBusy ? T("serverLoading")
            : serverError != null ? T("serverOffline") + ": " + serverError
            : String.Format(T("serverSongs"), allTracks.Count(track => track.IsServer));
        AddSettingsRow(server.User + " @ " + server.Host, status, MakeActionGroup(refresh, disconnect));
    }

    private void BuildServerLayer(Grid root)
    {
        serverLayer = new Grid { Background = MakeBrush("#A8000000"), Visibility = Visibility.Collapsed };
        Grid.SetRowSpan(serverLayer, 2);
        Grid.SetColumnSpan(serverLayer, 3);
        Panel.SetZIndex(serverLayer, 95);
        root.Children.Add(serverLayer);
        Border card = new Border
        {
            Width = 430,
            Background = MakeBrush("#1E2226"),
            BorderBrush = MakeBrush("#343A40"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(22, 20, 22, 18),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 4, Opacity = 0.6, Color = Colors.Black }
        };
        serverLayer.Children.Add(card);
        StackPanel stack = new StackPanel();
        card.Child = stack;
        serverTitle = MakeText("", 16, "#F2F4F4", FontWeights.SemiBold);
        stack.Children.Add(serverTitle);
        serverHint = MakeText("", 12, "#A2AAAF", null);
        serverHint.TextWrapping = TextWrapping.Wrap;
        serverHint.Margin = new Thickness(0, 8, 0, 0);
        stack.Children.Add(serverHint);

        serverAddress = new TextBox();
        serverAddressLabel = AddServerField(stack, serverAddress);
        serverAddress.CaretBrush = AccentBrush;
        TextBlock example = MakeText("http://192.168.1.10:4533", 10.5, "#6F797F", null);
        example.Margin = new Thickness(2, 4, 0, 0);
        stack.Children.Add(example);
        serverUser = new TextBox();
        serverUserLabel = AddServerField(stack, serverUser);
        serverUser.CaretBrush = AccentBrush;
        serverPassword = new PasswordBox();
        serverPasswordLabel = AddServerField(stack, serverPassword);
        serverPassword.CaretBrush = AccentBrush;
        serverAddress.TextChanged += delegate { UpdateServerButton(); };
        serverUser.TextChanged += delegate { UpdateServerButton(); };
        serverPassword.PasswordChanged += delegate { UpdateServerButton(); };

        serverMessage = MakeText("", 12, "#F0A0A0", null);
        serverMessage.TextWrapping = TextWrapping.Wrap;
        serverMessage.Margin = new Thickness(0, 12, 0, 0);
        stack.Children.Add(serverMessage);
        StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        serverCancelButton = MakeButton("", "#2A2F33", "#DDE1E3", new Thickness(16, 8, 16, 8));
        serverCancelButton.Margin = new Thickness(0);
        serverCancelButton.Click += delegate { CloseServerDialog(); };
        serverConnectButton = MakeButton("", "#ACB2ED", "#17182D", new Thickness(16, 8, 16, 8));
        serverConnectButton.FontWeight = FontWeights.SemiBold;
        serverConnectButton.Margin = new Thickness(8, 0, 0, 0);
        serverConnectButton.Click += delegate { ConnectServer(); };
        buttons.Children.Add(serverCancelButton);
        buttons.Children.Add(serverConnectButton);
        stack.Children.Add(buttons);
    }

    private static TextBlock AddServerField(StackPanel stack, Control field)
    {
        TextBlock label = MakeText("", 11, "#92999F", null);
        label.Margin = new Thickness(2, 12, 0, 5);
        stack.Children.Add(label);
        field.Background = MakeBrush("#2A2F33");
        field.Foreground = MakeBrush("#E8EAEC");
        field.BorderThickness = new Thickness(0);
        field.Padding = new Thickness(10, 8, 10, 8);
        field.FontSize = 13;
        stack.Children.Add(field);
        return label;
    }

    private void ShowServerDialog()
    {
        serverTitle.Text = T("connectServer");
        serverHint.Text = T("serverDialogHint");
        serverAddressLabel.Text = T("serverAddress");
        serverUserLabel.Text = T("username");
        serverPasswordLabel.Text = T("password");
        System.Windows.Automation.AutomationProperties.SetName(serverAddress, serverAddressLabel.Text);
        System.Windows.Automation.AutomationProperties.SetName(serverUser, serverUserLabel.Text);
        System.Windows.Automation.AutomationProperties.SetName(serverPassword, serverPasswordLabel.Text);
        serverCancelButton.Content = T("dialogCancel");
        serverConnectButton.Content = T("connect");
        serverPassword.Password = "";
        serverMessage.Text = "";
        serverLayer.Visibility = Visibility.Visible;
        UpdateServerButton();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate { serverAddress.Focus(); }));
    }

    private void CloseServerDialog()
    {
        serverAttempt++;
        serverPassword.Password = "";
        serverLayer.Visibility = Visibility.Collapsed;
        serverLayer.IsEnabled = true;
    }

    private void UpdateServerButton()
    {
        SetActionEnabled(serverConnectButton, serverAddress.Text.Trim().Length > 0 && serverUser.Text.Trim().Length > 0 && serverPassword.Password.Length > 0);
    }

    private void ConnectServer()
    {
        if (!serverConnectButton.IsEnabled) return;
        ServerConfig config = ServerConfig.Create(serverAddress.Text, serverUser.Text, serverPassword.Password);
        int attempt = ++serverAttempt;
        SetActionEnabled(serverConnectButton, false);
        serverMessage.Foreground = MakeBrush("#A2AAAF");
        serverMessage.Text = T("connecting");
        RunInBackground(delegate
            {
                Subsonic.Ping(config);
                return true;
            },
            delegate
            {
                if (attempt != serverAttempt) return;
                CloseServerDialog();
                server = config;
                ServerConfig.Current = config;
                SaveState();
                RefreshServer(false);
            },
            delegate(Exception error)
            {
                if (attempt != serverAttempt) return;
                serverMessage.Foreground = MakeBrush("#F0A0A0");
                serverMessage.Text = DescribeOnlineError(error);
                UpdateServerButton();
            });
    }

    // ───── Radio ─────

    private void BuildRadioPanel(Grid main)
    {
        radioPanel = new Grid { Visibility = Visibility.Collapsed };
        radioPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        radioPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(radioPanel, 1);
        main.Children.Add(radioPanel);
        radioChoices = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        radioPanel.Children.Add(radioChoices);

        stationList = MakeBrowserList();
        stationList.ItemTemplate = (DataTemplate)XamlReader.Parse(StationTemplate);
        ScrollViewer.SetCanContentScroll(stationList, true);
        VirtualizingStackPanel.SetVirtualizationMode(stationList, VirtualizationMode.Recycling);
        Border box = new Border { Background = PanelBrush, CornerRadius = new CornerRadius(8), Padding = new Thickness(4, 6, 2, 6), Child = stationList };
        Grid.SetRow(box, 1);
        radioPanel.Children.Add(box);
        stationList.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(delegate(object sender, RoutedEventArgs args)
        {
            StationItem item = DataContextOf(args.OriginalSource) as StationItem;
            if (item != null) ToggleStation(item);
        }));
        stationList.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs args)
        {
            if (FindAncestor<ButtonBase>(args.OriginalSource as DependencyObject) != null) return;
            StationItem item = DataContextOf(args.OriginalSource) as StationItem;
            if (item != null) PlayStation(item);
        };

        StackPanel note = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 380 };
        Grid.SetRow(note, 1);
        radioPanel.Children.Add(note);
        radioNote = MakeText("", 13, "#92999F", null);
        radioNote.TextAlignment = TextAlignment.Center;
        radioNote.TextWrapping = TextWrapping.Wrap;
        note.Children.Add(radioNote);
        radioRetryButton = MakeSettingsAction("", false);
        radioRetryButton.HorizontalAlignment = HorizontalAlignment.Center;
        radioRetryButton.Margin = new Thickness(0, 12, 0, 0);
        radioRetryButton.Click += delegate { LoadStations(true); };
        note.Children.Add(radioRetryButton);
    }

    private void UpdateRadioPage()
    {
        bool radio = IsRadioMode;
        radioButton.Content = T("radioNav");
        radioButton.Background = MakeBrush(radio ? "#28293D" : "Transparent");
        radioButton.Foreground = MakeBrush(radio ? "#CCD1F9" : "#DDE1E3");
        radioPanel.Visibility = radio ? Visibility.Visible : Visibility.Collapsed;
        libraryContent.Visibility = radio ? Visibility.Collapsed : Visibility.Visible;
        searchHint.Text = T(radio ? "radioSearch" : "searchHint");
        searchBox.ToolTip = radio ? null : T("searchTooltip");
        if (!radio) return;
        pageTitle.Text = T("radioPage");
        eyebrow.Text = T("onlineHeading");
        viewSwitch.Visibility = Visibility.Collapsed;
        radioRetryButton.Content = T("retry");
        radioChoices.Children.Clear();
        radioChoices.Children.Add(MakeChoice(new[] { CountryName(), T("radioTop"), T("radioSaved") }, radioMode, delegate(int index)
        {
            radioMode = index;
            UpdateRadioPage();
            LoadStations(false);
        }));
        Button country = MakeSettingsAction(T("changeCountry"), false);
        country.Margin = new Thickness(12, 0, 0, 0);
        country.Click += delegate { PromptCountry(); };
        radioChoices.Children.Add(country);
        UpdateRadioNote();
    }

    private string CountryName()
    {
        return language == "en" ? radioCountry.EnglishName : radioCountry.DisplayName;
    }

    private void PromptCountry()
    {
        ShowDialog(T("countryTitle"), T("countryMessage"), CountryName(), T("countryConfirm"), false,
            delegate(string typed)
            {
                radioCountry = FindCountry(typed);
                radioMode = 0;
                SaveState();
                UpdateRadioPage();
                LoadStations(true);
            },
            typed => FindCountry(typed) != null);
    }

    // By name (in English, the Windows language or the country's own) or two-letter code.
    private static RegionInfo FindCountry(string typed)
    {
        typed = typed.Trim();
        List<RegionInfo> regions = CultureInfo.GetCultures(CultureTypes.SpecificCultures)
            .Select(culture => { try { return new RegionInfo(culture.LCID); } catch (ArgumentException) { return null; } })
            .Where(region => region != null && region.TwoLetterISORegionName.Length == 2)
            .GroupBy(region => region.TwoLetterISORegionName).Select(group => group.First()).ToList();
        return regions.FirstOrDefault(region => new[] { region.TwoLetterISORegionName, region.EnglishName, region.DisplayName, region.NativeName }
            .Any(name => String.Equals(name, typed, StringComparison.CurrentCultureIgnoreCase)));
    }

    // Called whenever the library page would refresh; searching waits until typing pauses.
    private void RefreshRadio()
    {
        radioTimer.Stop();
        if (RadioKey() != radioShown) radioTimer.Start();
    }

    private string RadioKey()
    {
        return radioMode + "\n" + searchBox.Text.Trim();
    }

    private void LoadStations(bool force)
    {
        string key = RadioKey();
        if (!force && key == radioShown && radioMode != 2) return;
        radioShown = key;
        radioProblem = null;
        int request = ++radioRequest;
        string query = searchBox.Text.Trim();
        if (radioMode == 2)
        {
            ShowStations(savedStations.Where(station => query.Length == 0 || Contains(station.Name, query)).ToList());
            return;
        }
        string country = radioMode == 0 ? radioCountry.TwoLetterISORegionName : null;
        stationItems = new List<StationItem>();
        stationList.ItemsSource = null;
        radioProblem = "loading";
        UpdateRadioNote();
        RunInBackground(delegate { return RadioBrowser.Search(query, country); },
            delegate(List<Station> stations)
            {
                if (request != radioRequest) return;
                radioProblem = null;
                ShowStations(stations);
            },
            delegate(Exception error)
            {
                if (request != radioRequest) return;
                radioProblem = DescribeOnlineError(error);
                radioShown = null;
                UpdateRadioNote();
            });
    }

    private void ShowStations(List<Station> stations)
    {
        HashSet<string> saved = new HashSet<string>(savedStations.Select(station => station.Id));
        stationItems = stations.Select(station => new StationItem(station, Dispatcher, data => DecodeCover(data, 96))
        {
            Saved = saved.Contains(station.Id),
            StarTip = T(saved.Contains(station.Id) ? "unsaveStation" : "saveStation")
        }).ToList();
        stationList.ItemsSource = stationItems;
        if (stationItems.Count > 0) stationList.ScrollIntoView(stationItems[0]);
        MarkPlayingStation();
        UpdateRadioNote();
    }

    private void UpdateRadioNote()
    {
        bool failed = radioProblem != null && radioProblem != "loading";
        radioNote.Text = radioProblem == "loading" ? T("radioLoading")
            : failed ? T("radioError") + "\n" + radioProblem
            : stationItems.Count > 0 ? ""
            : T(radioMode == 2 && savedStations.Count == 0 ? "radioNoSaved" : "noResultsTitle");
        radioRetryButton.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
        if (IsRadioMode) librarySummary.Text = T("radioCredit");
    }

    private void MarkPlayingStation()
    {
        string path = currentTrack != null && currentTrack.IsRadio && (engine.IsActive || engine.IsOpening) ? currentTrack.Path : null;
        foreach (StationItem item in stationItems) item.Playing = path == Track.RadioPrefix + item.Station.Id;
        MarkPlayingYouTube();
    }

    private void ToggleStation(StationItem item)
    {
        int removed = savedStations.RemoveAll(station => station.Id == item.Station.Id);
        if (removed == 0) savedStations.Add(item.Station);
        item.Saved = removed == 0;
        item.StarTip = T(removed == 0 ? "unsaveStation" : "saveStation");
        ShowMessage(T(removed == 0 ? "stationSaved" : "stationRemoved"));
        SaveState();
        if (radioMode == 2) LoadStations(true);
    }

    // The shown stations become the play order, so Next and Previous switch stations.
    private void PlayStation(StationItem item)
    {
        List<Track> tracks = stationItems.Select(other => other.Station.ToTrack(T("radioPage"))).ToList();
        StartPlayback(tracks, tracks[stationItems.IndexOf(item)]);
    }

    private void HandleRadioTitle(Track track, string title)
    {
        string text = title.Length > 0 ? title : track.StationName;
        if (track.Title == text) return;
        track.Title = text;
        if (currentTrack != track) return;
        UpdateNowPlaying();
        discordForce = true;
    }
}

internal static class OnlineTexts
{
    private static readonly Dictionary<string, string> English = new Dictionary<string, string>
    {
        { "onlineHeading", "ONLINE" }, { "radioNav", "◉    Radio" }, { "radioPage", "Internet radio" },
        { "musicServer", "Music server" },
        { "musicServerHint", "Stream your own collection from Navidrome, Jellyfin, Gonic, Airsonic or any other Subsonic-compatible server." },
        { "connectServer", "Connect a music server" },
        { "serverDialogHint", "Enter the address of your server and your account there. The password is not saved, only a login token made from it." },
        { "serverAddress", "Server address" }, { "username", "Username" }, { "password", "Password" },
        { "connect", "Connect" }, { "connecting", "Connecting…" }, { "connectingTo", "Connecting: {0}" },
        { "disconnect", "Disconnect" }, { "refresh", "Refresh" },
        { "disconnectTitle", "Disconnect this server?" },
        { "disconnectMessage", "Its songs disappear from Graxify. Nothing on the server is changed, and favorites and playlists come back when you connect again." },
        { "serverLoading", "Loading songs from the server…" }, { "serverOffline", "Not reachable" },
        { "serverSongs", "{0} songs on the server" }, { "serverLoaded", "{0} songs loaded from the server" },
        { "serverDisconnected", "Music server disconnected" },
        { "radioSearch", "Search stations" }, { "radioTop", "Popular" }, { "radioSaved", "Saved" },
        { "changeCountry", "Country…" }, { "countryTitle", "Stations from which country?" },
        { "countryMessage", "Type the country's name in English or its two-letter code, for example Indonesia or ID." }, { "countryConfirm", "Show stations" },
        { "radioLoading", "Loading stations…" }, { "radioError", "Could not load the station list." },
        { "radioNoSaved", "No saved stations yet. Click ☆ next to a station to save it." },
        { "radioCredit", "Stations from radio-browser.info, a free community directory" },
        { "saveStation", "Save station" }, { "unsaveStation", "Remove from saved" },
        { "stationSaved", "Station saved" }, { "stationRemoved", "Station removed" },
        { "live", "LIVE" }, { "retry", "Try again" },
        { "errorHost", "Server not found. Check the address and your internet connection." },
        { "errorConnect", "Could not connect. Check the address and port, and that the server is running." },
        { "errorSsl", "The secure connection failed. Check the server's certificate, or use http:// if it has none." },
        { "errorFormat", "This stream cannot be played on Windows." },
        { "errorNotSubsonic", "There is no Subsonic-compatible music server at this address." },
        { "ytNav", "▶    YouTube Music" }, { "ytPage", "YouTube Music" }, { "ytSearch", "Search songs on YouTube Music" },
        { "ytRecent", "Recently played" }, { "ytResults", "Songs" }, { "ytLoading", "Searching…" },
        { "ytNoRecent", "Search for a song to start listening. Songs you play show up here." },
        { "ytError", "Could not reach YouTube Music." },
        { "ytBlocked", "YouTube wants to check that you are not a bot on this network. Try again later or on another network." },
        { "ytCredit", "Streaming from YouTube Music. Nothing is downloaded." },
        { "audiusCredit", "Songs from Audius, where artists share their music for free." },
        { "audiusTip", "Audius: free, full songs uploaded by the artists themselves" },
        { "jamendoCredit", "Songs from Jamendo, free to listen under Creative Commons licences." },
        { "jamendoTip", "Jamendo: free songs under Creative Commons licences" },
        { "ytSongRadio", "Song radio" }, { "ytRadioOf", "Song radio · {0}" }, { "ytRadioLoading", "Finding similar songs…" },
        { "ytRadioEmpty", "No similar songs found." }, { "ytCloseRadio", "Close radio" },
        { "ytFavorite", "Add to favorites" }, { "ytUnfavorite", "Remove from favorites" },
        { "ytFavoriteAdded", "Added to favorites" }, { "ytFavoriteRemoved", "Removed from favorites" },
        { "settingsAutoplay", "Smart autoplay" },
        { "autoplayTip", "When the last song starts, similar songs from YouTube Music are added after it, so the music keeps going." },
        { "ytAutoplayOn", "✦ Autoplay: on" }, { "ytAutoplayOff", "✦ Autoplay: off" },
        { "ytAutoplayAdded", "Autoplay: {0} similar songs added" }
    };

    private static readonly Dictionary<string, string> Indonesian = new Dictionary<string, string>
    {
        { "onlineHeading", "ONLINE" }, { "radioNav", "◉    Radio" }, { "radioPage", "Radio internet" },
        { "musicServer", "Server musik" },
        { "musicServerHint", "Streaming koleksimu sendiri dari Navidrome, Jellyfin, Gonic, Airsonic, atau server lain yang kompatibel dengan Subsonic." },
        { "connectServer", "Hubungkan server musik" },
        { "serverDialogHint", "Masukkan alamat server dan akunmu di sana. Kata sandi tidak disimpan, hanya token login yang dibuat darinya." },
        { "serverAddress", "Alamat server" }, { "username", "Nama pengguna" }, { "password", "Kata sandi" },
        { "connect", "Hubungkan" }, { "connecting", "Menghubungkan…" }, { "connectingTo", "Menghubungkan: {0}" },
        { "disconnect", "Putuskan" }, { "refresh", "Muat ulang" },
        { "disconnectTitle", "Putuskan server ini?" },
        { "disconnectMessage", "Lagu-lagunya hilang dari Graxify. Isi server tidak berubah, dan favorit serta playlist muncul lagi saat kamu menghubungkannya kembali." },
        { "serverLoading", "Memuat lagu dari server…" }, { "serverOffline", "Tidak bisa dihubungi" },
        { "serverSongs", "{0} lagu di server" }, { "serverLoaded", "{0} lagu dimuat dari server" },
        { "serverDisconnected", "Server musik diputuskan" },
        { "radioSearch", "Cari stasiun" }, { "radioTop", "Populer" }, { "radioSaved", "Tersimpan" },
        { "changeCountry", "Negara…" }, { "countryTitle", "Stasiun dari negara mana?" },
        { "countryMessage", "Ketik nama negara dalam bahasa Inggris atau kode dua hurufnya, misalnya Indonesia atau ID." }, { "countryConfirm", "Tampilkan" },
        { "radioLoading", "Memuat stasiun…" }, { "radioError", "Daftar stasiun gagal dimuat." },
        { "radioNoSaved", "Belum ada stasiun tersimpan. Klik ☆ di samping stasiun untuk menyimpannya." },
        { "radioCredit", "Stasiun dari radio-browser.info, direktori komunitas gratis" },
        { "saveStation", "Simpan stasiun" }, { "unsaveStation", "Hapus dari tersimpan" },
        { "stationSaved", "Stasiun disimpan" }, { "stationRemoved", "Stasiun dihapus" },
        { "live", "LIVE" }, { "retry", "Coba lagi" },
        { "errorHost", "Server tidak ditemukan. Periksa alamatnya dan koneksi internetmu." },
        { "errorConnect", "Gagal terhubung. Periksa alamat dan port, serta pastikan servernya menyala." },
        { "errorSsl", "Koneksi aman gagal. Periksa sertifikat server, atau pakai http:// kalau memang tidak punya." },
        { "errorFormat", "Siaran atau format ini tidak bisa diputar di Windows." },
        { "errorNotSubsonic", "Tidak ada server musik yang kompatibel dengan Subsonic di alamat ini." },
        { "ytNav", "▶    YouTube Music" }, { "ytPage", "YouTube Music" }, { "ytSearch", "Cari lagu di YouTube Music" },
        { "ytRecent", "Baru diputar" }, { "ytResults", "Lagu" }, { "ytLoading", "Mencari…" },
        { "ytNoRecent", "Cari lagu untuk mulai mendengarkan. Lagu yang kamu putar muncul di sini." },
        { "ytError", "YouTube Music tidak bisa dihubungi." },
        { "ytBlocked", "YouTube ingin memastikan kamu bukan bot di jaringan ini. Coba lagi nanti atau pakai jaringan lain." },
        { "ytCredit", "Streaming dari YouTube Music. Tidak ada yang diunduh." },
        { "audiusCredit", "Lagu dari Audius, tempat artis membagikan musiknya gratis." },
        { "audiusTip", "Audius: lagu penuh gratis yang diunggah sendiri oleh artisnya" },
        { "jamendoCredit", "Lagu dari Jamendo, gratis didengar dengan lisensi Creative Commons." },
        { "jamendoTip", "Jamendo: lagu gratis dengan lisensi Creative Commons" },
        { "ytSongRadio", "Radio lagu" }, { "ytRadioOf", "Radio lagu · {0}" }, { "ytRadioLoading", "Mencari lagu yang mirip…" },
        { "ytRadioEmpty", "Tidak ada lagu mirip yang ditemukan." }, { "ytCloseRadio", "Tutup radio" },
        { "ytFavorite", "Tambah ke favorit" }, { "ytUnfavorite", "Hapus dari favorit" },
        { "ytFavoriteAdded", "Ditambahkan ke favorit" }, { "ytFavoriteRemoved", "Dihapus dari favorit" },
        { "settingsAutoplay", "Autoplay pintar" },
        { "autoplayTip", "Saat lagu terakhir mulai, lagu-lagu mirip dari YouTube Music ditambahkan setelahnya, jadi musik terus berjalan." },
        { "ytAutoplayOn", "✦ Autoplay: nyala" }, { "ytAutoplayOff", "✦ Autoplay: mati" },
        { "ytAutoplayAdded", "Autoplay: {0} lagu mirip ditambahkan" }
    };

    public static string Get(string language, string key)
    {
        string value;
        return (language == "en" ? English : Indonesian).TryGetValue(key, out value) ? value : key;
    }
}
