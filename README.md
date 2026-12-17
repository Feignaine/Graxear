# Graxear — hi-fi local music player

A free music player for **Windows** and **Android**, inspired by MusicBee and foobar2000. It plays your own FLAC, MP3, M4A, WAV, OGG and WMA files with a bit-perfect FLAC decoder, album and artist views, playlists, a 10-band equalizer, and a Spotify-style **"Listening to"** card on your Discord profile. The interface is in English or Bahasa Indonesia.

## Download

Get the latest version from the [**Releases**](../../releases/latest) page:

| File | What it is |
|---|---|
| `Graxear-<version>-Setup.exe` | **Installer.** Installs for your Windows account only, so no administrator rights are needed. Adds Start menu and (optional) desktop shortcuts and an entry in *Settings → Apps* for uninstalling. Running a newer installer updates Graxear and keeps your settings. |
| `Graxear-<version>-portable.zip` | **Portable.** Unzip anywhere (even a USB stick) and run `Graxear.exe`. Settings stay in a `Graxear-data` folder next to it. |
| `Graxear-<version>-android.apk` | **Android** app (Android 8.0 or newer). See [Android](#android). |
| `SHA256SUMS.txt` | Checksums of the Windows files (the APK has its own `.sha256`). |

**Requirements:** Windows 10 or 11, 64-bit. Graxear uses .NET Framework 4.8, which is already part of Windows 10 (version 1903 and later) and Windows 11.

> **"Windows protected your PC"?** Graxear is not code-signed (a certificate costs money), so Microsoft Defender SmartScreen may warn about it the first time. Click **More info → Run anyway**. You can compare the file with `SHA256SUMS.txt`, or build it yourself from this source code (see *Building*).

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
- Discord: on/off, automatic album covers, the *Find on Spotify / YouTube* buttons, and the Application ID.
- About: version, and a button that opens the folder where settings are kept.

## Discord "Listening to" card

- Your Discord profile shows **Listening to Graxear** with the song title, the artist, the album cover and a progress bar with elapsed and total time, like Spotify. When paused, the time disappears and the artist line starts with ⏸. When playback stops or Graxear closes, the card goes away.
- Friends also see two buttons, *Find on Spotify* and *Find on YouTube*, that search for the song (Discord does not show them on your own profile). They can be turned off in Settings.
- **Works out of the box** for every Discord account: Graxear has its own Discord application (ID `1583096438135717981`) built in. A different application can be set in *Settings → Discord → Application ID*.
- The Discord **desktop** app must be running on the same PC (Graxear connects by itself when Discord starts later), and *User Settings → Activity Privacy → Share your detected activities with others* must be on.
- **Album covers are automatic.** Discord can only show pictures from the internet, so for each song Graxear:
  1. takes the song's own cover (embedded, or `cover.jpg` / `folder.jpg`), shrinks it to 512 px and uploads it once to [freeimage.host](https://freeimage.host); the links are remembered in `cover-links.json`;
  2. if the song has no cover of its own, searches iTunes and then Deezer by artist, album and title;
  3. if nothing is found, Discord shows the application icon.

  Covers are only looked up or uploaded while Graxear is connected to Discord. Uploaded covers are public to anyone who has the link and cannot be deleted without a freeimage.host account. Turn *Album covers (automatic)* off in Settings if you prefer.

## Android

`Graxear-<version>-android.apk` on the [Releases](../../releases/latest) page is the Android version (Android 8.0 or newer). It is a separate app in the `android` folder, written in Kotlin with Jetpack Compose and AndroidX Media3.

**Installing:** open the APK on the phone. Android asks to allow installing apps from your browser or file manager the first time; allow it, then tap *Install*. Google Play Protect may say the app is unknown, because it is not from the Play Store. Updates install over the old version and keep your playlists, as long as they come from this project.

**Features**
- Finds all music on the phone and SD card (FLAC, MP3, M4A/AAC, OGG/Opus, WAV…) and shows it as an album grid, an artist list and a song list, with search.
- Plays in the background with gapless transitions, notification and lock-screen controls, Bluetooth and headset buttons, and pauses when headphones are unplugged.
- Full-screen player with shuffle, repeat, seek and a play queue (*Play next*, *Add to queue*, remove songs).
- Favorites and playlists (by file, so they survive a rescan).
- The phone's built-in equalizer, with its presets and band sliders.
- Settings: language (English / Bahasa Indonesia), skip silence, hide short clips such as ringtones (30 s by default), rescan.
- The Discord "Listening to" card is not available on Android: Discord's local connection only exists in the desktop app.

**Building:** open the `android` folder in Android Studio, or run `gradle assembleRelease` (Gradle 8.9, JDK 17). GitHub Actions builds the APK on every push and adds it to the release when a version tag is pushed. Release builds are signed with the key in the `ANDROID_KEYSTORE_BASE64` / `ANDROID_KEYSTORE_PASSWORD` repository secrets; without them the APK is signed with a debug key. The Android version number is `versionName` / `versionCode` in `android/app/build.gradle.kts`.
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

Folders, favorites, playlists, equalizer, Discord settings, language, output mode, ReplayGain, gapless, volume and the chosen view are saved in `library.json`:

- **Installed** (or `Graxear.exe` on its own): `%LOCALAPPDATA%\Graxear`
- **Portable** (a `portable.txt` file or a `Graxear-data` folder next to `Graxear.exe`): the `Graxear-data` folder

*Settings → About* has a button that opens this folder. Saved folders are rescanned at startup. Music files are never moved or changed. The uninstaller asks whether to delete these settings too (it keeps them unless you tick the box).

## Building

Everything builds with the C# compiler that is part of Windows (.NET Framework 4.8), so no Visual Studio or SDK is needed.

| Command | Result |
|---|---|
| `build.bat` | `Graxear.exe` from `GraxearApp.cs` (NAudio from `lib\NAudio.dll` is embedded, so the exe is a single file) |
| `powershell -ExecutionPolicy Bypass -File package.ps1` | `dist\Graxear-<version>-Setup.exe`, `dist\Graxear-<version>-portable.zip` and `dist\SHA256SUMS.txt` |

The installer's source is `installer\Setup.cs`. The version number is `AppInfo.Version` in `GraxearApp.cs`.

**Releasing:** raise `AppInfo.Version`, commit, then push a tag with the same number (for example `git tag v1.0.1` and `git push origin v1.0.1`). GitHub Actions (`.github/workflows/build.yml`) builds the installer and the portable zip and publishes them as a release.

**Silent install / uninstall** (for scripts): `Graxear-Setup.exe /S [/DIR=path] [/NODESKTOP]`, and `Uninstall.exe /uninstall /S [/PURGE]` (`/PURGE` also deletes settings and playlists).

## Program icon

`icon.ico` is built into `Graxear.exe`, the installer and the sidebar logo. To use your own picture, close Graxear and drag a PNG or JPG onto **`set-icon.bat`**. It crops the picture to a square, makes a new `icon.ico` (plus `discord-icon.png` for the Discord Developer Portal) and rebuilds the program. Running `make-icon.ps1` with no picture recreates the default icon: a chibi cat-eared mascot with lavender hair and lime headphones.

## Other platforms

Graxear's player, interface and audio output are built on Windows-only parts (WPF, WASAPI, Media Foundation). Bringing it to other systems means writing a new app:

- **macOS / Linux**: a port to a cross-platform toolkit (for example Avalonia UI on .NET 8) with a cross-platform audio backend. Discord Rich Presence works the same way there.
- **Android**: available; see [Android](#android).

## License

[MIT](LICENSE). Graxear uses [NAudio](https://github.com/naudio/NAudio) (MIT); see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt). Graxear is not affiliated with Discord, Spotify, YouTube, Apple, Deezer or freeimage.host.
