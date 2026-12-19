package io.github.feignaine.graxear

import android.content.ContentUris
import android.content.Context
import android.net.Uri
import android.provider.MediaStore
import androidx.media3.common.MediaItem
import androidx.media3.common.MediaMetadata

/** Album artist used when an album has songs by several artists and no album-artist tag. */
const val VARIOUS = "\u0000various"

/** Paths of songs on the music server start with this. */
const val RemotePrefix = "subsonic:"

private val AlbumArtBase: Uri = Uri.parse("content://media/external/audio/albumart")

data class Song(
    val id: Long,
    val title: String,
    val artist: String,
    val album: String,
    val albumArtist: String,
    val albumId: Long,
    val durationMs: Long,
    val track: Int,
    val disc: Int,
    val year: Int,
    val mime: String,
    val path: String,
    /** Songs from a music server: their cover-art ID and the server's own album ID. */
    val coverId: String? = null,
    val serverAlbumKey: String? = null,
    /** The name of the file on the server, when it tells. */
    val serverFile: String? = null,
) {
    /** True for a song streamed from the music server rather than stored on the phone. */
    val remote: Boolean get() = path.startsWith(RemotePrefix)

    /** True for a song streamed from YouTube Music. */
    val youtube: Boolean get() = path.startsWith(YouTubePrefix)

    /** True for a song streamed from Audius. */
    val audius: Boolean get() = path.startsWith(AudiusPrefix)

    /** True for a song streamed from Jamendo. */
    val jamendo: Boolean get() = path.startsWith(JamendoPrefix)

    /** True for a song from an online catalog (YouTube Music, Audius, Jamendo), kept by the app rather than scanned. */
    val online: Boolean get() = youtube || audius || jamendo

    /** True for a file on this phone. */
    val local: Boolean get() = !remote && !online

    /** "01 - Song.flac" */
    val fileName: String? get() = if (online) null else if (remote) serverFile else path.substringAfterLast('/').ifEmpty { null }

    val uri: Uri
        get() = if (youtube) {
            Uri.fromParts(YouTubeScheme, path.removePrefix(YouTubePrefix), null)
        } else if (audius) {
            Uri.parse(Audius.streamUrl(path.removePrefix(AudiusPrefix)))
        } else if (jamendo) {
            Uri.parse(Jamendo.streamUrl(path.removePrefix(JamendoPrefix)))
        } else if (remote) {
            Uri.parse(ServerLinks.config?.streamUrl(path.removePrefix(RemotePrefix), ServerLinks.maxBitRate) ?: "about:blank")
        } else {
            ContentUris.withAppendedId(MediaStore.Audio.Media.EXTERNAL_CONTENT_URI, id)
        }

    val artworkUri: Uri?
        get() = if (online) {
            coverId?.let { Uri.parse(it) }
        } else if (remote) {
            val cover = coverId
            val config = ServerLinks.config
            if (cover == null || config == null) null else Uri.parse(config.coverUrl(cover))
        } else {
            ContentUris.withAppendedId(AlbumArtBase, albumId)
        }

    fun toMediaItem(): MediaItem = MediaItem.Builder()
        .setMediaId(id.toString())
        .setUri(uri)
        // The URI does not travel from the app to the playback service by itself; the service reads it from here.
        .setRequestMetadata(MediaItem.RequestMetadata.Builder().setMediaUri(uri).build())
        .setMediaMetadata(
            MediaMetadata.Builder()
                .setTitle(title)
                .setArtist(artist.ifEmpty { null })
                .setAlbumTitle(album.ifEmpty { null })
                .setAlbumArtist(albumArtist.ifEmpty { null })
                .setArtworkUri(artworkUri)
                .setDurationMs(durationMs.takeIf { it > 0 })
                .setIsPlayable(true)
                .setIsBrowsable(false)
                .build()
        )
        .build()
}

data class Album(
    val id: Long,
    val title: String,
    val artist: String,
    val year: Int,
    val songs: List<Song>,
) {
    val artworkUri: Uri? get() = songs.firstNotNullOfOrNull { it.artworkUri }
    val remote: Boolean get() = songs.all { it.remote }
    val durationMs: Long get() = songs.sumOf { it.durationMs }
}

data class Artist(val name: String, val albums: List<Album>) {
    val songs: List<Song> get() = albums.flatMap { it.songs }
    val songCount: Int get() = albums.sumOf { it.songs.size }
}

class Library(val songs: List<Song>) {
    val byId: Map<Long, Song> = songs.associateBy { it.id }
    val byPath: Map<String, Song> = songs.associateBy { it.path }
    val songsByTitle: List<Song> = songs.sortedWith(compareBy(String.CASE_INSENSITIVE_ORDER, Song::title))
    val albums: List<Album>
    val albumById: Map<Long, Album>
    val artists: List<Artist>

    init {
        albums = songs.groupBy { it.albumId }.map { (id, list) ->
            val sorted = list.sortedWith(compareBy<Song>({ it.disc }, { it.track }, { it.title.lowercase() }))
            val tagged = sorted.map { it.albumArtist }.firstOrNull { it.isNotEmpty() }
            val performers = sorted.map { it.artist }.filter { it.isNotEmpty() }.distinct()
            val artist = tagged ?: when (performers.size) {
                0 -> ""
                1 -> performers[0]
                else -> VARIOUS
            }
            Album(id, sorted.first().album, artist, sorted.maxOf { it.year }, sorted)
        }.sortedWith(compareBy(String.CASE_INSENSITIVE_ORDER, Album::title))
        albumById = albums.associateBy { it.id }
        artists = albums.groupBy { it.artist }
            .map { (name, list) -> Artist(name, list.sortedWith(compareByDescending<Album> { it.year }.thenBy { it.title.lowercase() })) }
            .sortedWith(compareBy(String.CASE_INSENSITIVE_ORDER, Artist::name))
    }

    fun albumOf(song: Song): Album? = albumById[song.albumId]

    fun artist(name: String): Artist? = artists.firstOrNull { it.name == name }

    companion object {
        val Empty = Library(emptyList())
    }
}

/** Reads every music file Android knows about (internal storage and SD cards). */
object MediaStoreScanner {
    @Suppress("DEPRECATION")
    fun load(context: Context): List<Song> {
        val columns = arrayOf(
            MediaStore.Audio.Media._ID,
            MediaStore.Audio.Media.TITLE,
            MediaStore.Audio.Media.ARTIST,
            MediaStore.Audio.Media.ALBUM,
            MediaStore.Audio.Media.ALBUM_ID,
            MediaStore.Audio.Media.DURATION,
            MediaStore.Audio.Media.TRACK,
            MediaStore.Audio.Media.YEAR,
            MediaStore.Audio.Media.MIME_TYPE,
            MediaStore.Audio.Media.DATA,
            MediaStore.Audio.Media.DISPLAY_NAME,
        )
        val songs = ArrayList<Song>()
        context.contentResolver.query(
            MediaStore.Audio.Media.EXTERNAL_CONTENT_URI,
            columns,
            "${MediaStore.Audio.Media.IS_MUSIC} != 0",
            null,
            null,
        )?.use { cursor ->
            val iId = cursor.getColumnIndexOrThrow(MediaStore.Audio.Media._ID)
            val iTitle = cursor.getColumnIndexOrThrow(MediaStore.Audio.Media.TITLE)
            val iArtist = cursor.getColumnIndexOrThrow(MediaStore.Audio.Media.ARTIST)
            val iAlbum = cursor.getColumnIndexOrThrow(MediaStore.Audio.Media.ALBUM)
            val iAlbumId = cursor.getColumnIndexOrThrow(MediaStore.Audio.Media.ALBUM_ID)
            val iDuration = cursor.getColumnIndexOrThrow(MediaStore.Audio.Media.DURATION)
            val iTrack = cursor.getColumnIndexOrThrow(MediaStore.Audio.Media.TRACK)
            val iYear = cursor.getColumnIndexOrThrow(MediaStore.Audio.Media.YEAR)
            val iMime = cursor.getColumnIndexOrThrow(MediaStore.Audio.Media.MIME_TYPE)
            val iData = cursor.getColumnIndexOrThrow(MediaStore.Audio.Media.DATA)
            val iName = cursor.getColumnIndexOrThrow(MediaStore.Audio.Media.DISPLAY_NAME)
            val iAlbumArtist = cursor.getColumnIndex("album_artist")
            while (cursor.moveToNext()) {
                val id = cursor.getLong(iId)
                val path = cursor.getString(iData) ?: ""
                val fileName = cursor.getString(iName) ?: path.substringAfterLast('/')
                val rawTrack = cursor.getInt(iTrack)
                songs += Song(
                    id = id,
                    title = clean(cursor.getString(iTitle)).ifEmpty { fileName.substringBeforeLast('.') },
                    artist = clean(cursor.getString(iArtist)),
                    album = clean(cursor.getString(iAlbum)),
                    albumArtist = if (iAlbumArtist >= 0) clean(cursor.getString(iAlbumArtist)) else "",
                    albumId = cursor.getLong(iAlbumId),
                    durationMs = cursor.getLong(iDuration),
                    track = rawTrack % 1000,
                    disc = rawTrack / 1000,
                    year = cursor.getInt(iYear),
                    mime = cursor.getString(iMime) ?: "",
                    path = path.ifEmpty { "id:$id" },
                )
            }
        }
        return songs
    }

    private fun clean(value: String?): String =
        if (value.isNullOrBlank() || value == "<unknown>") "" else value.trim()
}
