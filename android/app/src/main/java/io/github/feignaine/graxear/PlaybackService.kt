package io.github.feignaine.graxear

import android.app.PendingIntent
import android.content.Intent
import android.content.SharedPreferences
import android.media.AudioManager
import android.media.audiofx.Equalizer
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import androidx.media3.common.AudioAttributes
import androidx.media3.common.C
import androidx.media3.common.MediaItem
import androidx.media3.common.PlaybackException
import androidx.media3.common.Player
import androidx.media3.common.Timeline
import androidx.media3.common.util.UnstableApi
import androidx.media3.datasource.DefaultDataSource
import androidx.media3.datasource.DefaultHttpDataSource
import androidx.media3.datasource.HttpDataSource
import androidx.media3.datasource.ResolvingDataSource
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.exoplayer.source.DefaultMediaSourceFactory
import androidx.media3.exoplayer.source.ShuffleOrder
import androidx.media3.common.MediaMetadata
import androidx.media3.session.DefaultMediaNotificationProvider
import androidx.media3.session.MediaSession
import androidx.media3.session.MediaSessionService
import com.google.common.util.concurrent.Futures
import com.google.common.util.concurrent.ListenableFuture

/** The sleep timer fades the music out over this long before pausing. */
private const val SleepFadeMs = 15_000L

/**
 * Plays music in the background, with controls in the notification, on the lock screen, on Bluetooth
 * devices and in Android Auto-style controllers. Settings come from the shared preferences the app writes.
 */
@androidx.annotation.OptIn(UnstableApi::class)
class PlaybackService : MediaSessionService() {
    private var session: MediaSession? = null
    private lateinit var player: ExoPlayer
    private var newPlaylist = false
    private lateinit var prefs: SharedPreferences
    private var equalizer: Equalizer? = null
    private var appliedPreset = Int.MIN_VALUE

    private lateinit var audioManager: AudioManager
    private val handler = Handler(Looper.getMainLooper())
    private var sharingWithCall = false
    private var lastCallSeen = 0L
    private var focusLostAt = 0L
    private var retriedLink: String? = null
    private var retries = 0
    private val callCheck = object : Runnable {
        override fun run() {
            checkCall()
            if (prefs.getBoolean(Keys.PLAY_IN_CALLS, false)) handler.postDelayed(this, 1000)
        }
    }

    private val prefsListener = SharedPreferences.OnSharedPreferenceChangeListener { _, key ->
        when (key) {
            Keys.SKIP_SILENCE -> applySkipSilence()
            Keys.PLAY_IN_CALLS -> watchCalls()
            Keys.EQ_ENABLED, Keys.EQ_PRESET, Keys.EQ_LEVELS -> applyEqualizer()
            Keys.SLEEP_AT -> applySleep()
        }
    }

    override fun onCreate() {
        super.onCreate()
        prefs = getSharedPreferences(Keys.PREFS, MODE_PRIVATE)
        audioManager = getSystemService(AudioManager::class.java)
        // Streams (music server, radio): a clear user agent, and redirects between http and https are followed.
        // The user agent is a default header so YouTube streams can send their own.
        val http = DefaultHttpDataSource.Factory()
            .setDefaultRequestProperties(mapOf("User-Agent" to "Graxify/${BuildConfig.VERSION_NAME} (Android; +$ProjectUrl)"))
            .setAllowCrossProtocolRedirects(true)
            .setConnectTimeoutMs(15000)
            .setReadTimeoutMs(20000)
        // YouTube Music songs ("ytm:<id>") get their stream link only when they are about to play.
        val sources = ResolvingDataSource.Factory(DefaultDataSource.Factory(this, http)) { spec ->
            if (spec.uri.scheme == YouTubeScheme) YouTube.resolve(spec, youTubeKbps()) else spec
        }
        player = ExoPlayer.Builder(this)
            // Songs saved for offline listening play from the phone.
            .setMediaSourceFactory(DefaultMediaSourceFactory(Offline.playerSources(this, sources)))
            .setAudioAttributes(musicAttributes(C.USAGE_MEDIA), /* handleAudioFocus = */ true)
            .setHandleAudioBecomingNoisy(true) // pause when headphones are unplugged
            .setWakeMode(C.WAKE_MODE_NETWORK) // keeps Wi-Fi awake while streaming with the screen off
            .build()
        player.addListener(object : Player.Listener {
            override fun onAudioSessionIdChanged(audioSessionId: Int) = attachEqualizer(audioSessionId)

            override fun onPlayWhenReadyChanged(playWhenReady: Boolean, reason: Int) {
                val lost = !playWhenReady && reason == Player.PLAY_WHEN_READY_CHANGE_REASON_AUDIO_FOCUS_LOSS
                focusLostAt = if (lost) SystemClock.elapsedRealtime() else 0L
                // The sleep timer's "end of this song" has paused the music: the timer is done.
                if (!playWhenReady && reason == Player.PLAY_WHEN_READY_CHANGE_REASON_END_OF_MEDIA_ITEM &&
                    prefs.getLong(Keys.SLEEP_AT, 0L) == -1L) {
                    prefs.edit().putLong(Keys.SLEEP_AT, 0L).apply()
                }
            }

            override fun onMediaItemTransition(mediaItem: MediaItem?, reason: Int) {
                retriedLink = null
            }

            // A YouTube link expired or was refused: get a new one once and carry on where it stopped.
            override fun onPlayerError(error: PlaybackException) {
                val uri = player.currentMediaItem?.localConfiguration?.uri ?: return
                if (uri.scheme != YouTubeScheme) return
                val id = uri.schemeSpecificPart
                // A refused link (or "not a bot" while getting one): a new link first, then the other way to YouTube.
                val code = (error.cause as? HttpDataSource.InvalidResponseCodeException)?.responseCode
                val refused = code in listOf(403, 410, 429) || error.cause is java.io.IOException ||
                    error.errorCode == PlaybackException.ERROR_CODE_IO_UNSPECIFIED
                if (!refused) return
                if (retriedLink != id) {
                    retriedLink = id
                    retries = 0
                }
                if (retries >= 2) return
                retries++
                YouTube.forget(id, switchWay = retries == 2)
                player.prepare()
                player.play()
            }

            override fun onShuffleModeEnabledChanged(shuffleModeEnabled: Boolean) {
                if (shuffleModeEnabled) shuffleFromCurrent()
            }

            override fun onTimelineChanged(timeline: Timeline, reason: Int) {
                if (!newPlaylist || reason != Player.TIMELINE_CHANGE_REASON_PLAYLIST_CHANGED) return
                newPlaylist = false
                if (player.shuffleModeEnabled) shuffleFromCurrent()
            }
        })

        val launch = packageManager.getLaunchIntentForPackage(packageName) ?: Intent(this, MainActivity::class.java)
        val openApp = PendingIntent.getActivity(
            this, 0, launch, PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
        )
        session = MediaSession.Builder(this, player)
            .setSessionActivity(openApp)
            .setCallback(object : MediaSession.Callback {
                override fun onSetMediaItems(
                    mediaSession: MediaSession,
                    controller: MediaSession.ControllerInfo,
                    mediaItems: MutableList<MediaItem>,
                    startIndex: Int,
                    startPositionMs: Long,
                ): ListenableFuture<MediaSession.MediaItemsWithStartPosition> {
                    newPlaylist = true
                    return super.onSetMediaItems(mediaSession, controller, mediaItems, startIndex, startPositionMs)
                }

                override fun onAddMediaItems(
                    mediaSession: MediaSession,
                    controller: MediaSession.ControllerInfo,
                    mediaItems: MutableList<MediaItem>,
                ): ListenableFuture<MutableList<MediaItem>> {
                    val resolved = mediaItems.map { item ->
                        val uri = item.requestMetadata.mediaUri ?: item.localConfiguration?.uri
                        if (uri == null) item else item.buildUpon().setUri(uri).build()
                    }.toMutableList()
                    return Futures.immediateFuture(resolved)
                }
            })
            .build()

        // Radio: until a station sends the song title, the notification shows the station's name.
        setMediaNotificationProvider(object : DefaultMediaNotificationProvider(this) {
            override fun getNotificationContentTitle(metadata: MediaMetadata): CharSequence? =
                metadata.title ?: metadata.displayTitle ?: metadata.station
        })

        prefs.registerOnSharedPreferenceChangeListener(prefsListener)
        applySkipSilence()
        watchCalls()
        attachEqualizer(player.audioSessionId)
        applySleep()
    }

    // ── Sleep timer ──
    private val sleepCheck = object : Runnable {
        override fun run() = applySleep()
    }

    /** Pauses at the chosen time, fading out over the last [SleepFadeMs]; or at the end of the current song. */
    private fun applySleep() {
        handler.removeCallbacks(sleepCheck)
        val at = prefs.getLong(Keys.SLEEP_AT, 0L)
        player.pauseAtEndOfMediaItems = at == -1L
        if (at <= 0L) {
            if (player.volume < 1f) player.volume = 1f
            return
        }
        val left = at - System.currentTimeMillis()
        if (left <= 0L) {
            player.pause()
            player.volume = 1f
            prefs.edit().putLong(Keys.SLEEP_AT, 0L).apply()
            return
        }
        if (left <= SleepFadeMs) {
            player.volume = (left.toFloat() / SleepFadeMs).coerceIn(0.05f, 1f)
            handler.postDelayed(sleepCheck, 250)
        } else {
            if (player.volume < 1f) player.volume = 1f
            handler.postDelayed(sleepCheck, left - SleepFadeMs)
        }
    }

    /** The current song first, then all others in random order. Otherwise songs "before" it would never play. */
    private fun shuffleFromCurrent() {
        val count = player.mediaItemCount
        if (count < 2) return
        val current = player.currentMediaItemIndex
        val order = intArrayOf(current) + (0 until count).filter { it != current }.shuffled()
        player.setShuffleOrder(ShuffleOrder.DefaultShuffleOrder(order, System.nanoTime()))
    }

    override fun onGetSession(controllerInfo: MediaSession.ControllerInfo): MediaSession? = session

    // Swiping the app away keeps the music going; it only stops if nothing is playing.
    override fun onTaskRemoved(rootIntent: Intent?) {
        val p = session?.player
        if (p == null || !p.playWhenReady || p.mediaItemCount == 0 || p.playbackState == Player.STATE_ENDED) stopSelf()
    }

    override fun onDestroy() {
        prefs.unregisterOnSharedPreferenceChangeListener(prefsListener)
        handler.removeCallbacksAndMessages(null)
        equalizer?.release()
        equalizer = null
        session?.run {
            player.release()
            release()
        }
        session = null
        super.onDestroy()
    }

    /** YouTube audio quality: the best on Wi-Fi, up to the "mobile data" bit rate otherwise. */
    private fun youTubeKbps(): Int {
        val metered = try {
            getSystemService(android.net.ConnectivityManager::class.java).isActiveNetworkMetered
        } catch (e: Exception) {
            false
        }
        return if (metered) prefs.getInt(Keys.MOBILE_BITRATE, 192) else 0
    }

    private fun musicAttributes(usage: Int) =
        AudioAttributes.Builder().setUsage(usage).setContentType(C.AUDIO_CONTENT_TYPE_MUSIC).build()

    private fun watchCalls() {
        handler.removeCallbacks(callCheck)
        callCheck.run()
    }

    /**
     * "Keep playing during calls": a call in an app such as Discord or WhatsApp takes the audio focus, which
     * pauses music. While such a call runs, Graxify plays without audio focus. Outside calls (and in normal phone
     * calls, where Android silences music anyway) other apps pause it as usual.
     */
    private fun checkCall() {
        val now = SystemClock.elapsedRealtime()
        val enabled = prefs.getBoolean(Keys.PLAY_IN_CALLS, false)
        val mode = audioManager.mode
        val inCall = enabled && mode == AudioManager.MODE_IN_COMMUNICATION
        if (inCall) lastCallSeen = now
        if (inCall && !sharingWithCall) {
            sharingWithCall = true
            // The call may have paused the music just before it was noticed (or while the phone was ringing).
            val pausedByCall = focusLostAt != 0L && now - focusLostAt < 60_000
            // Android can mute "media" sound for calls, so the music is not labelled as such here.
            player.setAudioAttributes(musicAttributes(C.USAGE_UNKNOWN), /* handleAudioFocus = */ false)
            if (pausedByCall) player.play()
        } else if (sharingWithCall && !inCall &&
            // Call apps can leave the call mode for a moment; taking the focus back then would disturb the call.
            (!enabled || mode == AudioManager.MODE_IN_CALL || now - lastCallSeen > 5_000)
        ) {
            sharingWithCall = false
            player.setAudioAttributes(musicAttributes(C.USAGE_MEDIA), /* handleAudioFocus = */ true)
        }
    }

    private fun applySkipSilence() {
        player.skipSilenceEnabled = prefs.getBoolean(Keys.SKIP_SILENCE, false)
    }

    private fun attachEqualizer(audioSessionId: Int) {
        equalizer?.release()
        equalizer = null
        appliedPreset = Int.MIN_VALUE
        if (audioSessionId != C.AUDIO_SESSION_ID_UNSET && audioSessionId != 0) {
            equalizer = try {
                Equalizer(0, audioSessionId)
            } catch (e: Exception) {
                null
            }
        }
        publishEqualizerInfo()
        applyEqualizer()
    }

    // Tells the app which bands and presets this phone's equalizer has.
    private fun publishEqualizerInfo() {
        val eq = equalizer
        val info = if (eq == null) "" else try {
            val range = eq.bandLevelRange
            val bands = (0 until eq.numberOfBands).map { eq.getCenterFreq(it.toShort()) / 1000 }
            val presets = (0 until eq.numberOfPresets).map {
                eq.getPresetName(it.toShort()).replace(";", " ").replace("|", " ")
            }
            "${range[0]},${range[1]}|${bands.joinToString(",")}|${presets.joinToString(";")}"
        } catch (e: Exception) {
            ""
        }
        prefs.edit().putString(Keys.EQ_INFO, info).apply()
    }

    private fun applyEqualizer() {
        val eq = equalizer ?: return
        try {
            val preset = prefs.getInt(Keys.EQ_PRESET, -1)
            if (preset >= 0 && preset < eq.numberOfPresets) {
                if (preset != appliedPreset) {
                    eq.usePreset(preset.toShort())
                    appliedPreset = preset
                    // Show the preset's band levels on the sliders.
                    val levels = (0 until eq.numberOfBands).map { eq.getBandLevel(it.toShort()).toInt() }
                    prefs.edit().putString(Keys.EQ_LEVELS, levels.joinToString(",")).apply()
                }
            } else {
                appliedPreset = -1
                val range = eq.bandLevelRange
                parseLevels(prefs.getString(Keys.EQ_LEVELS, "")).forEachIndexed { band, level ->
                    if (band < eq.numberOfBands) {
                        eq.setBandLevel(band.toShort(), level.coerceIn(range[0].toInt(), range[1].toInt()).toShort())
                    }
                }
            }
            eq.setEnabled(prefs.getBoolean(Keys.EQ_ENABLED, false))
        } catch (e: Exception) {
            // Some phones refuse equalizer changes while another app owns the audio effects.
        }
    }
}
