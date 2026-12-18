package io.github.feignaine.graxear

import android.os.Handler
import android.os.Looper
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import org.json.JSONArray
import org.json.JSONObject
import java.io.IOException
import java.net.URLEncoder
import java.util.concurrent.TimeUnit

/** The Jam server (a Cloudflare Worker; see jam-server/ in the repository). */
const val JamServer = "https://graxify-jam.siegcles.workers.dev"
const val JamInviteBase = "https://graxify.my.id/jam/?c="

/** One song in a Jam's shared queue. */
data class JamSong(
    val key: Long,
    val videoId: String,
    val title: String,
    val artist: String,
    val album: String,
    val seconds: Double,
    val cover: String,
    val by: String,
    val byName: String,
) {
    fun toSong(): Song = YouTube.song(videoId, title, artist, (seconds * 1000).toLong(), cover.ifEmpty { null })
}

data class JamMember(val member: String, val name: String, val platform: String, val host: Boolean)

/** The Jam as the server last described it: the queue and the playback clock. */
data class JamSnapshot(
    val code: String,
    val host: String,
    val hostName: String,
    val guestsControl: Boolean,
    val queue: List<JamSong>,
    val index: Int,
    val playing: Boolean,
    /** Seconds into the song at server time [updated] (milliseconds). */
    val pos: Double,
    val updated: Long,
    val version: Long,
    val members: List<JamMember>,
) {
    val current: JamSong? get() = queue.getOrNull(index)

    /** Where the song is now, given the server's clock. */
    fun positionAt(serverNow: Long): Double =
        if (playing) pos + (serverNow - updated).coerceAtLeast(0) / 1000.0 else pos

    companion object {
        fun parse(o: JSONObject): JamSnapshot {
            val queue = o.optJSONArray("queue") ?: JSONArray()
            val members = o.optJSONArray("members") ?: JSONArray()
            return JamSnapshot(
                code = o.optString("code"),
                host = o.optString("host"),
                hostName = o.optString("hostName"),
                guestsControl = o.optJSONObject("settings")?.optBoolean("guestsControl", true) ?: true,
                queue = (0 until queue.length()).mapNotNull { i ->
                    val q = queue.optJSONObject(i) ?: return@mapNotNull null
                    JamSong(
                        q.optLong("key"), q.optString("videoId"), q.optString("title"), q.optString("artist"),
                        q.optString("album"), q.optDouble("seconds", 0.0), q.optString("cover"),
                        q.optString("by"), q.optString("byName"),
                    )
                },
                index = o.optInt("index", -1),
                playing = o.optBoolean("playing"),
                pos = o.optDouble("pos", 0.0),
                updated = o.optLong("updated"),
                version = o.optLong("version"),
                members = (0 until members.length()).mapNotNull { i ->
                    val m = members.optJSONObject(i) ?: return@mapNotNull null
                    JamMember(m.optString("member"), m.optString("name"), m.optString("platform"), m.optBoolean("host"))
                },
            )
        }
    }
}

object JamCodes {
    private const val Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"

    /** The code from what the user typed or pasted: "K7Q2XM", "k7q-2xm" or an invite link. */
    fun from(text: String): String? {
        val trimmed = text.trim()
        Regex("[?&]c=([A-Za-z0-9-]+)").find(trimmed)?.let { return clean(it.groupValues[1]) }
        return clean(trimmed)
    }

    private fun clean(text: String): String? {
        val code = text.uppercase().filter { it.isLetterOrDigit() }
        return if (code.length == 6 && code.all { it in Alphabet }) code else null
    }
}

/** What a song looks like when it is sent to the Jam. */
fun jamSongJson(song: Song): JSONObject? {
    val id = YouTube.idOf(song) ?: return null
    return JSONObject()
        .put("videoId", id)
        .put("title", song.title)
        .put("artist", song.artist.takeUnless { it.startsWith("<") } ?: "")
        .put("album", song.album.takeUnless { it.startsWith("<") } ?: "")
        .put("seconds", song.durationMs / 1000.0)
        .put("cover", song.artworkUri?.toString() ?: "")
}

/**
 * The connection to one Jam. Reconnects by itself after a network change; [onMessage] and [onStatus]
 * are called on the main thread. Status is "connecting", "connected", "reconnecting" or "closed:<reason>".
 */
class JamClient(
    private val code: String,
    private val member: String,
    private val name: String,
    private val onMessage: (JSONObject) -> Unit,
    private val onStatus: (String) -> Unit,
) {
    private val main = Handler(Looper.getMainLooper())
    private var socket: WebSocket? = null
    private var closed = false
    private var attempt = 0
    /** Server time minus this phone's time, in milliseconds (measured with pings). */
    @Volatile var clockOffset = 0L
        private set
    private var bestRoundTrip = Long.MAX_VALUE

    val serverNow: Long get() = System.currentTimeMillis() + clockOffset

    private val pinger = object : Runnable {
        override fun run() {
            send(JSONObject().put("type", "ping").put("t", System.currentTimeMillis()))
            main.postDelayed(this, 10_000)
        }
    }

    fun connect() {
        if (closed) return
        onStatus(if (attempt == 0) "connecting" else "reconnecting")
        val url = JamServer.replaceFirst("http", "ws") + "/jam/" + code + "/ws?member=" + enc(member) +
            "&name=" + enc(name) + "&platform=android"
        socket = http.newWebSocket(Request.Builder().url(url).header("User-Agent", "Graxify-Android").build(), Listener())
    }

    private inner class Listener : WebSocketListener() {
        override fun onOpen(webSocket: WebSocket, response: Response) {
            main.post { opened(webSocket) }
        }

        private fun opened(webSocket: WebSocket) {
            if (webSocket != socket) return
            attempt = 0
            bestRoundTrip = Long.MAX_VALUE
            onStatus("connected")
            main.removeCallbacks(pinger)
            pinger.run()
            // A few quick pings first, so the clock is right from the start.
            main.postDelayed({ send(JSONObject().put("type", "ping").put("t", System.currentTimeMillis())) }, 700)
            main.postDelayed({ send(JSONObject().put("type", "ping").put("t", System.currentTimeMillis())) }, 1600)
        }

        override fun onMessage(webSocket: WebSocket, text: String) {
            val message = try {
                JSONObject(text)
            } catch (e: Exception) {
                return
            }
            val received = System.currentTimeMillis()
            main.post {
                if (webSocket != socket) return@post
                if (message.optString("type") == "pong") {
                    val sent = message.optLong("t")
                    val roundTrip = received - sent
                    // The quickest answer gives the most accurate clock.
                    if (roundTrip in 0..bestRoundTrip + 40) {
                        bestRoundTrip = minOf(bestRoundTrip, roundTrip)
                        clockOffset = message.optLong("server") - (sent + roundTrip / 2)
                    }
                    return@post
                }
                if (message.optString("type") == "state" && message.has("server")) {
                    // Until a ping comes back, the state's own time is a fair guess.
                    if (bestRoundTrip == Long.MAX_VALUE) clockOffset = message.optLong("server") - received
                }
                onMessage(message)
            }
        }

        override fun onClosing(webSocket: WebSocket, code: Int, reason: String) {
            webSocket.close(1000, null)
        }

        override fun onClosed(webSocket: WebSocket, code: Int, reason: String) {
            lost(webSocket, code, reason)
        }

        override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
            lost(webSocket, 0, "")
        }
    }

    private fun lost(webSocket: WebSocket, code: Int, reason: String) {
        main.post {
            if (webSocket != socket || closed) return@post
            main.removeCallbacks(pinger)
            // 4000-4003: the server refused or ended this connection for good.
            if (code in 4000..4003) {
                closed = true
                onStatus("closed:" + reason.ifEmpty { "ended" })
                return@post
            }
            attempt++
            onStatus("reconnecting")
            val wait = minOf(15_000L, 1000L shl minOf(attempt - 1, 4))
            main.postDelayed({ if (!closed) connect() }, wait)
        }
    }

    fun send(message: JSONObject): Boolean = socket?.send(message.toString()) ?: false

    fun close() {
        closed = true
        main.removeCallbacksAndMessages(null)
        socket?.close(1000, "bye")
        socket = null
    }

    companion object {
        val http: OkHttpClient = OkHttpClient.Builder()
            .connectTimeout(15, TimeUnit.SECONDS)
            .readTimeout(0, TimeUnit.MILLISECONDS)
            .pingInterval(25, TimeUnit.SECONDS)
            .build()

        private fun enc(text: String) = URLEncoder.encode(text, "UTF-8")

        /** Starts a new Jam and returns its code. Blocking: call it off the main thread. */
        fun create(member: String, name: String): String {
            val body = JSONObject().put("member", member).put("name", name).put("platform", "android").toString()
            val request = Request.Builder().url("$JamServer/jam/new")
                .post(body.toRequestBody("application/json".toMediaType()))
                .header("User-Agent", "Graxify-Android")
                .build()
            http.newCall(request).execute().use { response ->
                val text = response.body?.string() ?: ""
                if (!response.isSuccessful) throw IOException("jam-server " + response.code)
                return JSONObject(text).getString("code")
            }
        }
    }
}
