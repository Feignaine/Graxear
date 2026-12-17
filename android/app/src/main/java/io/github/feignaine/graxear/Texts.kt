package io.github.feignaine.graxear

import androidx.compose.runtime.Composable
import androidx.compose.runtime.staticCompositionLocalOf

val LocalLang = staticCompositionLocalOf { "en" }

@Composable
fun tr(key: String): String = Texts.get(LocalLang.current, key)

@Composable
fun trf(key: String, vararg args: Any): String = String.format(tr(key), *args)

/** Interface text in English and Bahasa Indonesia (the same two languages as the Windows version). */
object Texts {
    fun get(language: String, key: String): String =
        (if (language == "id") id[key] else null) ?: en[key] ?: key

    private val en = mapOf(
        "back" to "Back",
        "tabAlbums" to "Albums", "tabArtists" to "Artists", "tabSongs" to "Songs", "tabPlaylists" to "Playlists",
        "favorites" to "Favorites",
        "search" to "Search", "searchHint" to "Songs, artists, albums",
        "permissionTitle" to "Allow access to your music",
        "permissionMessage" to "Graxear plays the music files stored on this phone. It needs permission to see them. Nothing is uploaded.",
        "permissionButton" to "Allow", "permissionSettings" to "Open app settings",
        "loading" to "Looking for music…",
        "emptyTitle" to "No music found",
        "emptyMessage" to "Copy music files (FLAC, MP3, M4A, OGG, WAV…) to this phone, then tap Rescan.",
        "rescan" to "Rescan",
        "play" to "Play", "shuffle" to "Shuffle",
        "playNext" to "Play next", "addToQueue" to "Add to queue", "addToPlaylist" to "Add to playlist",
        "newPlaylist" to "New playlist", "playlistName" to "Playlist name",
        "create" to "Create", "cancel" to "Cancel", "save" to "Save", "rename" to "Rename", "delete" to "Delete",
        "deletePlaylistTitle" to "Delete this playlist?",
        "deletePlaylistMessage" to "“%s” will be deleted. Your music files are not touched.",
        "removeFromPlaylist" to "Remove from playlist",
        "addFavorite" to "Add to favorites", "removeFavorite" to "Remove from favorites",
        "goToAlbum" to "Go to album", "goToArtist" to "Go to artist",
        "songCount" to "%d songs", "albumCount" to "%d albums",
        "noPlaylists" to "No playlists yet.",
        "emptyPlaylist" to "This playlist is empty. Add songs with the ⋮ menu next to a song.",
        "noFavorites" to "No favorites yet. Tap ♡ in the player or use the ⋮ menu next to a song.",
        "noResults" to "Nothing found",
        "nowPlaying" to "Now playing", "queue" to "Queue", "nothingPlaying" to "Nothing playing",
        "addedToQueue" to "Added to queue", "willPlayNext" to "Will play next", "addedToPlaylist" to "Added to %s",
        "addedToFavorites" to "Added to favorites", "removedFromFavorites" to "Removed from favorites",
        "unknownArtist" to "Unknown artist", "unknownAlbum" to "Unknown album", "variousArtists" to "Various artists",
        "settings" to "Settings",
        "general" to "GENERAL", "language" to "Language",
        "playback" to "PLAYBACK",
        "skipSilence" to "Skip silence",
        "skipSilenceHint" to "Skips quiet parts inside songs. Leave it off for normal, gapless playback.",
        "equalizer" to "Equalizer", "equalizerHint" to "Uses the equalizer built into your phone.",
        "library" to "LIBRARY",
        "hideShort" to "Hide short clips",
        "hideShortHint" to "Hides ringtones, notification sounds and voice notes shorter than this.",
        "off" to "Off", "on" to "On",
        "librarySummary" to "%d songs on this phone",
        "rescanHint" to "Graxear finds music anywhere on the phone, including SD cards.",
        "about" to "ABOUT", "version" to "Version %s",
        "aboutHint" to "Free, open-source music player (MIT License). Uses AndroidX Media3, Jetpack Compose and Coil (Apache License 2.0).",
        "discordNote" to "The Discord “Listening to” status is in the Windows version.",
        "eqEnable" to "Equalizer on", "eqPresets" to "PRESETS", "eqBands" to "BANDS", "eqCustom" to "Custom", "eqReset" to "Reset",
        "eqUnavailable" to "This phone's equalizer is not available right now. Play a song and try again.",
    )

    private val id = mapOf(
        "back" to "Kembali",
        "tabAlbums" to "Album", "tabArtists" to "Artis", "tabSongs" to "Lagu", "tabPlaylists" to "Playlist",
        "favorites" to "Favorit",
        "search" to "Cari", "searchHint" to "Lagu, artis, album",
        "permissionTitle" to "Izinkan akses ke musikmu",
        "permissionMessage" to "Graxear memutar file musik yang tersimpan di HP ini, jadi perlu izin untuk melihatnya. Tidak ada yang diunggah.",
        "permissionButton" to "Izinkan", "permissionSettings" to "Buka pengaturan aplikasi",
        "loading" to "Mencari musik…",
        "emptyTitle" to "Musik tidak ditemukan",
        "emptyMessage" to "Salin file musik (FLAC, MP3, M4A, OGG, WAV…) ke HP ini, lalu ketuk Pindai ulang.",
        "rescan" to "Pindai ulang",
        "play" to "Putar", "shuffle" to "Acak",
        "playNext" to "Putar berikutnya", "addToQueue" to "Tambahkan ke antrean", "addToPlaylist" to "Tambahkan ke playlist",
        "newPlaylist" to "Playlist baru", "playlistName" to "Nama playlist",
        "create" to "Buat", "cancel" to "Batal", "save" to "Simpan", "rename" to "Ganti nama", "delete" to "Hapus",
        "deletePlaylistTitle" to "Hapus playlist ini?",
        "deletePlaylistMessage" to "“%s” akan dihapus. File musikmu tidak ikut terhapus.",
        "removeFromPlaylist" to "Hapus dari playlist",
        "addFavorite" to "Tambahkan ke favorit", "removeFavorite" to "Hapus dari favorit",
        "goToAlbum" to "Buka album", "goToArtist" to "Buka artis",
        "songCount" to "%d lagu", "albumCount" to "%d album",
        "noPlaylists" to "Belum ada playlist.",
        "emptyPlaylist" to "Playlist ini masih kosong. Tambahkan lagu lewat menu ⋮ di samping lagu.",
        "noFavorites" to "Belum ada favorit. Ketuk ♡ di pemutar atau lewat menu ⋮ di samping lagu.",
        "noResults" to "Tidak ditemukan",
        "nowPlaying" to "Sedang diputar", "queue" to "Antrean", "nothingPlaying" to "Belum ada lagu",
        "addedToQueue" to "Ditambahkan ke antrean", "willPlayNext" to "Diputar berikutnya", "addedToPlaylist" to "Ditambahkan ke %s",
        "addedToFavorites" to "Ditambahkan ke favorit", "removedFromFavorites" to "Dihapus dari favorit",
        "unknownArtist" to "Artis tidak diketahui", "unknownAlbum" to "Album tidak diketahui", "variousArtists" to "Berbagai artis",
        "settings" to "Pengaturan",
        "general" to "UMUM", "language" to "Bahasa",
        "playback" to "PEMUTARAN",
        "skipSilence" to "Lewati bagian hening",
        "skipSilenceHint" to "Melewati bagian sunyi di dalam lagu. Biarkan mati untuk pemutaran normal tanpa jeda.",
        "equalizer" to "Equalizer", "equalizerHint" to "Memakai equalizer bawaan HP.",
        "library" to "PUSTAKA",
        "hideShort" to "Sembunyikan klip pendek",
        "hideShortHint" to "Menyembunyikan nada dering, suara notifikasi, dan rekaman suara yang lebih pendek dari ini.",
        "off" to "Mati", "on" to "Aktif",
        "librarySummary" to "%d lagu di HP ini",
        "rescanHint" to "Graxear mencari musik di seluruh HP, termasuk kartu SD.",
        "about" to "TENTANG", "version" to "Versi %s",
        "aboutHint" to "Pemutar musik gratis dan open source (Lisensi MIT). Memakai AndroidX Media3, Jetpack Compose, dan Coil (Apache License 2.0).",
        "discordNote" to "Status Discord “Listening to” ada di versi Windows.",
        "eqEnable" to "Equalizer aktif", "eqPresets" to "PRESET", "eqBands" to "BAND", "eqCustom" to "Kustom", "eqReset" to "Reset",
        "eqUnavailable" to "Equalizer HP ini sedang tidak tersedia. Putar lagu dulu, lalu coba lagi.",
    )
}
