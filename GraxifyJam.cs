// Jam: listening together, like Spotify Jam. Everyone in a Jam shares one queue and hears the same song at
// the same moment. A small relay (jam-server/, a Cloudflare Worker) keeps the queue and the playback clock;
// each player streams the song from YouTube Music itself, so no audio goes through the relay.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

// The connection to one Jam. Reconnects by itself; messages arrive on a worker thread.
internal sealed class JamClient
{
    public static string Server
    {
        get
        {
            string custom = Environment.GetEnvironmentVariable("GRAXIFY_JAM_URL");
            return String.IsNullOrEmpty(custom) ? "https://graxify-jam.siegcles.workers.dev" : custom.TrimEnd('/');
        }
    }

    public event Action<Dictionary<string, object>> Message;
    public event Action<string> Status;          // "connected", "reconnecting", or "closed:<reason>"

    private readonly string url;
    private readonly object sendGate = new object();
    private ClientWebSocket socket;
    private volatile bool closing;
    private double offset;                       // server clock minus ours, in ms
    private double bestRoundTrip = Double.MaxValue;
    private Timer pinger;

    public JamClient(string code, string member, string name)
    {
        url = Server.Replace("https://", "wss://").Replace("http://", "ws://") + "/jam/" + code + "/ws?member=" + Uri.EscapeDataString(member)
            + "&name=" + Uri.EscapeDataString(name) + "&platform=windows";
    }

    public static string Create(string member, string name)
    {
        HttpWebPost post = new HttpWebPost();
        string reply = post.Send(Server + "/jam/new", new JavaScriptSerializer().Serialize(new Dictionary<string, object> { { "member", member }, { "name", name } }));
        Dictionary<string, object> data = Web.ParseJson(reply) as Dictionary<string, object>;
        object code;
        if (data == null || !data.TryGetValue("code", out code)) throw new IOException("busy");
        return (string)code;
    }

    public void Start()
    {
        Thread thread = new Thread(Run) { IsBackground = true, Name = "Jam" };
        thread.Start();
        pinger = new Timer(delegate { Ping(); }, null, 500, 10000);
    }

    // Milliseconds on the server's clock.
    public double ServerNow
    {
        get { return (DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds + offset; }
    }

    private static double LocalNow
    {
        get { return (DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds; }
    }

    private void Run()
    {
        int failures = 0;
        while (!closing)
        {
            ClientWebSocket ws = null;
            string ending = null;
            try
            {
                ws = new ClientWebSocket();
                ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
                ws.ConnectAsync(new Uri(url), CancellationToken.None).Wait(20000);
                if (ws.State != WebSocketState.Open) throw new IOException("connect");
                socket = ws;
                failures = 0;
                bestRoundTrip = Double.MaxValue;
                RaiseStatus("connected");
                Ping();
                byte[] buffer = new byte[65536];
                MemoryStream message = new MemoryStream();
                while (!closing && ws.State == WebSocketState.Open)
                {
                    WebSocketReceiveResult result = ws.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None).Result;
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        int code = ws.CloseStatus.HasValue ? (int)ws.CloseStatus.Value : 0;
                        // 4000–4003: refused, replaced by a newer connection, removed by the host, or the Jam ended.
                        if (code >= 4000 && code <= 4003) ending = ws.CloseStatusDescription ?? "closed";
                        break;
                    }
                    message.Write(buffer, 0, result.Count);
                    if (!result.EndOfMessage) continue;
                    string text = Encoding.UTF8.GetString(message.ToArray());
                    message.SetLength(0);
                    Handle(text);
                }
            }
            catch (Exception)
            {
                // The network went away; try again below.
            }
            socket = null;
            try { if (ws != null) ws.Dispose(); } catch (Exception) { }
            if (ending != null)
            {
                closing = true;
                RaiseStatus("closed:" + ending);
                break;
            }
            if (closing) break;
            failures++;
            RaiseStatus("reconnecting");
            Thread.Sleep(Math.Min(15000, 1000 * (1 << Math.Min(failures - 1, 4))));
        }
        if (pinger != null) pinger.Dispose();
    }

    private void Handle(string text)
    {
        Dictionary<string, object> message;
        try { message = Web.ParseJson(text) as Dictionary<string, object>; }
        catch (Exception) { return; }
        if (message == null) return;
        string type = Web.Text(message, "type");
        if (type == "pong")
        {
            double sent = Web.Number(message, "t", 0), server = Web.Number(message, "server", 0), now = LocalNow;
            double roundTrip = now - sent;
            // The answer with the shortest round trip gives the best guess of the clock difference.
            if (roundTrip >= 0 && roundTrip <= bestRoundTrip * 1.5 + 20)
            {
                if (roundTrip < bestRoundTrip) bestRoundTrip = roundTrip;
                offset = server - (sent + now) / 2;
            }
            return;
        }
        if (type == "keepalive-ok") return;
        Action<Dictionary<string, object>> handler = Message;
        if (handler != null) handler(message);
    }

    private void Ping()
    {
        Send(new Dictionary<string, object> { { "type", "ping" }, { "t", LocalNow } });
    }

    public bool Send(Dictionary<string, object> message)
    {
        ClientWebSocket ws = socket;
        if (ws == null || ws.State != WebSocketState.Open) return false;
        byte[] data = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(message));
        try
        {
            lock (sendGate) ws.SendAsync(new ArraySegment<byte>(data), WebSocketMessageType.Text, true, CancellationToken.None).Wait(10000);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public void Close()
    {
        closing = true;
        ClientWebSocket ws = socket;
        if (ws != null)
        {
            try { ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None).Wait(2000); }
            catch (Exception) { }
        }
        if (pinger != null) pinger.Dispose();
    }

    private void RaiseStatus(string status)
    {
        Action<string> handler = Status;
        if (handler != null) handler(status);
    }
}

// A small JSON POST.
internal sealed class HttpWebPost
{
    public string Send(string url, string body)
    {
        System.Net.HttpWebRequest request = Web.Create(url, 15000);
        request.Method = "POST";
        request.ContentType = "application/json";
        byte[] data = Encoding.UTF8.GetBytes(body);
        request.ContentLength = data.Length;
        using (Stream stream = request.GetRequestStream()) stream.Write(data, 0, data.Length);
        using (System.Net.WebResponse response = request.GetResponse())
        using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
            return reader.ReadToEnd();
    }
}

internal static class JamTexts
{
    private static readonly Dictionary<string, string> English = new Dictionary<string, string>
    {
        { "jamNav", "◎    Jam" }, { "jamPage", "Jam" }, { "jamEyebrow", "LISTEN TOGETHER" },
        { "jamCredit", "Songs play from YouTube Music on each person's device." }, { "jamSummary", "Share the code with friends so they can join." },
        { "jamIntro", "Listen with friends anywhere, at the same moment. Everyone can add songs to one shared queue; each person's Graxify plays them in sync." },
        { "jamYourName", "Your name in the Jam" }, { "jamStart", "Start a Jam" }, { "jamOr", "or join a friend's Jam" },
        { "jamDiscordInvite", "Jam invite on Discord" },
        { "jamDiscordInviteHint", "While you're in a Jam, your Discord status shows its code and a way in. Join button: friends with Graxify on a computer join in one click. Link: a \u201cJoin Jam\u201d button that opens the invite page, for everyone." },
        { "jamDiscordLink", "Link" }, { "jamDiscordButton", "Join button" }, { "jamDiscordJoin", "Join Jam" },
        { "jamAlreadyIn", "You're in another Jam. Leave it first to join this one." },
        { "jamFromDiscord", "Joining {0}'s Jam from Discord…" },
        { "jamCodeHint", "Code, e.g. K7Q2XM" }, { "jamJoin", "Join" }, { "jamStarting", "Starting a Jam…" }, { "jamJoining", "Joining…" },
        { "jamNeedName", "Type your name first, so friends know who you are." },
        { "jamCode", "JAM CODE" }, { "jamCopyLink", "Copy invite link" }, { "jamLinkCopied", "Invite link copied" },
        { "jamMembers", "IN THIS JAM ({0})" }, { "jamHostTag", "host" }, { "jamYouTag", "you" },
        { "jamGuestsControl", "Friends can play, pause and skip" }, { "jamLeave", "Leave Jam" }, { "jamEnd", "End Jam for everyone" },
        { "jamQueue", "SHARED QUEUE" }, { "jamEmpty", "The queue is empty. Search above, or right-click any song and choose “Add to Jam”." },
        { "jamSearchHint", "Search YouTube Music to add to the Jam" }, { "jamAdd", "+ Add" }, { "jamAddNext", "Play next" },
        { "jamAddedBy", "added by {0}" }, { "jamRemove", "Remove" }, { "jamNowPlaying", "▶ Now playing" },
        { "jamAdded", "{0} added {1}" }, { "jamAddedMany", "{0} added {1} songs" }, { "jamJoined", "{0} joined the Jam" }, { "jamLeft", "{0} left the Jam" },
        { "jamReconnecting", "Connection lost. Reconnecting…" }, { "jamConnected", "Connected to the Jam" },
        { "jamNoJam", "There is no Jam with that code. Check it, or ask for a new one." },
        { "jamFull", "That Jam is full (20 people)." }, { "jamKicked", "The host removed you from the Jam." },
        { "jamEnded", "The Jam has ended." }, { "jamReplaced", "You joined this Jam from somewhere else." },
        { "jamOffline", "The Jam server could not be reached. Check your connection." },
        { "jamNotAllowed", "Only the host can do that in this Jam." }, { "menuAddToJam", "Add to Jam" },
        { "jamLooking", "Looking for {0} on YouTube Music…" }, { "jamNotFound", "Couldn't find “{0}” on YouTube Music." },
        { "jamAutoplay", "Jam autoplay: {0} similar songs added" }, { "jamEndConfirm", "End the Jam for everyone?" },
        { "jamEndMessage", "Everyone leaves and the shared queue is gone." }
    };

    private static readonly Dictionary<string, string> Indonesian = new Dictionary<string, string>
    {
        { "jamNav", "◎    Jam" }, { "jamPage", "Jam" }, { "jamEyebrow", "DENGAR BARENG" },
        { "jamCredit", "Lagu diputar dari YouTube Music di perangkat masing-masing." }, { "jamSummary", "Bagikan kodenya ke teman supaya mereka bisa gabung." },
        { "jamIntro", "Dengerin musik bareng teman di mana saja, di detik yang sama. Semua bisa menambah lagu ke satu antrean bersama; Graxify tiap orang memutarnya serempak." },
        { "jamYourName", "Namamu di Jam" }, { "jamStart", "Mulai Jam" }, { "jamOr", "atau gabung ke Jam teman" },
        { "jamDiscordInvite", "Undangan Jam di Discord" },
        { "jamDiscordInviteHint", "Saat kamu di Jam, status Discord-mu menampilkan kodenya dan cara masuk. Tombol Join: teman yang punya Graxify di komputer langsung masuk sekali klik. Link: tombol \u201cJoin Jam\u201d yang membuka halaman undangan, untuk semua orang." },
        { "jamDiscordLink", "Link" }, { "jamDiscordButton", "Tombol Join" }, { "jamDiscordJoin", "Join Jam" },
        { "jamAlreadyIn", "Kamu sedang di Jam lain. Keluar dulu untuk gabung ke Jam ini." },
        { "jamFromDiscord", "Bergabung ke Jam {0} dari Discord…" },
        { "jamCodeHint", "Kode, mis. K7Q2XM" }, { "jamJoin", "Gabung" }, { "jamStarting", "Memulai Jam…" }, { "jamJoining", "Bergabung…" },
        { "jamNeedName", "Isi namamu dulu, supaya teman tahu siapa kamu." },
        { "jamCode", "KODE JAM" }, { "jamCopyLink", "Salin link undangan" }, { "jamLinkCopied", "Link undangan disalin" },
        { "jamMembers", "DI JAM INI ({0})" }, { "jamHostTag", "host" }, { "jamYouTag", "kamu" },
        { "jamGuestsControl", "Teman boleh putar, jeda, dan skip" }, { "jamLeave", "Keluar dari Jam" }, { "jamEnd", "Akhiri Jam untuk semua" },
        { "jamQueue", "ANTREAN BERSAMA" }, { "jamEmpty", "Antrean masih kosong. Cari lagu di atas, atau klik kanan lagu mana pun lalu pilih “Tambahkan ke Jam”." },
        { "jamSearchHint", "Cari di YouTube Music untuk ditambahkan ke Jam" }, { "jamAdd", "+ Tambah" }, { "jamAddNext", "Putar berikutnya" },
        { "jamAddedBy", "ditambahkan {0}" }, { "jamRemove", "Hapus" }, { "jamNowPlaying", "▶ Sedang diputar" },
        { "jamAdded", "{0} menambahkan {1}" }, { "jamAddedMany", "{0} menambahkan {1} lagu" }, { "jamJoined", "{0} bergabung ke Jam" }, { "jamLeft", "{0} keluar dari Jam" },
        { "jamReconnecting", "Koneksi terputus. Menyambung ulang…" }, { "jamConnected", "Tersambung ke Jam" },
        { "jamNoJam", "Tidak ada Jam dengan kode itu. Cek lagi, atau minta kode baru." },
        { "jamFull", "Jam itu sudah penuh (20 orang)." }, { "jamKicked", "Host mengeluarkanmu dari Jam." },
        { "jamEnded", "Jam sudah berakhir." }, { "jamReplaced", "Kamu bergabung ke Jam ini dari tempat lain." },
        { "jamOffline", "Server Jam tidak bisa dihubungi. Cek koneksimu." },
        { "jamNotAllowed", "Di Jam ini hanya host yang bisa melakukan itu." }, { "menuAddToJam", "Tambahkan ke Jam" },
        { "jamLooking", "Mencari {0} di YouTube Music…" }, { "jamNotFound", "“{0}” tidak ditemukan di YouTube Music." },
        { "jamAutoplay", "Autoplay Jam: {0} lagu mirip ditambahkan" }, { "jamEndConfirm", "Akhiri Jam untuk semua?" },
        { "jamEndMessage", "Semua orang keluar dan antrean bersama dihapus." }
    };

    public static string Get(string language, string key)
    {
        string value;
        return (language == "en" ? English : Indonesian).TryGetValue(key, out value) ? value : key;
    }
}

internal sealed partial class PlayerWindow
{
    private JamClient jam;
    private string jamCode;
    private string jamMember;
    private string jamName = "";
    private bool jamIsHost;
    private Dictionary<string, object> jamState;
    private long jamPlayingKey = -1;
    private DateTime jamSeekQuiet = DateTime.MinValue;
    private long jamAutoplayFor = -1;
    private bool jamApplying;
    private readonly DispatcherTimer jamTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer jamSearchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
    private int jamSearchRequest;
    private List<Track> jamResults = new List<Track>();
    private Button jamButton;
    private Grid jamPanel;
    private StackPanel jamStartView, jamQueueStack, jamSide, jamResultsStack;
    private Grid jamInView;
    private TextBox jamNameBox, jamCodeBox;
    private TextBlock jamStartStatus;

    private bool InJam { get { return jam != null; } }
    private bool IsJamMode { get { return libraryMode == "Jam"; } }

    private string TJ(string key)
    {
        return JamTexts.Get(language, key);
    }

    private Button MakeJamButton()
    {
        jamButton = MakeButton("", "Transparent", "#DDDBE5", new Thickness(12, 9, 12, 9));
        jamButton.HorizontalContentAlignment = HorizontalAlignment.Left;
        jamButton.Click += delegate { SetLibraryMode("Jam"); };
        return jamButton;
    }

    private void LoadJamState()
    {
        jamMember = String.IsNullOrEmpty(savedState.JamMember) ? Guid.NewGuid().ToString("N") : savedState.JamMember;
        jamName = savedState.JamName ?? "";
    }

    private void SaveJamState(PlayerState state)
    {
        state.JamMember = jamMember;
        state.JamName = jamName;
    }

    // ── The page ──

    private void BuildJamPanel(Grid main)
    {
        jamPanel = new Grid { Visibility = Visibility.Collapsed };
        Grid.SetRow(jamPanel, 1);
        main.Children.Add(jamPanel);

        // Not in a Jam: start one or join one.
        jamStartView = new StackPanel { MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(4, 10, 0, 0) };
        jamPanel.Children.Add(jamStartView);

        // In a Jam: the shared queue on the left, the Jam itself on the right.
        jamInView = new Grid { Visibility = Visibility.Collapsed };
        jamInView.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        jamInView.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        jamInView.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
        jamPanel.Children.Add(jamInView);
        ScrollViewer queueScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Border queueBox = new Border { Background = PanelBrush, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 10, 8, 10), Child = queueScroll };
        jamInView.Children.Add(queueBox);
        StackPanel left = new StackPanel();
        queueScroll.Content = left;
        jamResultsStack = new StackPanel();
        left.Children.Add(jamResultsStack);
        jamQueueStack = new StackPanel();
        left.Children.Add(jamQueueStack);
        ScrollViewer sideScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Border sideBox = new Border { Background = PanelBrush, CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 12, 12, 12), Child = sideScroll };
        Grid.SetColumn(sideBox, 2);
        jamInView.Children.Add(sideBox);
        jamSide = new StackPanel();
        sideScroll.Content = jamSide;

        jamTimer.Tick += delegate { ApplyJamState(); };
        jamSearchTimer.Tick += delegate
        {
            jamSearchTimer.Stop();
            SearchForJam(searchBox.Text.Trim());
        };
    }

    private void BuildJamStartView()
    {
        jamStartView.Children.Clear();
        TextBlock intro = MakeText(TJ("jamIntro"), 13, "#ACA7BF", null);
        intro.TextWrapping = TextWrapping.Wrap;
        intro.Margin = new Thickness(0, 0, 0, 18);
        jamStartView.Children.Add(intro);
        jamStartView.Children.Add(MakeText(TJ("jamYourName"), 10.5, "#817D94", FontWeights.Bold));
        jamNameBox = JamTextBox(jamName, 40, 14);
        jamNameBox.Margin = new Thickness(0, 6, 0, 12);
        jamStartView.Children.Add(jamNameBox);
        Button start = MakeButton(TJ("jamStart"), "#B69AF8", "#1A1330", new Thickness(18, 10, 18, 10));
        start.FontWeight = FontWeights.Bold;
        start.HorizontalAlignment = HorizontalAlignment.Left;
        start.Click += delegate { StartJam(); };
        jamStartView.Children.Add(start);
        TextBlock or = MakeText(TJ("jamOr"), 11, "#817D94", null);
        or.Margin = new Thickness(0, 22, 0, 6);
        jamStartView.Children.Add(or);
        StackPanel joinRow = new StackPanel { Orientation = Orientation.Horizontal };
        jamCodeBox = JamTextBox("", 60, 15);
        jamCodeBox.Width = 190;
        jamCodeBox.CharacterCasing = CharacterCasing.Upper;
        jamCodeBox.ToolTip = TJ("jamCodeHint");
        jamCodeBox.KeyDown += delegate(object sender, KeyEventArgs args) { if (args.Key == Key.Enter) { JoinJam(jamCodeBox.Text); args.Handled = true; } };
        joinRow.Children.Add(jamCodeBox);
        Button join = MakeButton(TJ("jamJoin"), "#2A2140", "#D5C6FC", new Thickness(16, 8, 16, 8));
        join.Margin = new Thickness(8, 0, 0, 0);
        join.Click += delegate { JoinJam(jamCodeBox.Text); };
        joinRow.Children.Add(join);
        jamStartView.Children.Add(joinRow);
        jamStartStatus = MakeText("", 12, "#E8A0A0", null);
        jamStartStatus.TextWrapping = TextWrapping.Wrap;
        jamStartStatus.Margin = new Thickness(0, 14, 0, 0);
        jamStartView.Children.Add(jamStartStatus);
    }

    private TextBox JamTextBox(string text, int max, double size)
    {
        return new TextBox
        {
            Text = text, MaxLength = max, FontSize = size, Background = MakeBrush("#1E192F"), Foreground = MakeBrush("#E8E7ED"),
            BorderBrush = MakeBrush("#2E2940"), BorderThickness = new Thickness(1), Padding = new Thickness(10, 7, 10, 7), CaretBrush = AccentBrush
        };
    }

    private void UpdateJamPage()
    {
        bool active = IsJamMode;
        jamButton.Content = TJ("jamNav");
        jamButton.Background = MakeBrush(active ? "#2A2140" : "Transparent");
        jamButton.Foreground = MakeBrush(active ? "#D5C6FC" : InJam ? "#B69AF8" : "#DDDBE5");
        jamPanel.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        if (!active) return;
        libraryContent.Visibility = Visibility.Collapsed;
        pageTitle.Text = TJ("jamPage") + (InJam ? " · " + jamCode : "");
        eyebrow.Text = TJ("jamEyebrow");
        librarySummary.Text = InJam ? TJ("jamSummary") : TJ("jamCredit");
        viewSwitch.Visibility = Visibility.Collapsed;
        searchHint.Text = InJam ? TJ("jamSearchHint") : T("searchHint");
        searchBox.ToolTip = null;
        jamStartView.Visibility = InJam ? Visibility.Collapsed : Visibility.Visible;
        jamInView.Visibility = InJam ? Visibility.Visible : Visibility.Collapsed;
        if (!InJam) BuildJamStartView();
        else RenderJam();
    }

    private string CleanJamCode(string text)
    {
        string code = new string((text ?? "").ToUpperInvariant().Where(Char.IsLetterOrDigit).ToArray());
        if (code.Contains("C=")) code = code.Substring(code.LastIndexOf("C=", StringComparison.Ordinal) + 2);
        // A pasted invite link ends with the code.
        if (code.Length > 6) code = code.Substring(code.Length - 6);
        return code;
    }

    // ── Jam invites on Discord ──

    private int JamMemberCount()
    {
        return jamState == null ? 1 : Web.Items(Web.Child(jamState, "members")).Count();
    }

    // What of the Jam shows on Discord; the status is sent again when it changes.
    private string DiscordJamKey()
    {
        return InJam && discordJamInvite > 0 ? jamCode + "/" + JamMemberCount() + "/" + discordJamInvite : "";
    }

    // Someone pressed Join on a friend's Discord status (Discord started Graxify first when it was closed).
    private void JoinJamFromDiscord(string secret)
    {
        string code = CleanJamCode(secret);
        if (code.Length != 6) return;
        ShowFromTray();
        if (InJam)
        {
            SetLibraryMode("Jam");
            if (jamCode != code) ShowMessage(TJ("jamAlreadyIn"));
            return;
        }
        SetLibraryMode("Jam");
        if (jamNameBox != null && jamNameBox.Text.Trim().Length == 0)
            jamNameBox.Text = !String.IsNullOrEmpty(accountName) ? accountName : Environment.UserName;
        ShowMessage(String.Format(TJ("jamFromDiscord"), code));
        JoinJam(code);
    }

    // So Discord can start Graxify when a friend presses Join and it is not running (as games register themselves).
    private void RegisterDiscordLaunch()
    {
        try
        {
            if (!discordEnabled || !DiscordPresence.IsValidClientId(discordAppId)) return;
            System.Reflection.Assembly entry = System.Reflection.Assembly.GetEntryAssembly();
            if (entry == null || entry != typeof(PlayerWindow).Assembly) return;
            string command = "\"" + entry.Location + "\"";
            using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Classes\discord-" + discordAppId))
            {
                key.SetValue("", "URL:Run game " + discordAppId + " protocol");
                key.SetValue("URL Protocol", "");
                using (Microsoft.Win32.RegistryKey icon = key.CreateSubKey("DefaultIcon")) icon.SetValue("", entry.Location);
                using (Microsoft.Win32.RegistryKey open = key.CreateSubKey(@"shell\open\command")) open.SetValue("", command);
            }
        }
        catch (Exception) { }
    }

    private bool TakeJamName()
    {
        string name = jamNameBox == null ? jamName : jamNameBox.Text.Trim();
        if (name.Length == 0)
        {
            jamStartStatus.Text = TJ("jamNeedName");
            if (jamNameBox != null) jamNameBox.Focus();
            return false;
        }
        jamName = name;
        SaveState();
        return true;
    }

    private void StartJam()
    {
        if (InJam || !TakeJamName()) return;
        jamStartStatus.Foreground = MakeBrush("#ACA7BF");
        jamStartStatus.Text = TJ("jamStarting");
        string member = jamMember, name = jamName;
        RunInBackground(delegate { return JamClient.Create(member, name); },
            delegate(string code) { ConnectJam(code); },
            delegate(Exception error)
            {
                jamStartStatus.Foreground = MakeBrush("#E8A0A0");
                jamStartStatus.Text = TJ("jamOffline");
            });
    }

    private void JoinJam(string text)
    {
        if (InJam || !TakeJamName()) return;
        string code = CleanJamCode(text);
        if (code.Length != 6)
        {
            jamStartStatus.Foreground = MakeBrush("#E8A0A0");
            jamStartStatus.Text = TJ("jamNoJam");
            return;
        }
        jamStartStatus.Foreground = MakeBrush("#ACA7BF");
        jamStartStatus.Text = TJ("jamJoining");
        ConnectJam(code);
    }

    private void ConnectJam(string code)
    {
        jamCode = code;
        jamState = null;
        jamPlayingKey = -1;
        jamIsHost = false;
        JamClient client = new JamClient(code, jamMember, jamName);
        client.Message += delegate(Dictionary<string, object> message)
        {
            Dispatcher.BeginInvoke(new Action(delegate { if (jam == client) HandleJamMessage(message); }));
        };
        client.Status += delegate(string status)
        {
            Dispatcher.BeginInvoke(new Action(delegate { if (jam == client) HandleJamStatus(status); }));
        };
        jam = client;
        queue.Clear();
        client.Start();
        jamTimer.Start();
    }

    private void HandleJamStatus(string status)
    {
        if (status == "reconnecting")
        {
            if (jamState == null && IsJamMode && jamStartStatus != null && jamStartView.Visibility == Visibility.Visible)
            {
                // Never got in: the server is out of reach.
                LeaveJam(false);
                jamStartStatus.Foreground = MakeBrush("#E8A0A0");
                jamStartStatus.Text = TJ("jamOffline");
                return;
            }
            ShowMessage(TJ("jamReconnecting"));
        }
        else if (status == "connected")
        {
            if (jamState != null) ShowMessage(TJ("jamConnected"));
        }
        else if (status.StartsWith("closed:", StringComparison.Ordinal))
        {
            string reason = status.Substring(7);
            string text = reason == "no-jam" ? TJ("jamNoJam") : reason == "full" ? TJ("jamFull") : reason == "kicked" ? TJ("jamKicked")
                : reason == "ended" ? TJ("jamEnded") : reason == "replaced" ? TJ("jamReplaced") : TJ("jamEnded");
            bool joined = jamState != null;
            LeaveJam(false);
            if (!joined && jamStartStatus != null)
            {
                jamStartStatus.Foreground = MakeBrush("#E8A0A0");
                jamStartStatus.Text = text;
            }
            ShowMessage(text);
        }
    }

    private void HandleJamMessage(Dictionary<string, object> message)
    {
        string type = Web.Text(message, "type");
        switch (type)
        {
            case "welcome":
                object host;
                jamIsHost = message.TryGetValue("host", out host) && host is bool && (bool)host;
                break;
            case "state":
                bool first = jamState == null;
                jamState = message;
                if (first)
                {
                    if (!IsJamMode) SetLibraryMode("Jam");
                    else UpdateJamPage();
                }
                ApplyJamState();
                if (IsJamMode) RenderJam();
                JamAutoplay();
                break;
            case "added":
            {
                int count = (int)Web.Number(message, "count", 1);
                string name = Web.Text(message, "name");
                if (name != jamName || count > 1)
                    ShowMessage(count > 1 ? String.Format(TJ("jamAddedMany"), name, count) : String.Format(TJ("jamAdded"), name, Web.Text(message, "title")));
                break;
            }
            case "joined":
                if (Web.Text(message, "name") != jamName) ShowMessage(String.Format(TJ("jamJoined"), Web.Text(message, "name")));
                break;
            case "left":
                ShowMessage(String.Format(TJ("jamLeft"), Web.Text(message, "name")));
                break;
            case "kicked":
                HandleJamStatus("closed:kicked");
                break;
            case "jam-ended":
                HandleJamStatus("closed:ended");
                break;
            case "error":
            {
                string code = Web.Text(message, "code");
                if (code == "no-jam" || code == "full") HandleJamStatus("closed:" + code);
                break;
            }
        }
    }

    private void LeaveJam(bool tellServer)
    {
        JamClient client = jam;
        jam = null;
        jamTimer.Stop();
        jamState = null;
        jamPlayingKey = -1;
        jamResults.Clear();
        if (client != null) ThreadPool.QueueUserWorkItem(delegate { client.Close(); });
        UpdateNext(true);
        if (IsJamMode) UpdateJamPage();
        else if (jamButton != null) UpdateJamPage();
    }

    private void SendJam(string type, Dictionary<string, object> extra)
    {
        if (jam == null) return;
        Dictionary<string, object> message = extra ?? new Dictionary<string, object>();
        message["type"] = type;
        JamClient client = jam;
        ThreadPool.QueueUserWorkItem(delegate { client.Send(message); });
    }

    private bool JamCanControl
    {
        get
        {
            if (jamIsHost || jamState == null) return true;
            Dictionary<string, object> settings = Web.Child(jamState, "settings") as Dictionary<string, object>;
            object allowed;
            return settings == null || !settings.TryGetValue("guestsControl", out allowed) || !(allowed is bool) || (bool)allowed;
        }
    }

    // ── Following the Jam's clock ──

    private List<object> JamQueue { get { return Web.Items(Web.Child(jamState, "queue")).ToList(); } }

    private object JamCurrent
    {
        get
        {
            if (jamState == null) return null;
            List<object> songs = JamQueue;
            int index = (int)Web.Number(jamState, "index", -1);
            return index >= 0 && index < songs.Count ? songs[index] : null;
        }
    }

    private double JamPosition
    {
        get
        {
            double pos = Web.Number(jamState, "pos", 0);
            if (JamPlaying) pos += Math.Max(0, (jam.ServerNow - Web.Number(jamState, "updated", 0)) / 1000);
            return pos;
        }
    }

    private bool JamPlaying
    {
        get
        {
            object playing;
            return jamState != null && jamState.TryGetValue("playing", out playing) && playing is bool && (bool)playing;
        }
    }

    private Track JamTrack(object song)
    {
        return RememberYouTube(YouTubeMusic.Make(Web.Text(song, "videoId"), Web.Text(song, "title"), Web.Text(song, "artist"),
            Web.Text(song, "album"), 0, Web.Number(song, "seconds", 0), Web.Text(song, "cover")));
    }

    private void ApplyJamState()
    {
        if (jam == null || jamState == null) return;
        object song = JamCurrent;
        if (song == null)
        {
            if (jamPlayingKey != -1)
            {
                jamPlayingKey = -1;
                if (engine.IsActive || engine.IsOpening)
                {
                    engine.Stop();
                    HandleStopped();
                }
            }
            return;
        }
        long key = (long)Web.Number(song, "key", -1);
        double target = JamPosition;
        bool playing = JamPlaying;
        Track track = JamTrack(song);
        if (key != jamPlayingKey || currentTrack != track || (!engine.IsActive && !engine.IsOpening && playing))
        {
            jamPlayingKey = key;
            jamSeekQuiet = DateTime.Now.AddSeconds(6);
            jamApplying = true;
            try
            {
                playbackList = new List<Track> { track };
                queue.Clear();
                // Starting takes a moment; begin a little ahead so the song lines up sooner.
                PlayOnline(track, TimeSpan.FromSeconds(Math.Max(0, target + (playing ? 1.2 : 0))), !playing, false);
            }
            finally { jamApplying = false; }
            return;
        }
        if (engine.IsOpening || !engine.IsActive) return;
        if (playing && !engine.IsPlaying)
        {
            engine.Resume();
            playButton.Content = "❚❚";
        }
        else if (!playing && engine.IsPlaying)
        {
            engine.Pause();
            playButton.Content = "▶";
        }
        if (DateTime.Now < jamSeekQuiet) return;
        double drift = engine.Position.TotalSeconds - target;
        if (Math.Abs(drift) > 1.5)
        {
            engine.Seek(TimeSpan.FromSeconds(Math.Max(0, target + (playing ? 0.4 : 0))));
            jamSeekQuiet = DateTime.Now.AddSeconds(4);
        }
    }

    // Player buttons act on the whole Jam while in one. Each returns true when it handled the action.
    private bool JamTogglePlayback()
    {
        if (!InJam) return false;
        if (!JamCanControl) { ShowMessage(TJ("jamNotAllowed")); return true; }
        if (JamCurrent == null) return true;
        Dictionary<string, object> at = new Dictionary<string, object> { { "pos", engine.IsActive ? engine.Position.TotalSeconds : JamPosition } };
        SendJam(JamPlaying ? "pause" : "play", at);
        return true;
    }

    private bool JamSkip(bool forward)
    {
        if (!InJam) return false;
        if (!JamCanControl) { ShowMessage(TJ("jamNotAllowed")); return true; }
        SendJam(forward ? "next" : "prev", null);
        return true;
    }

    private bool JamSeek(double seconds)
    {
        if (!InJam) return false;
        if (!JamCanControl) { ShowMessage(TJ("jamNotAllowed")); return true; }
        SendJam("seek", new Dictionary<string, object> { { "pos", seconds } });
        return true;
    }

    private bool JamEnded()
    {
        if (!InJam) return false;
        object song = JamCurrent;
        if (song != null) SendJam("ended", new Dictionary<string, object> { { "key", (long)Web.Number(song, "key", -1) } });
        return true;
    }

    // Picking a song to play while in a Jam adds it to the Jam instead of leaving the others behind.
    private bool JamIntercept(Track track)
    {
        if (!InJam || jamApplying) return false;
        AddToJam(new List<Track> { track }, true);
        return true;
    }

    // The host's Graxify keeps the music going: when the last song starts, similar songs are added.
    private void JamAutoplay()
    {
        if (!jamIsHost || !autoplay || jamState == null) return;
        object song = JamCurrent;
        List<object> songs = JamQueue;
        int index = (int)Web.Number(jamState, "index", -1);
        if (song == null || index != songs.Count - 1) return;
        long key = (long)Web.Number(song, "key", -1);
        if (jamAutoplayFor == key) return;
        jamAutoplayFor = key;
        Track seed = JamTrack(song);
        HashSet<string> inJam = new HashSet<string>(songs.Select(s => Web.Text(s, "videoId")));
        HashSet<string> titles = new HashSet<string>(songs.Select(s => Simplify(Web.Text(s, "title"))));
        RunInBackground(delegate { return SongRadio(seed); },
            delegate(List<Track> found)
            {
                List<Track> fresh = found.Where(t => !inJam.Contains(YouTubeMusic.IdOf(t)) && !titles.Contains(Simplify(t.Title))).Take(10).ToList();
                if (fresh.Count == 0 || !InJam) return;
                SendJam("add", new Dictionary<string, object> { { "songs", fresh.Select(JamSong).ToList() } });
                ShowMessage(String.Format(TJ("jamAutoplay"), fresh.Count));
            },
            delegate(Exception error) { jamAutoplayFor = -1; });
    }

    private Dictionary<string, object> JamSong(Track track)
    {
        YouTubeSong saved = YouTubeMusic.Save(track);
        return new Dictionary<string, object>
        {
            { "videoId", saved.Id }, { "title", track.Title }, { "artist", track.ArtistMissing ? "" : track.Artist },
            { "album", track.AlbumMissing ? "" : track.Album }, { "seconds", track.DurationSeconds }, { "cover", saved.Cover ?? "" }
        };
    }

    // YouTube songs go in as they are; songs on this PC are looked up on YouTube Music first.
    private void AddToJam(List<Track> tracks, bool next)
    {
        if (!InJam || tracks.Count == 0) return;
        List<Track> ready = tracks.Where(t => t.IsYouTube).ToList();
        List<Track> others = tracks.Where(t => !t.IsYouTube && !t.IsRadio).ToList();
        if (ready.Count > 0)
            SendJam("add", new Dictionary<string, object> { { "songs", ready.Select(JamSong).ToList() }, { "next", next } });
        if (others.Count == 0) return;
        ShowMessage(String.Format(TJ("jamLooking"), others.Count == 1 ? others[0].Title : others.Count.ToString(CultureInfo.CurrentCulture)));
        RunInBackground(delegate
            {
                List<Track> found = new List<Track>();
                foreach (Track track in others.Take(50))
                {
                    Track match = FindOnYouTube(new WantedSong { Title = track.Title, Artist = track.ArtistMissing ? "" : track.Artist, Seconds = track.DurationSeconds });
                    if (match != null) found.Add(match);
                }
                return found;
            },
            delegate(List<Track> found)
            {
                if (found.Count == 0)
                {
                    ShowMessage(String.Format(TJ("jamNotFound"), others[0].Title));
                    return;
                }
                if (InJam) SendJam("add", new Dictionary<string, object> { { "songs", found.Select(RememberYouTube).Select(JamSong).ToList() }, { "next", next } });
            },
            delegate(Exception error) { ShowMessage(DescribeOnlineError(error)); });
    }

    // ── Search to add ──

    private void RefreshJamSearch()
    {
        jamSearchTimer.Stop();
        if (!InJam) return;
        if (searchBox.Text.Trim().Length == 0)
        {
            jamResults.Clear();
            RenderJamResults();
            return;
        }
        jamSearchTimer.Start();
    }

    private void SearchForJam(string query)
    {
        if (query.Length == 0 || !InJam) return;
        int request = ++jamSearchRequest;
        RunInBackground(delegate { return YouTubeMusic.Search(query); },
            delegate(YouTubePage page)
            {
                if (request != jamSearchRequest) return;
                jamResults = page.Tracks.Take(8).ToList();
                RenderJamResults();
            },
            delegate(Exception error) { if (request == jamSearchRequest) ShowMessage(DescribeOnlineError(error)); });
    }

    private void RenderJamResults()
    {
        if (jamResultsStack == null) return;
        jamResultsStack.Children.Clear();
        if (jamResults.Count == 0 || searchBox.Text.Trim().Length == 0) return;
        foreach (Track track in jamResults)
        {
            Track result = track;
            Grid row = JamRow(result.Title, result.Artist + (result.DurationSeconds > 0 ? "  ·  " + FormatTime(result.DurationSeconds) : ""), false);
            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Button next = MakeButton(TJ("jamAddNext"), "Transparent", "#ACA7BF", new Thickness(8, 4, 8, 4));
            next.FontSize = 11;
            next.Click += delegate { AddToJam(new List<Track> { RememberYouTube(result) }, true); };
            Button add = MakeButton(TJ("jamAdd"), "#2A2140", "#D5C6FC", new Thickness(10, 4, 10, 4));
            add.FontSize = 11;
            add.Click += delegate { AddToJam(new List<Track> { RememberYouTube(result) }, false); };
            buttons.Children.Add(next);
            buttons.Children.Add(add);
            Grid.SetColumn(buttons, 1);
            row.Children.Add(buttons);
            jamResultsStack.Children.Add(row);
        }
        jamResultsStack.Children.Add(new Border { Height = 1, Background = MakeBrush("#27213E"), Margin = new Thickness(0, 10, 0, 12) });
    }

    private Grid JamRow(string title, string detail, bool current)
    {
        Grid row = new Grid { Margin = new Thickness(0, 2, 0, 2), Background = MakeBrush(current ? "#241D38" : "Transparent") };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        StackPanel text = new StackPanel { Margin = new Thickness(8, 6, 8, 6) };
        TextBlock name = MakeText(title, 13, current ? "#D5C6FC" : "#E6E4EC", current ? FontWeights.SemiBold : FontWeights.Normal);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        TextBlock more = MakeText(detail, 11, "#868198", null);
        more.TextTrimming = TextTrimming.CharacterEllipsis;
        more.Margin = new Thickness(0, 2, 0, 0);
        text.Children.Add(name);
        text.Children.Add(more);
        row.Children.Add(text);
        return row;
    }

    // ── Showing the Jam ──

    private void RenderJam()
    {
        if (jamState == null || jamQueueStack == null) return;
        RenderJamResults();
        jamQueueStack.Children.Clear();
        jamQueueStack.Children.Add(MakeText(TJ("jamQueue"), 10, "#817D94", FontWeights.Bold));
        List<object> songs = JamQueue;
        int index = (int)Web.Number(jamState, "index", -1);
        if (songs.Count == 0 || index >= songs.Count)
        {
            TextBlock empty = MakeText(TJ("jamEmpty"), 12.5, "#8B879C", null);
            empty.TextWrapping = TextWrapping.Wrap;
            empty.Margin = new Thickness(0, 12, 0, 0);
            jamQueueStack.Children.Add(empty);
        }
        bool control = JamCanControl;
        for (int i = Math.Max(0, index); i < songs.Count; i++)
        {
            object song = songs[i];
            long key = (long)Web.Number(song, "key", -1);
            bool current = i == index;
            string detail = Web.Text(song, "artist") + "  ·  " + (current ? TJ("jamNowPlaying") : String.Format(TJ("jamAddedBy"), Web.Text(song, "byName")));
            Grid row = JamRow(Web.Text(song, "title"), detail, current);
            row.Margin = new Thickness(0, current ? 8 : 2, 0, 2);
            bool mine = Web.Text(song, "by") == jamMember;
            if (control && !current)
            {
                row.Cursor = Cursors.Hand;
                row.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs args)
                {
                    if (args.ClickCount == 1 && FindAncestor<Button>(args.OriginalSource as DependencyObject) == null)
                        SendJam("jump", new Dictionary<string, object> { { "key", key } });
                };
            }
            if ((control || mine) && !current)
            {
                Button remove = MakeButton("✕", "Transparent", "#868198", new Thickness(8, 4, 8, 4));
                remove.ToolTip = TJ("jamRemove");
                remove.VerticalAlignment = VerticalAlignment.Center;
                remove.Click += delegate { SendJam("remove", new Dictionary<string, object> { { "key", key } }); };
                Grid.SetColumn(remove, 1);
                row.Children.Add(remove);
            }
            jamQueueStack.Children.Add(row);
        }

        jamSide.Children.Clear();
        jamSide.Children.Add(MakeText(TJ("jamCode"), 10, "#817D94", FontWeights.Bold));
        TextBlock code = MakeText(jamCode, 30, "#B69AF8", FontWeights.Bold);
        code.Margin = new Thickness(0, 4, 0, 6);
        jamSide.Children.Add(code);
        Button copy = MakeButton(TJ("jamCopyLink"), "#2A2140", "#D5C6FC", new Thickness(12, 6, 12, 6));
        copy.HorizontalAlignment = HorizontalAlignment.Left;
        copy.Click += delegate
        {
            try
            {
                Clipboard.SetText("https://graxify.my.id/jam/?c=" + jamCode);
                ShowMessage(TJ("jamLinkCopied"));
            }
            catch (Exception) { }
        };
        jamSide.Children.Add(copy);

        List<object> members = Web.Items(Web.Child(jamState, "members")).ToList();
        TextBlock heading = MakeText(String.Format(TJ("jamMembers"), members.Count), 10, "#817D94", FontWeights.Bold);
        heading.Margin = new Thickness(0, 20, 0, 6);
        jamSide.Children.Add(heading);
        foreach (object member in members)
        {
            string id = Web.Text(member, "member");
            object hostFlag;
            bool isHost = member is Dictionary<string, object> && ((Dictionary<string, object>)member).TryGetValue("host", out hostFlag) && hostFlag is bool && (bool)hostFlag;
            List<string> tags = new List<string>();
            if (isHost) tags.Add(TJ("jamHostTag"));
            if (id == jamMember) tags.Add(TJ("jamYouTag"));
            Grid row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock name = MakeText("● " + Web.Text(member, "name") + (tags.Count > 0 ? "  (" + String.Join(", ", tags) + ")" : ""), 12.5, isHost ? "#D5C6FC" : "#DDDBE5", null);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(name);
            if (jamIsHost && id != jamMember)
            {
                Button kick = MakeButton("✕", "Transparent", "#868198", new Thickness(6, 2, 6, 2));
                kick.Click += delegate { SendJam("kick", new Dictionary<string, object> { { "member", id } }); };
                Grid.SetColumn(kick, 1);
                row.Children.Add(kick);
            }
            jamSide.Children.Add(row);
        }

        if (jamIsHost)
        {
            Grid toggle = new Grid { Margin = new Thickness(0, 18, 0, 0) };
            toggle.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            toggle.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock label = MakeText(TJ("jamGuestsControl"), 12, "#ACA7BF", null);
            label.TextWrapping = TextWrapping.Wrap;
            label.VerticalAlignment = VerticalAlignment.Center;
            toggle.Children.Add(label);
            bool allowed = JamGuestsControl;
            Button sw = MakeSwitch(allowed, delegate { SendJam("settings", new Dictionary<string, object> { { "guestsControl", !allowed } }); });
            Grid.SetColumn(sw, 1);
            toggle.Children.Add(sw);
            jamSide.Children.Add(toggle);
        }

        Button leave = MakeButton(TJ(jamIsHost ? "jamEnd" : "jamLeave"), "Transparent", "#E8A0A0", new Thickness(0, 6, 0, 6));
        leave.HorizontalContentAlignment = HorizontalAlignment.Left;
        leave.Margin = new Thickness(0, 22, 0, 0);
        leave.Click += delegate
        {
            if (!jamIsHost)
            {
                LeaveJam(true);
                return;
            }
            ShowDialog(TJ("jamEndConfirm"), TJ("jamEndMessage"), null, TJ("jamEnd"), true, delegate(string ignored)
            {
                SendJam("end", null);
                Thread.Sleep(150);
                LeaveJam(true);
            });
        };
        jamSide.Children.Add(leave);
    }

    private bool JamGuestsControl
    {
        get
        {
            Dictionary<string, object> settings = Web.Child(jamState, "settings") as Dictionary<string, object>;
            object allowed;
            return settings == null || !settings.TryGetValue("guestsControl", out allowed) || !(allowed is bool) || (bool)allowed;
        }
    }

    private void ApplyJamLanguage()
    {
        if (jamButton != null) jamButton.Content = TJ("jamNav");
    }
}
