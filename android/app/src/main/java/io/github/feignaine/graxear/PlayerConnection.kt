package io.github.feignaine.graxear

import android.content.ComponentName
import android.content.Context
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.ContextCompat
import android.net.Uri
import androidx.media3.common.MediaItem
import androidx.media3.common.MediaMetadata
import androidx.media3.common.PlaybackException
import androidx.media3.common.Player
import androidx.media3.session.MediaController
import androidx.media3.session.SessionToken
import com.google.common.util.concurrent.ListenableFuture
import kotlin.random.Random

const val RadioPrefix = "radio:"

/** Takes over the player's buttons and song choices (while in a Jam, they act on the shared queue). */
interface PlayerOverride {
    fun play(songs: List<Song>, start: Int, shuffled: Boolean)
    fun add(songs: List<Song>, next: Boolean)
    fun togglePlay()
    fun next()
    fun previous()
    fun seekTo(positionMs: Long)
}

/** The app's remote control for [PlaybackService], with the player state as Compose state. */
class PlayerConnection(private val context: Context) {
    private var future: ListenableFuture<MediaController>? = null
    private var controller: MediaController? = null

    var current by mutableStateOf<MediaItem?>(null)
        private set
    var isPlaying by mutableStateOf(false)
        private set
    var shuffle by mutableStateOf(false)
        private set
    var repeatMode by mutableIntStateOf(Player.REPEAT_MODE_OFF)
        private set
    var queue by mutableStateOf<List<MediaItem>>(emptyList())
        private set
    var queueIndex by mutableIntStateOf(0)
        private set
    /** False when nothing comes after the playing song (the end of the queue, repeat off). */
    var hasNext by mutableStateOf(false)
        private set
    /** What is playing now, including song titles sent by radio stations while they play. */
    var metadata by mutableStateOf(MediaMetadata.EMPTY)
        private set
    /** Whether the player wants to play (it may still be loading); false when paused. */
    var playWhenReady by mutableStateOf(false)
        private set
    var playbackState by mutableIntStateOf(Player.STATE_IDLE)
        private set

    var override: PlayerOverride? = null

    /** True while an internet radio station plays (no seeking, no length). */
    val isRadio: Boolean get() = current?.mediaId?.startsWith(RadioPrefix) == true

    var onError: ((String) -> Unit)? = null

    private val listener = object : Player.Listener {
        override fun onEvents(player: Player, events: Player.Events) = sync()

        override fun onPlayerError(error: PlaybackException) {
            val cause = error.cause
            onError?.invoke(cause?.message?.takeIf { it.isNotBlank() } ?: error.errorCodeName)
        }
    }

    val position: Long get() = controller?.currentPosition ?: 0L
    val duration: Long get() = controller?.duration?.takeIf { it > 0 } ?: 0L

    fun connect() {
        if (future != null) return
        val token = SessionToken(context, ComponentName(context, PlaybackService::class.java))
        val pending = MediaController.Builder(context, token).buildAsync()
        future = pending
        pending.addListener({
            try {
                val c = pending.get()
                c.addListener(listener)
                controller = c
                sync()
            } catch (e: Exception) {
                future = null
            }
        }, ContextCompat.getMainExecutor(context))
    }

    fun disconnect() {
        controller?.removeListener(listener)
        controller = null
        future?.let { MediaController.releaseFuture(it) }
        future = null
    }

    private fun sync() {
        val c = controller ?: return
        current = c.currentMediaItem
        isPlaying = c.isPlaying
        shuffle = c.shuffleModeEnabled
        repeatMode = c.repeatMode
        queue = (0 until c.mediaItemCount).map { c.getMediaItemAt(it) }
        queueIndex = c.currentMediaItemIndex
        hasNext = c.nextMediaItemIndex != androidx.media3.common.C.INDEX_UNSET
        metadata = c.mediaMetadata
        playWhenReady = c.playWhenReady
        playbackState = c.playbackState
    }

    fun playStation(station: Station) {
        val c = controller ?: return
        val uri = Uri.parse(station.url)
        val item = MediaItem.Builder()
            .setMediaId(RadioPrefix + station.id)
            .setUri(uri)
            .setRequestMetadata(MediaItem.RequestMetadata.Builder().setMediaUri(uri).build())
            .setMediaMetadata(
                MediaMetadata.Builder()
                    // No title here, so the song title the station sends shows up; the notification falls back to the station.
                    .setStation(station.name)
                    .setArtist(station.name)
                    .setDisplayTitle(station.name)
                    .setArtworkUri(station.favicon.takeIf { it.startsWith("http") }?.let { Uri.parse(it) })
                    .setIsPlayable(true)
                    .setIsBrowsable(false)
                    .build()
            )
            .build()
        c.setMediaItem(item)
        c.prepare()
        c.play()
    }

    fun play(songs: List<Song>, start: Int = 0, shuffled: Boolean = false) {
        override?.let { return it.play(songs, start, shuffled) }
        val c = controller ?: return
        if (songs.isEmpty()) return
        // Playing an album or song keeps the shuffle button as the user set it; only "Shuffle" turns it on.
        if (shuffled) c.shuffleModeEnabled = true
        val index = if (shuffled) Random.nextInt(songs.size) else start.coerceIn(songs.indices)
        c.setMediaItems(songs.map { it.toMediaItem() }, index, 0L)
        c.prepare()
        c.play()
    }

    fun playNext(songs: List<Song>) {
        override?.let { return it.add(songs, next = true) }
        val c = controller ?: return
        if (c.mediaItemCount == 0) return play(songs)
        c.addMediaItems(c.currentMediaItemIndex + 1, songs.map { it.toMediaItem() })
    }

    fun addToQueue(songs: List<Song>) {
        override?.let { return it.add(songs, next = false) }
        val c = controller ?: return
        if (c.mediaItemCount == 0) return play(songs)
        c.addMediaItems(songs.map { it.toMediaItem() })
    }

    /** Replaces everything after the playing song. */
    fun replaceUpcoming(songs: List<Song>) {
        val c = controller ?: return
        if (c.mediaItemCount == 0) return play(songs)
        val next = c.currentMediaItemIndex + 1
        if (next < c.mediaItemCount) c.removeMediaItems(next, c.mediaItemCount)
        c.addMediaItems(songs.map { it.toMediaItem() })
    }

    fun togglePlay() {
        override?.let { return it.togglePlay() }
        val c = controller ?: return
        if (c.isPlaying) {
            c.pause()
            return
        }
        if (c.playbackState == Player.STATE_IDLE) c.prepare()
        if (c.playbackState == Player.STATE_ENDED) c.seekToDefaultPosition(0)
        c.play()
    }

    fun next() = override?.next() ?: controller?.seekToNext() ?: Unit
    fun previous() = override?.previous() ?: controller?.seekToPrevious() ?: Unit
    fun seekTo(positionMs: Long) = override?.seekTo(positionMs) ?: controller?.seekTo(positionMs) ?: Unit

    // ── Used by the Jam to follow the shared clock, past the override ──

    /** Plays only this song, from [positionMs], playing or paused. Repeat and shuffle are turned off. */
    fun playOnly(song: Song, positionMs: Long, play: Boolean) {
        val c = controller ?: return
        c.shuffleModeEnabled = false
        c.repeatMode = Player.REPEAT_MODE_OFF
        c.setMediaItem(song.toMediaItem(), positionMs.coerceAtLeast(0))
        c.prepare()
        c.playWhenReady = play
    }

    fun playOrPause(play: Boolean) {
        val c = controller ?: return
        if (play && c.playbackState == Player.STATE_IDLE) c.prepare()
        c.playWhenReady = play
    }

    fun seekDirect(positionMs: Long) = controller?.seekTo(positionMs.coerceAtLeast(0)) ?: Unit

    fun stop() {
        val c = controller ?: return
        c.stop()
        c.clearMediaItems()
    }
    fun skipTo(index: Int) = controller?.seekToDefaultPosition(index) ?: Unit
    fun removeAt(index: Int) = controller?.removeMediaItem(index) ?: Unit

    fun toggleShuffle() {
        val c = controller ?: return
        c.shuffleModeEnabled = !c.shuffleModeEnabled
    }

    fun cycleRepeat() {
        val c = controller ?: return
        c.repeatMode = when (c.repeatMode) {
            Player.REPEAT_MODE_OFF -> Player.REPEAT_MODE_ALL
            Player.REPEAT_MODE_ALL -> Player.REPEAT_MODE_ONE
            else -> Player.REPEAT_MODE_OFF
        }
    }
}
