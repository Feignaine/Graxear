using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

// ───── Sleep timer: the music fades out and pauses after a while, or at the end of the current song ─────

internal static class SleepTexts
{
    private static readonly Dictionary<string, string> English = new Dictionary<string, string>
    {
        { "sleepTimer", "Sleep timer" }, { "sleepMinutes", "{0} minutes" }, { "sleepEndOfSong", "End of this song" },
        { "sleepEndOfSongOn", "Music stops at the end of this song" }, { "sleepSet", "Music stops in {0} minutes" },
        { "sleepOff", "Sleep timer off" }, { "sleepTurnOff", "Turn off" }, { "sleepDone", "Sleep timer: music paused" },
    };

    private static readonly Dictionary<string, string> Indonesian = new Dictionary<string, string>
    {
        { "sleepTimer", "Timer tidur" }, { "sleepMinutes", "{0} menit" }, { "sleepEndOfSong", "Akhir lagu ini" },
        { "sleepEndOfSongOn", "Musik berhenti di akhir lagu ini" }, { "sleepSet", "Musik berhenti dalam {0} menit" },
        { "sleepOff", "Timer tidur mati" }, { "sleepTurnOff", "Matikan" }, { "sleepDone", "Timer tidur: musik dijeda" },
    };

    public static string Get(string language, string key)
    {
        string value;
        return (language == "en" ? English : Indonesian).TryGetValue(key, out value) ? value : key;
    }
}

internal sealed partial class PlayerWindow
{
    private static readonly int[] SleepChoices = { 5, 15, 30, 45, 60, 90, 120 };
    private const double SleepFadeSeconds = 15;

    private Button sleepButton;
    private DateTime? sleepAt;              // pause then (UTC)
    private Track sleepAfter;               // or pause when this song is over
    private bool sleepFading;
    private readonly System.Windows.Threading.DispatcherTimer sleepTimer =
        new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };

    private string TS(string key)
    {
        return SleepTexts.Get(language, key);
    }

    private bool SleepActive { get { return sleepAt != null || sleepAfter != null; } }

    private Button MakeSleepButton()
    {
        sleepButton = MakeButton("☾", "#211F29", "#B0ADB9", new Thickness(11, 4, 11, 6));
        sleepButton.FontSize = 13;
        sleepButton.Margin = new Thickness(0, 0, 8, 0);
        sleepButton.VerticalAlignment = VerticalAlignment.Center;
        sleepButton.Click += delegate { ShowSleepMenu(); };
        sleepTimer.Tick += delegate { SleepTick(); };
        UpdateSleepButton();
        return sleepButton;
    }

    private void ShowSleepMenu()
    {
        ContextMenu menu = new ContextMenu { PlacementTarget = sleepButton, Placement = PlacementMode.Top };
        MenuItem title = new MenuItem { Header = TS("sleepTimer"), IsEnabled = false };
        menu.Items.Add(title);
        foreach (int minutes in SleepChoices)
        {
            int chosen = minutes;
            MenuItem item = new MenuItem { Header = String.Format(TS("sleepMinutes"), minutes) };
            item.Click += delegate { StartSleep(chosen); };
            menu.Items.Add(item);
        }
        MenuItem end = new MenuItem { Header = TS("sleepEndOfSong"), IsEnabled = currentTrack != null && !currentTrack.IsRadio };
        end.Click += delegate { StartSleepAtEnd(); };
        menu.Items.Add(end);
        if (SleepActive)
        {
            menu.Items.Add(new Separator());
            MenuItem off = new MenuItem { Header = TS("sleepTurnOff") };
            off.Click += delegate
            {
                StopSleep();
                ShowMessage(TS("sleepOff"));
            };
            menu.Items.Add(off);
        }
        menu.IsOpen = true;
    }

    internal void StartSleep(int minutes)
    {
        StopSleep();
        sleepAt = DateTime.UtcNow.AddMinutes(minutes);
        sleepTimer.Start();
        UpdateSleepButton();
        ShowMessage(String.Format(TS("sleepSet"), minutes));
    }

    internal void StartSleepAtEnd()
    {
        if (currentTrack == null) return;
        StopSleep();
        sleepAfter = currentTrack;
        sleepTimer.Start();
        UpdateSleepButton();
        ShowMessage(TS("sleepEndOfSongOn"));
    }

    internal void StopSleep()
    {
        sleepTimer.Stop();
        sleepAt = null;
        sleepAfter = null;
        if (sleepFading)
        {
            sleepFading = false;
            engine.Volume = (float)volumeSlider.Value;
        }
        UpdateSleepButton();
    }

    private void SleepTick()
    {
        if (sleepAfter != null)
        {
            // The next song has just started (or the queue ran out): that was the end of the song.
            if (currentTrack != sleepAfter || !engine.IsActive) SleepNow();
            return;
        }
        if (sleepAt == null) return;
        double left = (sleepAt.Value - DateTime.UtcNow).TotalSeconds;
        if (left <= 0)
        {
            SleepNow();
            return;
        }
        if (left <= SleepFadeSeconds)
        {
            sleepFading = true;
            engine.Volume = (float)(volumeSlider.Value * Math.Max(0.05, left / SleepFadeSeconds));
        }
        UpdateSleepButton();
    }

    // Only this player pauses, also in a Jam: the others keep listening.
    private void SleepNow()
    {
        bool wasPlaying = engine.IsPlaying || engine.IsOpening;
        if (engine.IsOpening || (engine.IsActive && currentTrack != null && currentTrack.IsRadio))
        {
            engine.Stop();
            MarkPlayingStation();
        }
        else if (engine.IsPlaying)
        {
            if (sleepAfter != null && currentTrack != sleepAfter) engine.Seek(TimeSpan.Zero);
            engine.Pause();
        }
        playButton.Content = "▶";
        SetStatus("paused", "");
        StopSleep();
        if (wasPlaying) ShowMessage(TS("sleepDone"));
    }

    private void UpdateSleepButton()
    {
        if (sleepButton == null) return;
        string text = "☾";
        if (sleepAt != null)
        {
            TimeSpan left = sleepAt.Value - DateTime.UtcNow;
            if (left < TimeSpan.Zero) left = TimeSpan.Zero;
            text += " " + (left.TotalHours >= 1 ? left.ToString(@"h\:mm\:ss") : left.ToString(@"m\:ss"));
        }
        else if (sleepAfter != null) text += " ♪";
        sleepButton.Content = text;
        sleepButton.ToolTip = TS("sleepTimer");
        SetToggleColor(sleepButton, SleepActive);
    }
}
