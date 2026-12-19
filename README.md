# Graxify — hi-fi music player

🌐 **Website: [graxify.my.id](https://graxify.my.id)**: download for Windows, Android and Linux.

A free music player for **Windows**, **Linux** and **Android**, inspired by MusicBee and foobar2000. It plays your own FLAC, MP3, M4A, WAV, OGG and WMA files (and [streams YouTube Music](#online-youtube-music-music-server-and-radio), plus, on Windows and Android, [your own music server and internet radio](#online-youtube-music-music-server-and-radio)) with a bit-perfect FLAC decoder, album and artist views, playlists, a 10-band equalizer, and a Spotify-style **"Listening to"** card on your Discord profile. The interface is in English or Bahasa Indonesia.

> **Graxear is now Graxify.** Version 1.3.0 is the same app with a new name. It installs over Graxear and keeps your settings, playlists and favorites: the Windows installer replaces the old program, the Android update installs over the old app, and on Windows and Linux Graxify copies your old settings the first time it starts (the old folder is left as it was).

## Download

Get the latest version from **[graxify.my.id](https://graxify.my.id)** (it picks the right file for your device) or from the [**Releases**](../../releases/latest) page:

| File | What it is |
|---|---|
| `Graxify-<version>-Setup.exe` | **Installer.** Installs for your Windows account only, so no administrator rights are needed. Adds Start menu and (optional) desktop shortcuts and an entry in *Settings → Apps* for uninstalling. Running a newer installer updates Graxify and keeps your settings. |
| `Graxify-<version>-portable.zip` | **Portable.** Unzip anywhere (even a USB stick) and run `Graxify.exe`. Settings stay in a `Graxify-data` folder next to it. |
| `Graxify-<version>-android.apk` | **Android** app (Android 8.0 or newer). See [Android](#android). |
| `Graxify-<version>-linux.deb` | **Linux**: Ubuntu, Debian, Linux Mint, Pop!_OS, Zorin, elementary. See [Linux](#linux). |
| `Graxify-<version>-linux.rpm` | **Linux**: Fedora. |
| `Graxify-<version>-linux.tar.gz` | **Linux**: any distribution (Arch, Manjaro, openSUSE…). Run it from the folder or install it for your user. |
| `SHA256SUMS.txt` | Checksums of the Windows files (the APK has its own `.sha256`, the Linux files are in `SHA256SUMS-linux.txt`). |

**Requirements:** Windows 10 or 11, 64-bit. Graxify uses .NET Framework 4.8, which is already part of Windows 10 (version 1903 and later) and Windows 11.

> **"Windows protected your PC"?** Graxify is not code-signed (a certificate costs money), so Microsoft Defender SmartScreen may warn about it the first time. Click **More info → Run anyway**. You can compare the file with `SHA256SUMS.txt`, or build it yourself from this source code (see *Building*).

**macOS:** not available yet; see [Other platforms](#other-platforms).

## Features

**Audio engine**
- Native FLAC decoder (like foobar2000). Output is verified bit-identical to Windows' own decoder, seeks are sample-accurate, and it also plays FLAC files Windows refuses to open. Other formats (M4A, MP3, WAV, OGG, WMA) use Windows Media Foundation.
- **WASAPI output**: *Shared* (mixed with other apps) or *Exclusive* (sound card used directly; bit-perfect when the card supports the file's sample rate, otherwise high-quality resampling to a supported rate). The now-playing panel shows exactly what reaches the sound card.
- **Gapless playback**: the next song is pre-loaded and starts with no silence when the sample rate matches.
- **ReplayGain**: per track, per album, or off, read from `REPLAYGAIN_*` tags with clipping protection.
- **10-band equalizer** (the **EQ** button next to the volume, or Ctrl+E): 31 Hz – 16 kHz, ±12 dB per band, a preamp, and presets (Flat, Bass boost, Less bass, Treble boost, Less treble, Rock, Pop, Jazz, Classical, Electronic, Hip-hop, Vocal, Acoustic, Loudness). Changes are heard immediately. Peaks are rounded off gently instead of clipping harshly. When the equalizer is off or flat, the sound passes through untouched (still bit-perfect in exclusive mode).

**Library**
- Reads tags straight from FLAC files (title, artist, album artist, album, year, track/disc number, genre) and from Windows for other formats.
- **Album view**: a grid of album and single covers with the full artist name and album title. Click a cover to open the album; hover and press ▶ to play it; right-click for *Play next* / *Add to queue*.
- **Artist list** with a round picture taken from each artist's album art.
- **Song view**: the full track list with sortable columns (track, title, artist, album, year, format, duration).
- **Album covers** from embedded FLAC/M4A artwork or `cover.jpg` / `folder.jpg`, loaded in the background.
- Search across title, artist, album and genre. Favorites, a play queue, shuffle, and repeat off / all / one.

**Playlists**
- Make one with the **+** next to *Playlists* (or Ctrl+N), or right-click songs or an album → *Add to playlist*.
- Drag songs and album covers onto a playlist's name; files dragged in from Explorer work too. Drag inside a playlist (or Alt+Up / Alt+Down) to reorder, Delete to remove.
- Import and export `.m3u` / `.m3u8`. Songs whose folder is not in the library stay in the playlist and come back when that folder is added.

**Settings** (the **⚙** button next to the logo, or Ctrl+,)
- Language (English / Bahasa Indonesia).
- Music folders: see how many songs each one has, open it, remove it from the library (files are never deleted), add folders, and **Rescan** to pick up new songs and drop deleted ones.
- Playback: output mode, ReplayGain, gapless, and a shortcut to the equalizer.
- Online: smart autoplay on/off, and the music server.
- Discord: on/off, automatic album covers, the *Find on Spotify / YouTube* buttons, and the Application ID.
- About: version, and a button that opens the folder where settings are kept.

## Online: YouTube Music, music server and radio

YouTube Music is on **Windows**, **Linux** and **Android**; the music server and radio on **Windows** and **Android** (Windows 1.2.0 and Android 1.1.0 and later). All are optional: without them Graxify stays a local player.

**Your own music server.** Graxify streams from any Subsonic-compatible server, such as [Navidrome](https://www.navidrome.org), Gonic, Airsonic, or Jellyfin with its Subsonic plugin. Open *Settings → Online → Connect a music server* and enter the address (for example `https://music.example.com` or `http://192.168.1.10:4533`), your username and your password.
- The server's songs appear in the library next to your local ones, with covers, search, favorites and playlists. On Windows they are marked with ☁.
- Songs are streamed in their original format, without conversion.
- The password itself is not saved, only a login token made from it. Treat that token like a password: it is kept in Graxify's settings. Use an `https://` address when the server is reached over the internet.

**Internet radio.** The *Radio* page lists stations from [radio-browser.info](https://www.radio-browser.info), a free community directory: by country, popular worldwide, or by search. Click ☆ to save a station. When the station sends the song title, Graxify shows it. Radio is live, so it stops instead of pausing.

**YouTube Music (Windows 1.4.0, Android 1.3.0 and Linux 1.4.1 and later).** *YouTube Music* in the Windows and Linux sidebar and the *Online* tab on Android search YouTube Music and play any song right away, with no account. Songs you open go to *Recently played*; you can add them to favorites, playlists and the queue like your own songs, and *Song radio* fills the queue with similar songs (also for songs on your PC or phone). Lyrics come from lrclib.net (Windows and Android). On Android mobile data the audio quality follows the bit rate set in *Settings*.
- **Smart autoplay** (1.4.0): when the last song in the queue starts, similar songs from YouTube Music are added after it, so the music keeps going without searching song by song. It also works after your own songs (the song is looked up on YouTube Music first). It can be turned off in *Settings*, and it does nothing while repeat is on.
- **Import playlists** from Spotify, YouTube / YouTube Music and Apple Music: paste the link of a public playlist or album (Windows: the **+** next to *Playlists*; Linux: the open button there; Android: *Playlists* tab). Each song is matched to one you already have, or else found on YouTube Music, and you get a normal Graxify playlist. Spotify links give the first 100 songs; for longer playlists, export a CSV with TuneMyMusic or Exportify (or write a text file of `Artist - Title` lines) and import the file instead.
- **Synced lyrics on Windows** (**Lyrics** button next to EQ, or Ctrl+L): the current line lights up and stays in the middle while the song plays, and clicking a line jumps there. Lyrics come from an `.lrc` file with the same name next to the song, from the tags of a FLAC file, or from [lrclib.net](https://lrclib.net) (only the title, artist, album and length are sent; this can be turned off in *Settings*). If the timing is off, nudge it with −0.5 s / +0.5 s; this is remembered per song.
- Songs are streamed. *Download* (below) keeps a copy for offline listening inside Graxify only; it never saves YouTube songs as music files.
- Android uses [NewPipeExtractor](https://github.com/TeamNewPipe/NewPipeExtractor), the library behind NewPipe; when YouTube refuses it, Android falls back to the same client the Windows and Linux versions use with their own code. On Linux the audio is Opus, which GStreamer plays without extra plugins. It is not an official YouTube app; YouTube can change or block this at any time (for example asking to confirm you are not a bot), and then a Graxify update is needed.
- YouTube sees the songs you search and play, as with any YouTube app. Graxify itself sends nothing anywhere else.
- **Audius** (1.6.0): the *YouTube Music* page (the *Online* tab on Android) can also search [Audius](https://audius.co), a free platform where artists upload their own music. Songs play in full, with no account, and can go to favorites and playlists like YouTube songs. **Jamendo** (1.6.1) is there too: songs under Creative Commons licences, free to listen.

## Jam, friends and offline listening

These are in the Windows, Linux and Android versions.

**Jam: listen together.** Start a Jam (*Jam* in the sidebar on Windows and Linux, the *Jam* tab on Android) and share the code or the invite link `https://graxify.my.id/jam/?c=CODE`. Friends who join hear the same song at the same moment, on any of the three apps. Everyone can add songs to the shared queue. Pause, seek and skip are shared too, unless the host turns guest control off. Each player streams the audio itself (YouTube Music songs work best, because everyone can play them). The Jam server only keeps the queue and the time in step, and a Jam nobody is in is deleted after 6 hours.

**Account, friends and Blend.** On the *Friends* page, sign in with your email address: Graxify sends a 6-digit code, so there is no password. Then:
- Find people by name or @handle and follow them. People who follow each other are *mutuals*.
- **Blend** with a mutual makes a playlist that mixes your taste and theirs: songs you both like first, then turns. Your taste is your most played songs, favorites and recently played, and only mutuals see it, through a Blend.
- **Profile:** a photo, your followers and the people you follow (you can hide both), and the playlists you choose to show. Others can open those playlists and save them.
- **Sync & backup** (1.7.0): your playlists, favorites and listening history are kept with your account and stay the same on every device you sign in on (Windows, Android, Linux). Make, change or delete a playlist on one device and the others follow within a minute; after reinstalling Graxify, sign in and everything comes back. Songs from files that are only on one computer stay in the playlist there. Your followers and the people you follow are always kept on the server.
- Your email is only used to sign in and is never shown to anyone. *Delete account* removes everything from the server.

**Sleep timer.** The moon button (☾ next to *Lyrics* on Windows and Linux, at the top of the player on Android) pauses the music after 5 minutes to 2 hours, fading it out over the last 15 seconds, or at the end of the current song. On Android it keeps working with the app closed.

**Offline listening.** *Download* on a song, album or playlist (YouTube Music, and on Windows and Android also your music server) keeps it for playing without internet. The songs are listed on the *Downloads* page and can be removed there. Downloads are stored privately inside Graxify (scrambled on Windows and Linux), so they only play in Graxify and are not music files you can copy elsewhere.

## Discord "Listening to" card

- Your Discord profile shows **Listening to Graxify** with the song title, the artist, the album cover and a progress bar with elapsed and total time, like Spotify. When paused, the time disappears and the artist line starts with ⏸. When playback stops or Graxify closes, the card goes away.
- Friends also see two buttons, *Find on Spotify* and *Find on YouTube*, that search for the song (Discord does not show them on your own profile). They can be turned off in Settings.
- **Join a Jam from Discord** (Windows and Linux): while you are in a [Jam](#jam-friends-and-offline-listening), your status shows the Jam code, and friends get a **Join** button on your profile. Pressed on a computer with Graxify, it opens Graxify (starting it if needed) straight into your Jam. In Settings, *Jam invite on Discord* can instead show a *Join Jam* link button that opens the invite page for anyone, or be turned off. (Discord does not allow its Join button and link buttons at the same time.)
- **Works out of the box** for every Discord account: Graxify has its own Discord application (ID `1583096438135717981`) built in. A different application can be set in *Settings → Discord → Application ID*.
- The Discord **desktop** app must be running on the same PC (Graxify connects by itself when Discord starts later), and *User Settings → Activity Privacy → Share your detected activities with others* must be on.
- **Album covers are automatic.** Discord can only show pictures from the internet, so for each song Graxify:
  1. takes the song's own cover (embedded, or `cover.jpg` / `folder.jpg`), shrinks it to 512 px and uploads it once to [freeimage.host](https://freeimage.host); the links are remembered in `cover-links.json`;
  2. if the song has no cover of its own, searches iTunes and then Deezer by artist, album and title;
  3. if nothing is found, Discord shows the application icon.

  Covers are only looked up or uploaded while Graxify is connected to Discord. Uploaded covers are public to anyone who has the link and cannot be deleted without a freeimage.host account. Turn *Album covers (automatic)* off in Settings if you prefer.

## Android

`Graxify-<version>-android.apk` on the [Releases](../../releases/latest) page is the Android version (Android 8.0 or newer). It is a separate app in the `android` folder, written in Kotlin with Jetpack Compose and AndroidX Media3.

**Installing:** open the APK on the phone. Android asks to allow installing apps from your browser or file manager the first time; allow it, then tap *Install*. Google Play Protect may say the app is unknown, because it is not from the Play Store. Updates install over the old version and keep your playlists, as long as they come from this project.

**Features**
- Finds all music on the phone and SD card (FLAC, MP3, M4A/AAC, OGG/Opus, WAV…) and shows it as an album grid, an artist list and a song list, with search.
- Plays in the background with gapless transitions, notification and lock-screen controls, Bluetooth and headset buttons, and pauses when headphones are unplugged.
- Full-screen player with shuffle, repeat, seek and a play queue (*Play next*, *Add to queue*, remove songs).
- Favorites and playlists (by file, so they survive a rescan).
- The phone's built-in equalizer, with its presets and band sliders.
- **Synced lyrics** that follow the song; tap a line to jump to it. They come from the song's own tags, an `.lrc` file with the same name, your music server, or [lrclib.net](https://lrclib.net), and lyrics found online are kept for offline use. You can also pick an `.lrc` file yourself and adjust the timing. Android hides `.lrc` files from music apps, so open their folder once in *Settings → Lyrics*. Online search sends only the song's title, artist, album and length, only when you open the lyrics, and can be turned off.
- **Appearance**: light, dark, black (OLED) or follow the phone; Graxify's own colors, Monet (from the wallpaper, Android 12 or newer), colors from the album cover, or your own; four playing bar styles with their own color; and a full-width or floating mini player.
- **Swipes**: up on the mini player opens the player, up again opens the lyrics, down closes them.
- The player shows the **file name** and the **sound device** in use. Bluetooth and USB devices tell their own name. A 3.5 mm jack does not, so wired IEMs and headphones look the same to the phone; tap the device to name it yourself.
- **Online tab**: search and stream songs from YouTube Music, with song radio; see [Online](#online-youtube-music-music-server-and-radio).
- Streaming from your own music server and internet radio; see [Online](#online-youtube-music-music-server-and-radio).
- *Keep playing during calls* (Settings, off by default): music goes on during calls in apps such as Discord and WhatsApp. Normal phone calls still pause it.
- Settings: language (English / Bahasa Indonesia), skip silence, hide short clips such as ringtones (30 s by default), rescan.
- The Discord "Listening to" card is not available on Android: Discord's local connection only exists in the desktop app.

**Building:** open the `android` folder in Android Studio, or run `gradle assembleRelease` (Gradle 8.9, JDK 17). GitHub Actions builds the APK on every push and adds it to the release when a version tag is pushed. Release builds are signed with the key in the `ANDROID_KEYSTORE_BASE64` / `ANDROID_KEYSTORE_PASSWORD` repository secrets; without them the APK is signed with a debug key. The Android version number is `versionName` / `versionCode` in `android/app/build.gradle.kts`.

## Linux

The Linux version is a separate program in the `linux` folder, written in Python with GTK 3 and GStreamer. It has the same look and the same local-playback features as the Windows version, with Linux's own sound system underneath.

**Installing**

- **Ubuntu, Debian, Mint and other Debian-based systems:** download `Graxify-<version>-linux.deb` and open it with the Software app, or run `sudo apt install ./Graxify-<version>-linux.deb` in the download folder. Everything Graxify needs is installed with it.
- **Fedora:** `sudo dnf install ./Graxify-<version>-linux.rpm`
- **Any other distribution:** unpack `Graxify-<version>-linux.tar.gz`, then run `./graxify.sh` to start it straight from the folder, or `./install.sh` to add it to your applications menu (for your user only; `./uninstall.sh` removes it). It needs Python 3.8+, GTK 3, GStreamer and Mutagen; on Arch / Manjaro: `sudo pacman -S python-gobject python-cairo gtk3 gst-plugins-good python-mutagen`. If something is missing, Graxify says what to install.
- For **AAC / ALAC (.m4a) and WMA** files, also install GStreamer's libav plugin (`gstreamer1.0-libav`, `gstreamer1-plugin-libav` or `gst-libav`). FLAC, MP3, Ogg Vorbis, Opus and WAV work out of the box.

**Features**
- Album grid with covers (embedded or `cover.jpg` / `folder.jpg`), artist pages, a sortable song list and search.
- Gapless playback, ReplayGain (per song or per album, with clipping protection), and the 10-band equalizer with a preamp and the same presets as on Windows.
- Playlists with M3U import and export, favorites, and a play queue (*Play next*, *Add to queue*, Alt+Up / Alt+Down, Delete).
- **Media keys and desktop media controls** (MPRIS): GNOME and KDE show the song with its cover, and headset buttons and `playerctl` work.
- **YouTube Music** in the sidebar: search with the box at the top, *Song radio* (right-click any song), *Recently played*, favorites and playlists, and **smart autoplay** (see [Online](#online-youtube-music-music-server-and-radio)).
- The Discord *Listening to* card, as on Windows (works with the normal, Flatpak and Snap versions of Discord).
- Settings window (Ctrl+,), the same keyboard shortcuts as on Windows, English and Bahasa Indonesia.
- Sound goes through GStreamer to PipeWire or PulseAudio at each file's own sample rate. The WASAPI exclusive mode of the Windows version has no Linux equivalent here; choose the output device in the system's sound settings.

**Your data:** settings, favorites and playlists are in `~/.config/graxify`, the song list and cover thumbnails in `~/.cache/graxify`. With a `portable.txt` file next to `graxify.sh` (from the .tar.gz), everything stays in a `Graxify-data` folder there instead.

**Building:** `bash linux/build-packages.sh` makes the .deb (needs `dpkg-deb`), the .rpm (needs `rpmbuild`) and the .tar.gz in `dist-linux`. To run from the source: `cd linux && python3 -m graxify`. GitHub Actions also runs a self-test on every push: it starts the real window on a virtual screen, plays test files (gapless join, ReplayGain, equalizer, seeking), talks to it through MPRIS, searches YouTube Music and checks smart autoplay, and test-installs the packages on Ubuntu, Debian, Fedora and Arch. The Linux version number is `VERSION` in `linux/graxify/__init__.py`.

## Keyboard

| Key | Action |
|---|---|
| Space / media Play key | Play or pause |
| Ctrl+Right, Ctrl+Left / media Next, Previous keys | Next / previous song |
| Enter or double-click | Play the selected song |
| Esc / Backspace | Leave an open album; close Settings or the equalizer |
| Ctrl+F | Search (Esc clears it) |
| Ctrl+O | Add a music folder |
| Ctrl+E | Open or close the equalizer |
| Ctrl+, | Open or close Settings |
| Ctrl+N | New playlist |
| Alt+Up / Alt+Down | Move the selected songs in a playlist |
| Delete | Remove the selected songs from the open playlist |

## Your data

Folders, favorites, playlists, equalizer, Discord settings, language, output mode, ReplayGain, gapless, volume, the chosen view, and the YouTube Music songs you keep (favorites, playlists, recently played) are saved in `library.json`:

- **Installed** (or `Graxify.exe` on its own): `%LOCALAPPDATA%\Graxify`
- **Portable** (a `portable.txt` file or a `Graxify-data` folder next to `Graxify.exe`): the `Graxify-data` folder

*Settings → About* has a button that opens this folder. Saved folders are rescanned at startup. Music files are never moved or changed. The uninstaller asks whether to delete these settings too (it keeps them unless you tick the box).

## Building

Everything builds with the C# compiler that is part of Windows (.NET Framework 4.8), so no Visual Studio or SDK is needed.

| Command | Result |
|---|---|
| `build.bat` | `Graxify.exe` from `GraxifyApp.cs` and `GraxifyOnline.cs` (NAudio from `lib\NAudio.dll` is embedded, so the exe is a single file) |
| `powershell -ExecutionPolicy Bypass -File package.ps1` | `dist\Graxify-<version>-Setup.exe`, `dist\Graxify-<version>-portable.zip` and `dist\SHA256SUMS.txt` |

The installer's source is `installer\Setup.cs`. The version number is `AppInfo.Version` in `GraxifyApp.cs`.

**Releasing:** raise `AppInfo.Version`, commit, then push a tag with the same number (for example `git tag v1.0.1` and `git push origin v1.0.1`). GitHub Actions (`.github/workflows/build.yml`) builds the installer and the portable zip and publishes them as a release.

**Silent install / uninstall** (for scripts): `Graxify-Setup.exe /S [/DIR=path] [/NODESKTOP]`, and `Uninstall.exe /uninstall /S [/PURGE]` (`/PURGE` also deletes settings and playlists).

## Program icon

`icon.ico` is built into `Graxify.exe`, the installer and the sidebar logo. To use your own picture, close Graxify and drag a PNG or JPG onto **`set-icon.bat`**. It crops the picture to a square, makes a new `icon.ico` (plus `discord-icon.png` for the Discord Developer Portal) and rebuilds the program. Running `make-icon.ps1` with no picture recreates the default icon: a chibi cat-eared mascot with lavender hair and lime headphones.

## Other platforms

Graxify's player, interface and audio output are built on Windows-only parts (WPF, WASAPI, Media Foundation). Bringing it to other systems means writing a new app:

- **macOS**: not available yet. It would need its own app (the Linux version's GTK and GStreamer can run on a Mac, but not as a normal Mac app).
- **Linux**: available; see [Linux](#linux).
- **Android**: available; see [Android](#android).

## License

The Windows and Linux versions are [MIT](LICENSE). The Android version (the `android` folder) is [GPL-3.0](android/LICENSE), because it includes [NewPipeExtractor](https://github.com/TeamNewPipe/NewPipeExtractor) (GPL-3.0); Android 1.2.1 and older were MIT. Graxify uses [NAudio](https://github.com/naudio/NAudio) (MIT); see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt). The Linux version uses the system's GTK and PyGObject (LGPL), GStreamer (LGPL) and [Mutagen](https://github.com/quodlibet/mutagen) (GPL-2.0-or-later); they are installed by your distribution, not included in Graxify's files. Graxify is not affiliated with Discord, Spotify, YouTube, Apple, Deezer, freeimage.host, Navidrome or radio-browser.info.
