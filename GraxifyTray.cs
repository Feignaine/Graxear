// Graxify for Windows: closing the window keeps the music playing from the notification area (tray).
// While hidden, the window's memory is handed back to Windows; one click on the tray icon brings it back.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

internal static class TrayTexts
{
    private static readonly Dictionary<string, string> English = new Dictionary<string, string>
    {
        { "trayOpen", "Open Graxify" }, { "trayPlay", "Play" }, { "trayPause", "Pause" }, { "trayNext", "Next" },
        { "trayPrevious", "Previous" }, { "trayQuit", "Quit Graxify" },
        { "trayHintTitle", "Graxify is still playing" },
        { "trayHintText", "It keeps running here. Click the icon to open it; right-click to quit." },
        { "settingsCloseToTray", "Close to the notification area" },
        { "closeToTrayTip", "The close button hides Graxify next to the clock and the music keeps playing. Quit from the icon's menu." }
    };

    private static readonly Dictionary<string, string> Indonesian = new Dictionary<string, string>
    {
        { "trayOpen", "Buka Graxify" }, { "trayPlay", "Putar" }, { "trayPause", "Jeda" }, { "trayNext", "Berikutnya" },
        { "trayPrevious", "Sebelumnya" }, { "trayQuit", "Keluar dari Graxify" },
        { "trayHintTitle", "Graxify masih memutar musik" },
        { "trayHintText", "Graxify tetap berjalan di sini. Klik ikonnya untuk membuka; klik kanan untuk keluar." },
        { "settingsCloseToTray", "Tutup ke area notifikasi (tray)" },
        { "closeToTrayTip", "Tombol close menyembunyikan Graxify di dekat jam dan musik tetap diputar. Keluar lewat menu ikonnya." }
    };

    public static string Get(string language, string key)
    {
        string value;
        return (language == "en" ? English : Indonesian).TryGetValue(key, out value) ? value : key;
    }
}

/// <summary>Only one Graxify at a time: starting it again brings the running one back (also from the tray).</summary>
internal static class SingleInstance
{
    private static Mutex mutex;
    private static EventWaitHandle showSignal;

    private static string Name(string what)
    {
        return "Graxify-" + what + "-" + Environment.UserName;
    }

    /// <summary>True for the first Graxify. Otherwise the running one is asked to show itself.</summary>
    public static bool Claim()
    {
        bool created;
        try
        {
            mutex = new Mutex(true, Name("instance"), out created);
        }
        catch (Exception)
        {
            return true;
        }
        if (created) return true;
        try
        {
            EventWaitHandle.OpenExisting(Name("show")).Set();
        }
        catch (Exception)
        {
            // The other one is still starting or closing.
        }
        return false;
    }

    public static void ListenForShow(Dispatcher dispatcher, Action show)
    {
        try
        {
            showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, Name("show"));
        }
        catch (Exception)
        {
            return;
        }
        Thread listener = new Thread(delegate()
        {
            while (true)
            {
                showSignal.WaitOne();
                dispatcher.BeginInvoke(show);
            }
        });
        listener.IsBackground = true;
        listener.Name = "Graxify show";
        listener.Start();
    }
}

internal sealed partial class PlayerWindow
{
    private Forms.NotifyIcon trayIcon;
    private Forms.ToolStripMenuItem trayPlayItem;
    private bool closeToTray = true;
    private bool trayHintShown;
    private bool reallyQuit;

    [DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr minimum, IntPtr maximum);

    private string TT(string key)
    {
        return TrayTexts.Get(language, key);
    }

    private void LoadTrayState(PlayerState saved)
    {
        closeToTray = saved.CloseToTray ?? true;
        trayHintShown = saved.TrayHintShown ?? false;
    }

    private void SaveTrayState(PlayerState state)
    {
        state.CloseToTray = closeToTray;
        state.TrayHintShown = trayHintShown;
    }

    private void AddTraySettings()
    {
        AddSettingsRow(TT("settingsCloseToTray"), TT("closeToTrayTip"), MakeSwitch(closeToTray, delegate
        {
            closeToTray = !closeToTray;
            RefreshSettings();
            SaveState();
        }));
    }

    /// <summary>Called by the window's Closing handler. True when the window was hidden instead of closed.</summary>
    private bool HideInsteadOfClosing(CancelEventArgs args)
    {
        if (reallyQuit || !closeToTray) return false;
        args.Cancel = true;
        // Closing again from the hidden state (for example while Windows shuts down) must not be swallowed.
        Dispatcher.BeginInvoke(new Action(HideToTray));
        return true;
    }

    private void SetUpTray()
    {
        // Minimized, nothing is drawn either: the memory goes back to Windows the same way.
        StateChanged += delegate
        {
            if (WindowState == WindowState.Minimized) Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(ReleaseMemory));
        };
        if (Application.Current != null)
            Application.Current.SessionEnding += delegate { reallyQuit = true; };
        System.ComponentModel.DependencyPropertyDescriptor.FromProperty(Window.TitleProperty, typeof(Window))
            .AddValueChanged(this, delegate { UpdateTrayText(); });
    }

    private void MakeTrayIcon()
    {
        if (trayIcon != null) return;
        trayIcon = new Forms.NotifyIcon();
        try
        {
            using (Stream stream = typeof(GraxifyApp).Assembly.GetManifestResourceStream("AppIcon.ico"))
                if (stream != null) trayIcon.Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
        }
        catch (Exception)
        {
        }
        if (trayIcon.Icon == null) trayIcon.Icon = System.Drawing.SystemIcons.Application;
        Forms.ContextMenuStrip menu = new Forms.ContextMenuStrip();
        Forms.ToolStripMenuItem open = new Forms.ToolStripMenuItem(TT("trayOpen"), null, delegate { ShowFromTray(); });
        open.Font = new System.Drawing.Font(open.Font, System.Drawing.FontStyle.Bold);
        trayPlayItem = new Forms.ToolStripMenuItem(TT("trayPlay"), null, delegate { TogglePlayback(); });
        menu.Items.Add(open);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(trayPlayItem);
        menu.Items.Add(new Forms.ToolStripMenuItem(TT("trayNext"), null, delegate { PlayNextManual(); }));
        menu.Items.Add(new Forms.ToolStripMenuItem(TT("trayPrevious"), null, delegate { PlayPrevious(); }));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(new Forms.ToolStripMenuItem(TT("trayQuit"), null, delegate { QuitFromTray(); }));
        menu.Opening += delegate
        {
            trayPlayItem.Text = engine.IsPlaying ? TT("trayPause") : TT("trayPlay");
            trayPlayItem.Enabled = currentTrack != null;
        };
        trayIcon.ContextMenuStrip = menu;
        trayIcon.MouseClick += delegate(object sender, Forms.MouseEventArgs e)
        {
            if (e.Button == Forms.MouseButtons.Left) ShowFromTray();
        };
        trayIcon.BalloonTipClicked += delegate { ShowFromTray(); };
        UpdateTrayText();
    }

    private void UpdateTrayText()
    {
        if (trayIcon == null) return;
        string text = String.IsNullOrEmpty(Title) ? "Graxify" : Title;
        // The tray's tooltip holds at most 63 characters.
        trayIcon.Text = text.Length > 63 ? text.Substring(0, 62) + "…" : text;
    }

    private void HideToTray()
    {
        if (reallyQuit || !IsVisible) return;
        // Made again each time, so the menu follows the chosen language.
        DisposeTray();
        MakeTrayIcon();
        trayIcon.Visible = true;
        SaveState();
        Hide();
        if (!trayHintShown)
        {
            trayHintShown = true;
            SaveState();
            trayIcon.ShowBalloonTip(4000, TT("trayHintTitle"), TT("trayHintText"), Forms.ToolTipIcon.Info);
        }
        // Nothing is drawn while hidden: let the big pictures go and hand the memory back to Windows.
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(ReleaseMemory));
    }

    private void ReleaseMemory()
    {
        if (IsVisible && WindowState != WindowState.Minimized) return;
        coverCache.Clear();
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        try
        {
            SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, (IntPtr)(-1), (IntPtr)(-1));
        }
        catch (Exception)
        {
        }
    }

    /// <summary>Graxify was started again: show this one.</summary>
    internal void BringBack()
    {
        ShowFromTray();
    }

    private void ShowFromTray()
    {
        if (reallyQuit) return;
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
        if (trayIcon != null) trayIcon.Visible = false;
    }

    private void QuitFromTray()
    {
        reallyQuit = true;
        Close();
    }

    private void DisposeTray()
    {
        if (trayIcon == null) return;
        trayIcon.Visible = false;
        trayIcon.Dispose();
        trayIcon = null;
    }
}
