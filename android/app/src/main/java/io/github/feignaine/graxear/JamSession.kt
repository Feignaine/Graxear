package io.github.feignaine.graxear

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.media3.common.Player
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import kotlin.math.abs

/**
 * Being in a Jam: listening together with friends. The server keeps one shared queue and a clock
 * ("song X, at second Y, playing or paused"); this phone plays the song itself and follows the clock.
 * While in a Jam the player's buttons and song choices act on the shared queue.
 */
class JamSession(private val app: AppState, private val scope: CoroutineScope) : PlayerOverride {
    var code by mutableStateOf<String?>(null)
        private set
    var snapshot by mutableStateOf<JamSnapshot?>(null)
        private set
    /** "connecting", "connected" or "reconnecting". */
    var status by mutableStateOf("")
        private set
    var isHost by mutableStateOf(false)
        private set
    /** Set while a Jam is being started. */
    var starting by mutableStateOf(false)
        private set

    val active: Boolean get() = code != null
    val canControl: Boolean get() = isHost || snapshot?.guestsControl != false
    val inviteLink: String get() = JamInviteBase + (code ?: "")

    private var client: JamClient? = null
    private var syncJob: Job? = null
    private var watchJob: Job? = null
    private var playingKey = -1L
    private var quietUntil = 0L
    private var retryAt = 0L
    /** Until then, player changes are ours (following the Jam), not the user's. */
    private var applyingUntil = 0L
    private var expectPlaying = false
    private var endedSent = -1L
    private var autoplayFor = -1L
    private var wasReconnecting = false

    private val player get() = app.player
    private fun t(key: String) = app.t(key)

    // ── Starting, joining, leaving ──

    fun start() {
        val name = app.store.jamName.trim()
        if (name.isEmpty()) return app.toast(t("jamNeedName"))
        if (active || starting) return
        starting = true
        scope.launch {
            try {
                val newCode = withContext(Dispatchers.IO) { JamClient.create(app.store.jamMember, name) }
                open(newCode)
            } catch (e: kotlinx.coroutines.CancellationException) {
                throw e
            } catch (e: Exception) {
                app.toast(t("jamOffline"))
            } finally {
                starting = false
            }
        }
    }

    /** Joins with a code or an invite link. */
    fun join(text: String) {
        if (app.store.jamName.isBlank()) return app.toast(t("jamNeedName"))
        val found = JamCodes.from(text) ?: return app.toast(t("jamBadCode"))
        if (active) leave()
        open(found)
    }

    private fun open(newCode: String) {
        code = newCode
        snapshot = null
        isHost = false
        playingKey = -1
        endedSent = -1
        autoplayFor = -1
        wasReconnecting = false
        player.override = this
        client = JamClient(newCode, app.store.jamMember, app.store.jamName.trim(), ::handle, ::handleStatus).also { it.connect() }
        syncJob = scope.launch {
            while (isActive) {
                follow()
                delay(1000)
            }
        }
        // Pausing or playing from the notification or headphones, and the song finishing.
        watchJob = scope.launch {
            snapshotFlow { Triple(player.playWhenReady, player.playbackState, player.current?.mediaId) }.collect { watchPlayer() }
        }
    }

    fun leave() = close(null)

    fun end() {
        if (!isHost) return
        send("end")
        close(null)
    }

    private fun close(message: String?) {
        if (!active) return
        client?.close()
        client = null
        syncJob?.cancel()
        watchJob?.cancel()
        code = null
        snapshot = null
        status = ""
        isHost = false
        playingKey = -1
        player.override = null
        if (message != null) app.toast(message)
    }

    /** The app is closing: let go of the connection without a message. */
    fun shutDown() = close(null)

    // ── Messages from the server ──

    private fun handle(message: JSONObject) {
        if (!active) return
        when (message.optString("type")) {
            "welcome" -> isHost = message.optBoolean("host")
            "state" -> {
                snapshot = JamSnapshot.parse(message)
                follow()
                autoplay()
            }
            "added" -> {
                val name = message.optString("name")
                val count = message.optInt("count", 1)
                if (name != app.store.jamName.trim() || count > 1) {
                    app.toast(if (count > 1) t("jamAddedMany").format(name, count) else t("jamAdded").format(name, message.optString("title")))
                }
            }
            "joined" -> message.optString("name").takeIf { it != app.store.jamName.trim() }?.let { app.toast(t("jamJoined").format(it)) }
            "left" -> app.toast(t("jamLeft").format(message.optString("name")))
            "kicked" -> close(t("jamKicked"))
            "jam-ended" -> close(t("jamEnded"))
            "error" -> when (message.optString("code")) {
                "no-jam" -> close(t("jamNoJam"))
                "full" -> close(t("jamFull"))
                "queue-full" -> app.toast(t("jamQueueFull"))
            }
        }
    }

    private fun handleStatus(value: String) {
        if (!active) return
        if (value.startsWith("closed:")) {
            close(
                when (value.removePrefix("closed:")) {
                    "no-jam" -> t("jamNoJam")
                    "full" -> t("jamFull")
                    "kicked" -> t("jamKicked")
                    "replaced" -> t("jamReplaced")
                    else -> t("jamEnded")
                }
            )
            return
        }
        if (value == "connected" && wasReconnecting) app.toast(t("jamConnected"))
        wasReconnecting = value == "reconnecting"
        status = value
    }

    private fun send(type: String, fill: JSONObject.() -> Unit = {}) {
        client?.send(JSONObject().put("type", type).apply(fill))
    }

    // ── Following the shared clock ──

    private fun mark(play: Boolean) {
        expectPlaying = play
        applyingUntil = System.currentTimeMillis() + 1500
    }

    private fun follow() {
        val s = snapshot ?: return
        val c = client ?: return
        val song = s.current
        val now = System.currentTimeMillis()
        if (song == null) {
            if (playingKey != -1L) {
                playingKey = -1
                mark(false)
                player.stop()
            }
            return
        }
        val target = s.positionAt(c.serverNow)
        val asSong = song.toSong()
        val mine = player.current?.mediaId == asSong.id.toString()
        val state = player.playbackState
        // Played to the end here, but the Jam went back to an earlier point of the same song.
        val replay = state == Player.STATE_ENDED && s.playing && (song.seconds <= 0 || target < song.seconds - 2)
        val stalled = state == Player.STATE_IDLE && s.playing && now >= retryAt
        if (song.key != playingKey || !mine || replay || stalled) {
            playingKey = song.key
            quietUntil = now + 6000
            retryAt = now + 10_000
            app.seen(listOf(asSong))
            mark(s.playing)
            // Starting takes a moment; begin a little ahead so the song lines up sooner.
            player.playOnly(asSong, ((target + if (s.playing) 1.2 else 0.0) * 1000).toLong(), s.playing)
            return
        }
        if (player.playWhenReady != s.playing && state != Player.STATE_ENDED) {
            mark(s.playing)
            player.playOrPause(s.playing)
        }
        if (state != Player.STATE_READY || now < quietUntil) return
        val drift = player.position / 1000.0 - target
        if (abs(drift) > 1.5) {
            player.seekDirect(((target + if (s.playing) 0.4 else 0.0) * 1000).toLong())
            quietUntil = now + 4000
        }
    }

    private fun watchPlayer() {
        val s = snapshot ?: return
        val song = s.current ?: return
        if (song.key != playingKey || player.current?.mediaId != song.toSong().id.toString()) return
        if (player.playbackState == Player.STATE_ENDED) {
            // Everyone says so; the first report moves the Jam on.
            if (endedSent != song.key) {
                endedSent = song.key
                send("ended") { put("key", song.key) }
            }
            return
        }
        if (System.currentTimeMillis() < applyingUntil || player.playWhenReady == expectPlaying) return
        // Paused or played outside the app (notification, headphones).
        if (canControl) {
            expectPlaying = player.playWhenReady
            send(if (player.playWhenReady) "play" else "pause") { put("pos", player.position / 1000.0) }
        } else {
            app.toast(t("jamNotAllowed"))
            mark(s.playing)
            player.playOrPause(s.playing)
        }
    }

    /** The host's phone keeps the music going: when the last song starts, similar songs are added. */
    private fun autoplay() {
        val s = snapshot ?: return
        val song = s.current ?: return
        if (!isHost || !app.store.autoplay || s.index != s.queue.lastIndex || autoplayFor == song.key) return
        autoplayFor = song.key
        val inJam = s.queue.map { it.videoId }.toSet()
        val titles = s.queue.map { PlaylistImport.simplify(it.title) }.toSet()
        scope.launch {
            try {
                val found = withContext(Dispatchers.IO) { app.similarTo(song.toSong()) }
                val fresh = found.filter { YouTube.idOf(it) !in inJam && PlaylistImport.simplify(it.title) !in titles }.take(10)
                if (fresh.isEmpty() || !active) return@launch
                sendSongs(fresh, next = false)
                app.toast(t("jamAutoplay").format(fresh.size))
            } catch (e: kotlinx.coroutines.CancellationException) {
                throw e
            } catch (e: Exception) {
                autoplayFor = -1
            }
        }
    }

    // ── Changing the Jam ──

    private fun allowed(): Boolean {
        if (canControl) return true
        app.toast(t("jamNotAllowed"))
        return false
    }

    private fun sendSongs(songs: List<Song>, next: Boolean) {
        songs.mapNotNull(::jamSongJson).chunked(100).forEach { chunk ->
            send("add") {
                put("songs", JSONArray(chunk))
                put("next", next)
            }
        }
    }

    /** Adds songs to the shared queue. Songs on the phone or the music server are looked up on YouTube Music first. */
    fun addSongs(songs: List<Song>, next: Boolean) {
        if (!active || songs.isEmpty()) return
        val ready = songs.filter { it.youtube }
        val lookUp = songs.filter { !it.youtube }
        if (ready.isNotEmpty()) sendSongs(ready, next)
        if (lookUp.isEmpty()) {
            app.toast(t(if (next) "jamWillPlayNext" else "jamAddedYou"))
            return
        }
        if (lookUp.size == 1) app.toast(t("jamLooking").format(lookUp[0].title))
        scope.launch {
            val found = withContext(Dispatchers.IO) {
                lookUp.map { song ->
                    try {
                        val artist = song.artist.takeUnless { it.startsWith("<") } ?: ""
                        PlaylistImport.findOnYouTube(WantedSong(song.title, artist, song.durationMs / 1000.0))
                    } catch (e: Exception) {
                        null
                    }
                }
            }
            if (!active) return@launch
            val hits = found.filterNotNull()
            app.seen(hits)
            if (hits.isNotEmpty()) sendSongs(hits, next)
            when {
                hits.isEmpty() -> app.toast(t("jamNotFound").format(lookUp[0].title))
                hits.size < lookUp.size -> app.toast(t("jamAddedSome").format(hits.size, lookUp.size))
                else -> app.toast(t(if (next) "jamWillPlayNext" else "jamAddedYou"))
            }
        }
    }

    fun jump(song: JamSong) {
        if (allowed()) send("jump") { put("key", song.key) }
    }

    fun remove(song: JamSong) {
        if (song.by == app.store.jamMember || allowed()) send("remove") { put("key", song.key) }
    }

    fun kick(member: JamMember) {
        if (isHost) send("kick") { put("member", member.member) }
    }

    fun setGuestsControl(on: Boolean) {
        if (isHost) send("settings") { put("guestsControl", on) }
    }

    // ── The player's buttons while in the Jam ──

    override fun play(songs: List<Song>, start: Int, shuffled: Boolean) {
        if (songs.isEmpty()) return
        if (shuffled) addSongs(songs.shuffled().take(100), next = false)
        else addSongs(listOf(songs[start.coerceIn(songs.indices)]), next = true)
    }

    override fun add(songs: List<Song>, next: Boolean) = addSongs(songs, next)

    override fun togglePlay() {
        val s = snapshot ?: return
        if (!allowed() || s.current == null) return
        val here = if (player.current != null && player.playbackState == Player.STATE_READY) player.position / 1000.0
        else s.positionAt(client?.serverNow ?: System.currentTimeMillis())
        send(if (s.playing) "pause" else "play") { put("pos", here) }
    }

    override fun next() {
        if (allowed()) send("next")
    }

    override fun previous() {
        if (allowed()) send("prev")
    }

    override fun seekTo(positionMs: Long) {
        if (allowed()) send("seek") { put("pos", positionMs / 1000.0) }
    }
}
