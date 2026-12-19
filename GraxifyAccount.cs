using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

// ───── Graxify account: sign in with a code sent by email, follow people, Blend with mutuals ─────

internal sealed class AccountException : Exception
{
    public readonly string Code;
    public AccountException(string code) : base(code) { Code = code; }
}

internal static class AccountApi
{
    // One call to the Graxify server; a refusal comes back as AccountException with the server's reason.
    public static object Call(string method, string path, object body, string token)
    {
        HttpWebRequest request = Web.Create(JamClient.Server + path, 20000);
        request.Method = method;
        request.Accept = "application/json";
        if (!String.IsNullOrEmpty(token)) request.Headers["Authorization"] = "Bearer " + token;
        if (body != null)
        {
            byte[] data = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(body));
            request.ContentType = "application/json";
            request.ContentLength = data.Length;
            using (Stream stream = request.GetRequestStream()) stream.Write(data, 0, data.Length);
        }
        else if (method != "GET") request.ContentLength = 0;
        try
        {
            using (WebResponse response = request.GetResponse())
            using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                return Web.ParseJson(reader.ReadToEnd());
        }
        catch (WebException ex)
        {
            HttpWebResponse response = ex.Response as HttpWebResponse;
            if (response == null) throw;
            string code;
            using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
            {
                try { code = Web.Text(Web.ParseJson(reader.ReadToEnd()), "error"); }
                catch (Exception) { code = ""; }
            }
            throw new AccountException(String.IsNullOrEmpty(code) ? "server" : code);
        }
    }

    // The session token is kept encrypted for this Windows user only.
    public static string Protect(string token)
    {
        if (String.IsNullOrEmpty(token)) return null;
        return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(token), null, DataProtectionScope.CurrentUser));
    }

    public static string Unprotect(string saved)
    {
        if (String.IsNullOrEmpty(saved)) return null;
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(saved), null, DataProtectionScope.CurrentUser)); }
        catch (Exception) { return null; }
    }
}

internal static class AccountTexts
{
    private static readonly Dictionary<string, string> English = new Dictionary<string, string>
    {
        { "accNav", "♡    Friends" }, { "accPage", "Friends" }, { "accEyebrow", "ACCOUNT" },
        { "accCredit", "Follow friends; when you follow each other you can make a Blend." },
        { "accIntro", "Sign in with your email to follow friends and make Blends: one playlist from both your tastes. No password: we send a 6-digit code to your email." },
        { "accEmail", "Email" }, { "accSendCode", "Send code" }, { "accCode", "Code from the email" }, { "accSignIn", "Sign in" },
        { "accSending", "Sending the code…" }, { "accCodeSent", "Code sent to {0}. Check your inbox (and spam). It works for 10 minutes." },
        { "accChecking", "Checking…" }, { "accOtherEmail", "Use another email" }, { "accResend", "Send again" },
        { "accSignedIn", "Signed in as @{0}" }, { "accWelcome", "Welcome! Your account @{0} is ready. You can change your name and @handle on the right." },
        { "accSearchHint", "Search people by @handle or name" }, { "accFollowing", "FOLLOWING ({0})" }, { "accFollowers", "FOLLOWERS ({0})" },
        { "accResults", "PEOPLE" }, { "accNobody", "Nobody found." }, { "accNoneYet", "No one yet. Search a friend's @handle above." },
        { "accFollow", "Follow" }, { "accUnfollow", "Unfollow" }, { "accFollowBack", "Follow back" }, { "accMutual", "mutual" },
        { "accBlend", "Blend" }, { "accBlendMaking", "Making a Blend with {0}…" }, { "accBlendName", "Blend · {0} + {1}" },
        { "accBlendDone", "Blend with {0} · {1}% taste match" }, { "accBlendEmpty", "Not enough songs yet: you or {0} still need to share taste (play songs or import listening history)." },
        { "accProfile", "YOUR PROFILE" }, { "accName", "Name" }, { "accHandle", "@handle" }, { "accSave", "Save" }, { "accSaved", "Profile saved" },
        { "accOnlyYou", "Only you can see your email." }, { "accTaste", "YOUR TASTE" },
        { "accTasteInfo", "Your most played songs, favorites and recently played are shared with mutuals for Blends. Import your listening history to make it better." },
        { "accTasteShare", "Share taste now" }, { "accTasteShared", "Taste shared · {0} songs" },
        { "accSignOut", "Sign out" }, { "accDelete", "Delete account" }, { "accDeleteTitle", "Delete your Graxify account?" },
        { "accDeleteMessage", "Your profile, follows and shared taste are deleted for good. Songs and playlists on this PC stay." },
        { "accDeleted", "Account deleted" },
        { "err-bad-email", "That email doesn't look right." }, { "err-wait", "Wait a minute before asking for another code." },
        { "err-too-many", "Too many tries. Wait a while and ask for a new code." }, { "err-wrong-code", "That code is not right." },
        { "err-expired", "That code has expired. Ask for a new one." }, { "err-bad-code", "Type the 6-digit code from the email." },
        { "err-email-unavailable", "Sign-in emails can't be sent yet. Try again later." }, { "err-email-failed", "The email could not be sent. Try again." },
        { "err-handle-taken", "That @handle is taken." }, { "err-bad-handle", "An @handle is 3–20 letters, numbers, _ or ." },
        { "err-bad-name", "Type a name." }, { "err-not-mutual", "A Blend needs you to follow each other." }, { "err-no-user", "There is no one with that @handle." },
        { "err-signed-out", "You were signed out. Sign in again." }, { "err-offline", "The Graxify server could not be reached. Check your connection." },
        { "err-server", "Something went wrong on the server. Try again." }
    };

    private static readonly Dictionary<string, string> Indonesian = new Dictionary<string, string>
    {
        { "accNav", "♡    Teman" }, { "accPage", "Teman" }, { "accEyebrow", "AKUN" },
        { "accCredit", "Ikuti teman; kalau saling mengikuti, kalian bisa membuat Blend." },
        { "accIntro", "Masuk dengan email untuk mengikuti teman dan membuat Blend: satu playlist dari selera kalian berdua. Tanpa kata sandi: kami kirim kode 6 angka ke emailmu." },
        { "accEmail", "Email" }, { "accSendCode", "Kirim kode" }, { "accCode", "Kode dari email" }, { "accSignIn", "Masuk" },
        { "accSending", "Mengirim kode…" }, { "accCodeSent", "Kode dikirim ke {0}. Cek kotak masuk (dan spam). Berlaku 10 menit." },
        { "accChecking", "Memeriksa…" }, { "accOtherEmail", "Pakai email lain" }, { "accResend", "Kirim ulang" },
        { "accSignedIn", "Masuk sebagai @{0}" }, { "accWelcome", "Selamat datang! Akun @{0} sudah siap. Nama dan @handle bisa diganti di kanan." },
        { "accSearchHint", "Cari orang lewat @handle atau nama" }, { "accFollowing", "MENGIKUTI ({0})" }, { "accFollowers", "PENGIKUT ({0})" },
        { "accResults", "ORANG" }, { "accNobody", "Tidak ada yang ditemukan." }, { "accNoneYet", "Belum ada. Cari @handle temanmu di atas." },
        { "accFollow", "Ikuti" }, { "accUnfollow", "Berhenti ikuti" }, { "accFollowBack", "Ikuti balik" }, { "accMutual", "mutual" },
        { "accBlend", "Blend" }, { "accBlendMaking", "Membuat Blend dengan {0}…" }, { "accBlendName", "Blend · {0} + {1}" },
        { "accBlendDone", "Blend dengan {0} · selera {1}% cocok" }, { "accBlendEmpty", "Lagunya belum cukup: kamu atau {0} perlu membagikan selera dulu (putar lagu atau impor riwayat dengar)." },
        { "accProfile", "PROFILMU" }, { "accName", "Nama" }, { "accHandle", "@handle" }, { "accSave", "Simpan" }, { "accSaved", "Profil disimpan" },
        { "accOnlyYou", "Hanya kamu yang bisa melihat emailmu." }, { "accTaste", "SELERAMU" },
        { "accTasteInfo", "Lagu yang paling sering diputar, favorit dan yang baru diputar dibagikan ke mutual untuk Blend. Impor riwayat dengar supaya lebih akurat." },
        { "accTasteShare", "Bagikan selera sekarang" }, { "accTasteShared", "Selera dibagikan · {0} lagu" },
        { "accSignOut", "Keluar" }, { "accDelete", "Hapus akun" }, { "accDeleteTitle", "Hapus akun Graxify?" },
        { "accDeleteMessage", "Profil, daftar ikuti dan selera yang dibagikan dihapus permanen. Lagu dan playlist di PC ini tetap ada." },
        { "accDeleted", "Akun dihapus" },
        { "err-bad-email", "Email itu sepertinya salah." }, { "err-wait", "Tunggu satu menit sebelum minta kode lagi." },
        { "err-too-many", "Terlalu banyak percobaan. Tunggu sebentar lalu minta kode baru." }, { "err-wrong-code", "Kodenya salah." },
        { "err-expired", "Kodenya sudah kedaluwarsa. Minta kode baru." }, { "err-bad-code", "Ketik 6 angka kode dari email." },
        { "err-email-unavailable", "Email masuk belum bisa dikirim. Coba lagi nanti." }, { "err-email-failed", "Email gagal dikirim. Coba lagi." },
        { "err-handle-taken", "@handle itu sudah dipakai." }, { "err-bad-handle", "@handle berisi 3–20 huruf, angka, _ atau ." },
        { "err-bad-name", "Isi nama." }, { "err-not-mutual", "Blend butuh kalian saling mengikuti." }, { "err-no-user", "Tidak ada orang dengan @handle itu." },
        { "err-signed-out", "Kamu sudah keluar. Masuk lagi." }, { "err-offline", "Server Graxify tidak bisa dihubungi. Cek koneksimu." },
        { "err-server", "Ada masalah di server. Coba lagi." }
    };

    public static string Get(string language, string key)
    {
        string value;
        return (language == "en" ? English : Indonesian).TryGetValue(key, out value) ? value : key;
    }
}

internal sealed partial class PlayerWindow
{
    private string accountToken;
    private string accountHandle = "";
    private string accountName = "";
    private string accountEmail = "";
    private string accountPendingEmail;     // a code was sent to this address
    private DateTime accountTasteShared = DateTime.MinValue;
    private Button accountButton;
    private Grid accountPanel;
    private StackPanel accountLeft, accountSide;
    private Border accountSideBox;
    private ColumnDefinition accountSideColumn, accountGapColumn;
    private TextBlock accountStatus;
    private string accountQuery = "";
    private int accountSearchRequest;
    private object accountFriends;           // {following, followers}
    private List<object> accountResults;
    private readonly System.Windows.Threading.DispatcherTimer accountSearchTimer =
        new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };

    private bool SignedIn { get { return !String.IsNullOrEmpty(accountToken); } }
    private bool IsAccountMode { get { return libraryMode == "Account"; } }

    private string TA(string key)
    {
        return AccountTexts.Get(language, key);
    }

    private string AccountError(Exception error)
    {
        AccountException refused = error as AccountException;
        if (refused != null) return TA("err-" + refused.Code) == "err-" + refused.Code ? TA("err-server") : TA("err-" + refused.Code);
        return error is WebException || error is IOException ? TA("err-offline") : error.Message;
    }

    private void LoadAccountState(PlayerState state)
    {
        accountToken = AccountApi.Unprotect(state.AccountToken);
        accountHandle = state.AccountHandle ?? "";
        accountName = state.AccountName ?? "";
        accountEmail = state.AccountEmail ?? "";
        accountSearchTimer.Tick += delegate
        {
            accountSearchTimer.Stop();
            SearchPeople(accountQuery);
        };
        backupTimer.Tick += delegate { BackupLibrary(false); };
        // Taste is shared at most once a day, quietly, so Blends follow what you listen to; the library backup
        // catches up with changes made while signed out of the server.
        if (SignedIn) Dispatcher.BeginInvoke(new Action(delegate { ShareTaste(false); BackupLibrary(false); }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private void SaveAccountState(PlayerState state)
    {
        state.AccountToken = AccountApi.Protect(accountToken);
        state.AccountHandle = accountHandle;
        state.AccountName = accountName;
        state.AccountEmail = accountEmail;
        BackupSoon();
    }

    private Button MakeAccountButton()
    {
        accountButton = MakeButton("", "Transparent", "#DDE1E3", new Thickness(12, 9, 12, 9));
        accountButton.HorizontalContentAlignment = HorizontalAlignment.Left;
        accountButton.Click += delegate { SetLibraryMode("Account"); };
        return accountButton;
    }

    private void BuildAccountPanel(Grid main)
    {
        accountPanel = new Grid { Visibility = Visibility.Collapsed };
        Grid.SetRow(accountPanel, 1);
        main.Children.Add(accountPanel);
        accountGapColumn = new ColumnDefinition { Width = new GridLength(14) };
        accountSideColumn = new ColumnDefinition { Width = new GridLength(270) };
        accountPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        accountPanel.ColumnDefinitions.Add(accountGapColumn);
        accountPanel.ColumnDefinitions.Add(accountSideColumn);
        ScrollViewer leftScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Border leftBox = new Border { Background = PanelBrush, CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 12, 12, 12), Child = leftScroll };
        accountPanel.Children.Add(leftBox);
        accountLeft = new StackPanel();
        leftScroll.Content = accountLeft;
        ScrollViewer sideScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        accountSideBox = new Border { Background = PanelBrush, CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 12, 12, 12), Child = sideScroll };
        Grid.SetColumn(accountSideBox, 2);
        accountPanel.Children.Add(accountSideBox);
        accountSide = new StackPanel();
        sideScroll.Content = accountSide;
        accountStatus = MakeText("", 12, "#AEB4B8", null);
        accountStatus.TextWrapping = TextWrapping.Wrap;
    }

    private void UpdateAccountPage()
    {
        if (accountButton == null) return;
        bool active = IsAccountMode;
        accountButton.Content = TA("accNav");
        accountButton.Background = MakeBrush(active ? "#2A3025" : "Transparent");
        accountButton.Foreground = MakeBrush(active ? "#C8F393" : "#DDE1E3");
        accountPanel.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        if (!active) return;
        libraryContent.Visibility = Visibility.Collapsed;
        pageTitle.Text = TA("accPage");
        eyebrow.Text = TA("accEyebrow");
        librarySummary.Text = SignedIn ? String.Format(TA("accSignedIn"), accountHandle) : TA("accCredit");
        viewSwitch.Visibility = Visibility.Collapsed;
        searchHint.Text = SignedIn ? TA("accSearchHint") : T("searchHint");
        searchBox.ToolTip = null;
        RenderAccount();
        if (SignedIn && accountFriends == null) LoadFriends();
        if (SignedIn && accountMe == null) LoadMe();
    }

    // The search box at the top finds people on this page.
    private void RefreshAccountSearch()
    {
        string query = searchBox.Text.Trim();
        if (query == accountQuery) return;
        accountQuery = query;
        accountSearchTimer.Stop();
        if (query.TrimStart('@').Length < 2)
        {
            accountResults = null;
            RenderAccount();
            return;
        }
        accountSearchTimer.Start();
    }

    private void SetAccountStatus(string text, bool problem)
    {
        accountStatus.Text = text ?? "";
        accountStatus.Foreground = MakeBrush(problem ? "#E8A0A0" : "#AEB4B8");
    }

    private void RenderAccount()
    {
        accountLeft.Children.Clear();
        accountSide.Children.Clear();
        if (accountStatus.Parent != null) ((Panel)accountStatus.Parent).Children.Remove(accountStatus);
        // Signed out there is no profile yet: the sign-in box gets the whole width.
        accountSideBox.Visibility = SignedIn ? Visibility.Visible : Visibility.Collapsed;
        accountSideColumn.Width = new GridLength(SignedIn ? 270 : 0);
        accountGapColumn.Width = new GridLength(SignedIn ? 14 : 0);
        if (!SignedIn) RenderSignIn();
        else
        {
            if (!RenderAccountView()) RenderPeople();
            RenderProfile();
        }
    }

    // ── Signing in ──

    private void RenderSignIn()
    {
        StackPanel box = new StackPanel { MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
        accountLeft.Children.Add(box);
        TextBlock intro = MakeText(TA("accIntro"), 13, "#AEB4B8", null);
        intro.TextWrapping = TextWrapping.Wrap;
        intro.Margin = new Thickness(0, 0, 0, 18);
        box.Children.Add(intro);
        box.Children.Add(MakeText(TA("accEmail"), 10.5, "#818A90", FontWeights.Bold));
        TextBox email = JamTextBox(accountPendingEmail ?? accountEmail, 254, 14);
        email.Margin = new Thickness(0, 6, 0, 12);
        email.IsEnabled = accountPendingEmail == null;
        box.Children.Add(email);
        if (accountPendingEmail == null)
        {
            Button send = MakeButton(TA("accSendCode"), "#B7F36B", "#17200F", new Thickness(18, 10, 18, 10));
            send.FontWeight = FontWeights.Bold;
            send.HorizontalAlignment = HorizontalAlignment.Left;
            send.Click += delegate { SendSignInCode(email.Text.Trim()); };
            email.KeyDown += delegate(object sender, KeyEventArgs args) { if (args.Key == Key.Enter) { SendSignInCode(email.Text.Trim()); args.Handled = true; } };
            box.Children.Add(send);
        }
        else
        {
            box.Children.Add(MakeText(TA("accCode"), 10.5, "#818A90", FontWeights.Bold));
            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            TextBox code = JamTextBox("", 6, 20);
            code.Width = 150;
            code.KeyDown += delegate(object sender, KeyEventArgs args) { if (args.Key == Key.Enter) { VerifySignInCode(code.Text); args.Handled = true; } };
            row.Children.Add(code);
            Button signIn = MakeButton(TA("accSignIn"), "#B7F36B", "#17200F", new Thickness(18, 8, 18, 8));
            signIn.FontWeight = FontWeights.Bold;
            signIn.Margin = new Thickness(8, 0, 0, 0);
            signIn.Click += delegate { VerifySignInCode(code.Text); };
            row.Children.Add(signIn);
            box.Children.Add(row);
            StackPanel links = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            Button resend = MakeButton(TA("accResend"), "#2A3025", "#C8F393", new Thickness(12, 6, 12, 6));
            resend.Click += delegate { SendSignInCode(accountPendingEmail); };
            links.Children.Add(resend);
            Button other = MakeButton(TA("accOtherEmail"), "Transparent", "#AEB4B8", new Thickness(12, 6, 12, 6));
            other.Margin = new Thickness(8, 0, 0, 0);
            other.Click += delegate
            {
                accountPendingEmail = null;
                SetAccountStatus("", false);
                RenderAccount();
            };
            links.Children.Add(other);
            box.Children.Add(links);
            Dispatcher.BeginInvoke(new Action(delegate { code.Focus(); }), System.Windows.Threading.DispatcherPriority.Input);
        }
        accountStatus.Margin = new Thickness(0, 14, 0, 0);
        box.Children.Add(accountStatus);
    }

    internal void SendSignInCode(string email)
    {
        if (String.IsNullOrEmpty(email)) return;
        SetAccountStatus(TA("accSending"), false);
        string lang = language;
        RunInBackground(delegate { return AccountApi.Call("POST", "/auth/start", new Dictionary<string, object> { { "email", email }, { "language", lang } }, null); },
            delegate(object reply)
            {
                accountPendingEmail = email.ToLowerInvariant();
                RenderAccount();
                SetAccountStatus(String.Format(TA("accCodeSent"), accountPendingEmail), false);
            },
            delegate(Exception error) { SetAccountStatus(AccountError(error), true); });
    }

    internal void VerifySignInCode(string code)
    {
        string email = accountPendingEmail;
        if (email == null) return;
        SetAccountStatus(TA("accChecking"), false);
        RunInBackground(delegate { return AccountApi.Call("POST", "/auth/verify", new Dictionary<string, object> { { "email", email }, { "code", code ?? "" } }, null); },
            delegate(object reply)
            {
                accountToken = Web.Text(reply, "token");
                accountHandle = Web.Text(reply, "handle");
                accountName = Web.Text(reply, "name");
                accountEmail = email;
                accountPendingEmail = null;
                accountFriends = null;
                accountMe = null;
                accountView = null;
                lastBackup = null;
                SetAccountStatus("", false);
                SaveState();
                UpdateAccountPage();
                ShowMessage(String.Format(TA(Web.Text(reply, "created") == "True" ? "accWelcome" : "accSignedIn"), accountHandle));
                ShareTaste(true);
                RestoreBackup();
            },
            delegate(Exception error) { SetAccountStatus(AccountError(error), true); });
    }

    private void SignOut(bool tellServer)
    {
        string token = accountToken;
        if (tellServer && token != null)
            RunInBackground(delegate { return AccountApi.Call("POST", "/auth/logout", null, token); }, delegate(object ignored) { }, delegate(Exception ignored) { });
        backupTimer.Stop();
        accountToken = null;
        accountFriends = null;
        accountResults = null;
        accountMe = null;
        accountView = null;
        lastBackup = null;
        accountTasteShared = DateTime.MinValue;
        SaveState();
        UpdateAccountPage();
    }

    // Every signed-in call: a lost session signs out here too.
    private void AccountCall(string method, string path, object body, Action<object> done, Action<Exception> failed)
    {
        string token = accountToken;
        RunInBackground(delegate { return AccountApi.Call(method, path, body, token); }, done, delegate(Exception error)
        {
            AccountException refused = error as AccountException;
            if (refused != null && refused.Code == "signed-out" && token == accountToken) SignOut(false);
            if (failed != null) failed(error);
            else ShowMessage(AccountError(error));
        });
    }

    // ── People ──

    private void LoadFriends()
    {
        AccountCall("GET", "/friends", null, delegate(object reply)
        {
            accountFriends = reply;
            if (IsAccountMode) RenderAccount();
        }, delegate(Exception error) { if (IsAccountMode) SetAccountStatus(AccountError(error), true); });
    }

    private void SearchPeople(string query)
    {
        int request = ++accountSearchRequest;
        AccountCall("GET", "/users?q=" + Uri.EscapeDataString(query), null, delegate(object reply)
        {
            if (request != accountSearchRequest) return;
            accountResults = Web.Items(Web.Child(reply, "users")).ToList();
            if (IsAccountMode) RenderAccount();
        }, null);
    }

    private void RenderPeople()
    {
        accountStatus.Margin = new Thickness(0, 0, 0, 10);
        accountLeft.Children.Add(accountStatus);
        if (accountResults != null)
        {
            accountLeft.Children.Add(Heading(TA("accResults")));
            if (accountResults.Count == 0) accountLeft.Children.Add(Faint(TA("accNobody")));
            foreach (object user in accountResults) accountLeft.Children.Add(PersonRow(user, null));
        }
        List<object> following = Web.Items(Web.Child(accountFriends, "following")).ToList();
        List<object> followers = Web.Items(Web.Child(accountFriends, "followers")).ToList();
        accountLeft.Children.Add(Heading(String.Format(TA("accFollowing"), following.Count)));
        if (following.Count == 0) accountLeft.Children.Add(Faint(TA("accNoneYet")));
        foreach (object user in following) accountLeft.Children.Add(PersonRow(user, true));
        accountLeft.Children.Add(Heading(String.Format(TA("accFollowers"), followers.Count)));
        foreach (object user in followers) accountLeft.Children.Add(PersonRow(user, false));
    }

    private TextBlock Heading(string text)
    {
        TextBlock heading = MakeText(text, 10.5, "#818A90", FontWeights.Bold);
        heading.Margin = new Thickness(0, 14, 0, 6);
        return heading;
    }

    private TextBlock Faint(string text)
    {
        TextBlock faint = MakeText(text, 12, "#727B80", null);
        faint.TextWrapping = TextWrapping.Wrap;
        faint.Margin = new Thickness(0, 2, 0, 6);
        return faint;
    }

    // following: true in "following", false in "followers", null for search results (asked from the server when clicked).
    private Grid PersonRow(object user, bool? following)
    {
        return PersonRow(user, following, false);
    }

    // Clicking the picture or the name opens the person's profile.
    private Grid PersonRow(object user, bool? following, bool self)
    {
        string handle = Web.Text(user, "handle");
        bool mutual = Web.Text(user, "mutual") == "True";
        Grid row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Button open = MakeButton("", "Transparent", "#E8EAEC", new Thickness(0));
        open.HorizontalAlignment = HorizontalAlignment.Left;
        open.HorizontalContentAlignment = HorizontalAlignment.Left;
        open.Click += delegate { OpenProfile(handle); };
        StackPanel person = new StackPanel { Orientation = Orientation.Horizontal };
        person.Children.Add(Avatar(handle, Web.Text(user, "name"), Web.Child(user, "photo"), 38));
        open.Content = person;
        row.Children.Add(open);
        StackPanel names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        person.Children.Add(names);
        StackPanel top = new StackPanel { Orientation = Orientation.Horizontal };
        top.Children.Add(MakeText(Web.Text(user, "name"), 13.5, "#E8EAEC", FontWeights.SemiBold));
        if (mutual)
        {
            Border tag = new Border { Background = MakeBrush("#2A3025"), CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(8, 0, 0, 0) };
            tag.Child = MakeText(TA("accMutual"), 10.5, "#C8F393", FontWeights.Bold);
            top.Children.Add(tag);
        }
        names.Children.Add(top);
        names.Children.Add(MakeText("@" + handle + (self ? " · " + TP("prYou") : ""), 11.5, "#818A90", null));
        StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(buttons, 1);
        row.Children.Add(buttons);
        if (mutual)
        {
            Button blend = MakeButton(TA("accBlend"), "#B7F36B", "#17200F", new Thickness(14, 6, 14, 6));
            blend.FontWeight = FontWeights.Bold;
            blend.Margin = new Thickness(0, 0, 8, 0);
            blend.Click += delegate { MakeBlend(handle); };
            buttons.Children.Add(blend);
        }
        bool isFollowing = following == true || (following == false && mutual);
        if (self) { }
        else if (following == null)
        {
            Button follow = MakeButton(TA("accFollow"), "#2A3025", "#C8F393", new Thickness(14, 6, 14, 6));
            follow.Click += delegate { Follow(handle, true); };
            buttons.Children.Add(follow);
        }
        else if (isFollowing)
        {
            Button unfollow = MakeButton(TA("accUnfollow"), "Transparent", "#AEB4B8", new Thickness(12, 6, 12, 6));
            unfollow.Click += delegate { Follow(handle, false); };
            buttons.Children.Add(unfollow);
        }
        else
        {
            Button back = MakeButton(TA("accFollowBack"), "#2A3025", "#C8F393", new Thickness(14, 6, 14, 6));
            back.Click += delegate { Follow(handle, true); };
            buttons.Children.Add(back);
        }
        return row;
    }

    internal void Follow(string handle, bool follow)
    {
        AccountCall(follow ? "POST" : "DELETE", "/follow/" + Uri.EscapeDataString(handle), null, delegate(object reply)
        {
            accountResults = null;
            if (searchBox.Text.Length > 0 && IsAccountMode) searchBox.Text = "";
            LoadFriends();
        }, null);
    }

    // ── Profile ──

    private void RenderProfile()
    {
        accountSide.Children.Add(Heading(TA("accProfile")));
        RenderMyProfileTop();
        accountSide.Children.Add(MakeText(TA("accName"), 10.5, "#818A90", null));
        TextBox name = JamTextBox(accountName, 40, 13.5);
        name.Margin = new Thickness(0, 4, 0, 8);
        accountSide.Children.Add(name);
        accountSide.Children.Add(MakeText(TA("accHandle"), 10.5, "#818A90", null));
        TextBox handle = JamTextBox(accountHandle, 20, 13.5);
        handle.Margin = new Thickness(0, 4, 0, 8);
        accountSide.Children.Add(handle);
        Button save = MakeButton(TA("accSave"), "#2A3025", "#C8F393", new Thickness(14, 6, 14, 6));
        save.HorizontalAlignment = HorizontalAlignment.Left;
        save.Click += delegate { SaveProfile(name.Text.Trim(), handle.Text.Trim()); };
        accountSide.Children.Add(save);
        TextBlock email = MakeText(accountEmail, 12, "#AEB4B8", null);
        email.Margin = new Thickness(0, 12, 0, 0);
        accountSide.Children.Add(email);
        accountSide.Children.Add(Faint(TA("accOnlyYou")));

        RenderMyProfileLibrary();
        accountSide.Children.Add(Heading(TA("accTaste")));
        accountSide.Children.Add(Faint(TA("accTasteInfo")));
        Button share = MakeButton(TA("accTasteShare"), "#2A3025", "#C8F393", new Thickness(14, 6, 14, 6));
        share.HorizontalAlignment = HorizontalAlignment.Left;
        share.Click += delegate { ShareTaste(true); };
        accountSide.Children.Add(share);

        StackPanel end = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 22, 0, 0) };
        Button signOut = MakeButton(TA("accSignOut"), "#2A3025", "#DDE1E3", new Thickness(14, 6, 14, 6));
        signOut.Click += delegate { SignOut(true); };
        end.Children.Add(signOut);
        Button delete = MakeButton(TA("accDelete"), "Transparent", "#E8A0A0", new Thickness(12, 6, 12, 6));
        delete.Margin = new Thickness(8, 0, 0, 0);
        delete.Click += delegate
        {
            ShowDialog(TA("accDeleteTitle"), TA("accDeleteMessage"), null, TA("accDelete"), true, delegate(string ignored)
            {
                AccountCall("DELETE", "/me", null, delegate(object reply)
                {
                    SignOut(false);
                    accountEmail = "";
                    SaveState();
                    ShowMessage(TA("accDeleted"));
                }, null);
            });
        };
        end.Children.Add(delete);
        accountSide.Children.Add(end);
    }

    private void SaveProfile(string name, string handle)
    {
        AccountCall("PATCH", "/me", new Dictionary<string, object> { { "name", name }, { "handle", handle.TrimStart('@') } }, delegate(object reply)
        {
            accountName = Web.Text(reply, "name");
            accountHandle = Web.Text(reply, "handle");
            SaveState();
            UpdateAccountPage();
            ShowMessage(TA("accSaved"));
        }, null);
    }

    // ── Taste and Blend ──

    // Most played (from imported history) first, then favorites, then recently played; the order stands in for play counts.
    internal List<Dictionary<string, object>> TasteSongs()
    {
        List<Track> tracks = new List<Track>();
        string[] mostPlayed = { "Most played", "Paling sering diputar" };
        PlaylistData top = playlists.FirstOrDefault(p => mostPlayed.Contains(p.Name));
        if (top != null) tracks.AddRange(ResolvePlaylist(top));
        foreach (string path in favorites)
        {
            Track track;
            if (trackByPath.TryGetValue(path, out track)) tracks.Add(track);
        }
        tracks.AddRange(recentYouTube);
        List<Dictionary<string, object>> songs = new List<Dictionary<string, object>>();
        HashSet<string> seen = new HashSet<string>();
        foreach (Track track in tracks)
        {
            string artist = track.ArtistMissing ? "" : track.Artist;
            if (String.IsNullOrWhiteSpace(track.Title) || !seen.Add(Simplify(artist) + "|" + Simplify(track.Title))) continue;
            Dictionary<string, object> song = new Dictionary<string, object> { { "title", track.Title }, { "artist", artist }, { "plays", Math.Max(1, 200 - songs.Count) } };
            if (track.IsYouTube) song["videoId"] = YouTubeMusic.IdOf(track);
            songs.Add(song);
            if (songs.Count >= 200) break;
        }
        return songs;
    }

    internal void ShareTaste(bool now)
    {
        if (!SignedIn || (!now && DateTime.UtcNow - accountTasteShared < TimeSpan.FromHours(20))) return;
        List<Dictionary<string, object>> songs = TasteSongs();
        if (songs.Count == 0 && !now) return;
        accountTasteShared = DateTime.UtcNow;
        AccountCall("PUT", "/me/taste", new Dictionary<string, object> { { "songs", songs } }, delegate(object reply)
        {
            if (now) ShowMessage(String.Format(TA("accTasteShared"), Web.Int(reply, "songs")));
        }, delegate(Exception error) { if (now) ShowMessage(AccountError(error)); });
    }

    internal void MakeBlend(string handle)
    {
        if (importingPlaylist)
        {
            ShowMessage(T("importBusy"));
            return;
        }
        ShowMessage(String.Format(TA("accBlendMaking"), "@" + handle));
        // Your newest taste first, so the Blend has what you played today.
        string token = accountToken;
        List<Dictionary<string, object>> mine = TasteSongs();
        RunInBackground(delegate
        {
            if (mine.Count > 0) AccountApi.Call("PUT", "/me/taste", new Dictionary<string, object> { { "songs", mine } }, token);
            return AccountApi.Call("GET", "/blend/" + Uri.EscapeDataString(handle), null, token);
        }, delegate(object reply)
        {
            accountTasteShared = DateTime.UtcNow;
            string them = Web.Text(Web.Child(reply, "with"), "name");
            int score = Web.Int(reply, "score");
            WantedList list = new WantedList { Name = String.Format(TA("accBlendName"), accountName, them) };
            foreach (object song in Web.Items(Web.Child(reply, "songs")))
            {
                string id = Web.Text(song, "videoId");
                string title = Web.Text(song, "title"), artist = Web.Text(song, "artist");
                Track found = id.Length == 11 ? YouTubeMusic.Make(id, title, artist, "", 0, 0, "https://i.ytimg.com/vi/" + id + "/hqdefault.jpg") : null;
                list.Songs.Add(new WantedSong { Title = title, Artist = artist, Found = found });
            }
            if (list.Songs.Count == 0)
            {
                ShowMessage(String.Format(TA("accBlendEmpty"), them));
                return;
            }
            importingPlaylist = true;
            MatchAndCreate(list, delegate(string name, Track[] results, Exception blocked)
            {
                importingPlaylist = false;
                List<string> paths = results.Where(r => r != null).Select(r => (r.IsYouTube ? RememberYouTube(r) : r).Path).Distinct().ToList();
                if (paths.Count == 0)
                {
                    ShowMessage(blocked != null ? DescribeOnlineError(blocked) : T("importNothing"));
                    return;
                }
                PlaylistData playlist = playlists.FirstOrDefault(p => p.Name == name) ?? CreatePlaylist(name);
                playlist.Paths.Clear();
                playlist.Paths.AddRange(paths);
                SaveState();
                RebuildPlaylistButtons();
                OpenPlaylist(playlist);
                ShowMessage(String.Format(TA("accBlendDone"), them, score));
            });
        }, delegate(Exception error)
        {
            AccountException refused = error as AccountException;
            if (refused != null && refused.Code == "signed-out") SignOut(false);
            ShowMessage(AccountError(error));
        });
    }
}
