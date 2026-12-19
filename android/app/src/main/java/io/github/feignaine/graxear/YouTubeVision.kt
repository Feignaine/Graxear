package io.github.feignaine.graxear

import org.json.JSONArray
import org.json.JSONObject
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.util.Locale
import java.util.zip.GZIPInputStream

/**
 * The second way to a song's audio, used when YouTube refuses NewPipe ("confirm you're not a bot"): YouTube's own
 * visionOS app client, the same one the Windows and Linux versions use. Its links must be fetched with [agent].
 */
object YouTubeVision {
    private const val Version = "1.04"
    private const val Model = "RealityDevice17,1"
    private const val Os = "26.6.0.23O770"
    private const val Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_"

    /** Opus first, then AAC; ExoPlayer plays both. */
    private val Itags = listOf(251, 250, 249, 140, 139)

    private val country: String = Locale.getDefault().country.takeIf { it.length == 2 } ?: "US"
    val agent = "com.google.visionos.youtube/$Version($Model; U; CPU visionOS 26_6_0 like Mac OS X; $country)"

    @Volatile
    private var visitor: String? = null

    /** A refused link: the next one is asked for with a new visitor too, as YouTube can refuse all links of one. */
    fun forgetVisitor() {
        visitor = null
    }

    fun isBlocked(error: Throwable): Boolean {
        val text = (error.message ?: "") + " " + error.javaClass.simpleName
        return text.contains("bot", true) || text.contains("ReCaptcha", true) || text.contains("blocked anonymous", true)
    }

    private fun client(visitorData: String?): JSONObject {
        val client = JSONObject()
            .put("clientName", "VISIONOS").put("clientVersion", Version).put("clientScreen", "WATCH").put("platform", "MOBILE")
            .put("deviceMake", "Apple").put("deviceModel", Model).put("osName", "visionOS").put("osVersion", Os)
            .put("hl", "en").put("gl", country).put("utcOffsetMinutes", 0)
        if (visitorData != null) client.put("visitorData", visitorData)
        return JSONObject().put(
            "context", JSONObject().put("client", client)
                .put("request", JSONObject().put("internalExperimentFlags", JSONArray()).put("useSsl", true))
                .put("user", JSONObject().put("lockedSafetyMode", false))
        )
    }

    private fun post(url: String, body: JSONObject): JSONObject {
        val connection = URL(url).openConnection() as HttpURLConnection
        try {
            connection.connectTimeout = 15000
            connection.readTimeout = 20000
            connection.requestMethod = "POST"
            connection.doOutput = true
            connection.setRequestProperty("Content-Type", "application/json")
            connection.setRequestProperty("User-Agent", agent)
            connection.setRequestProperty("X-Goog-Api-Format-Version", "2")
            val bytes = body.toString().toByteArray()
            connection.setFixedLengthStreamingMode(bytes.size)
            connection.outputStream.use { it.write(bytes) }
            val code = connection.responseCode
            if (code == 429) throw IOException("YouTube asks to confirm you are not a bot")
            val raw = (if (code >= 400) connection.errorStream else connection.inputStream) ?: throw IOException("HTTP $code")
            val input = if (connection.contentEncoding.equals("gzip", true)) GZIPInputStream(raw) else raw
            val text = input.bufferedReader().use { it.readText() }
            // A web page instead of an answer: YouTube refuses this network.
            if (text.trimStart().startsWith("<")) throw IOException("YouTube asks to confirm you are not a bot")
            if (code >= 400) throw IOException("HTTP $code")
            return JSONObject(text)
        } finally {
            connection.disconnect()
        }
    }

    private fun visitorData(): String {
        visitor?.let { return it }
        val reply = post("https://www.youtube.com/youtubei/v1/visitor_id?prettyPrint=false", client(null))
        val data = reply.optJSONObject("responseContext")?.optString("visitorData").orEmpty()
        if (data.isEmpty()) throw IOException("YouTube did not answer")
        visitor = data
        return data
    }

    private fun randomText(length: Int) = String(CharArray(length) { Alphabet.random() })

    /** A link to the song's audio, the best one up to [maxKbps] (0 = no limit); valid for some hours. */
    fun audioUrl(id: String, maxKbps: Int): String {
        val body = client(visitorData())
            .put("videoId", id).put("cpn", randomText(16)).put("contentCheckOk", true).put("racyCheckOk", true)
        val reply = post("https://youtubei.googleapis.com/youtubei/v1/player?prettyPrint=false&t=${randomText(12)}&id=$id", body)
        val playability = reply.optJSONObject("playabilityStatus")
        val status = playability?.optString("status").orEmpty()
        if (status.isNotEmpty() && !status.equals("OK", true)) {
            val reason = playability?.optString("reason").orEmpty()
            if (reason.contains("bot", true)) throw IOException("YouTube asks to confirm you are not a bot")
            throw IOException(reason.ifEmpty { "YouTube does not play this song ($status)" })
        }
        val formats = reply.optJSONObject("streamingData")?.optJSONArray("adaptiveFormats") ?: JSONArray()
        val audio = (0 until formats.length()).mapNotNull { formats.optJSONObject(it) }
            .filter { it.optInt("itag") in Itags && it.optString("url").isNotEmpty() }
            // Dubbed videos have several languages; keep the original one.
            .filter { it.optJSONObject("audioTrack")?.optBoolean("audioIsDefault", true) != false }
        if (audio.isEmpty()) throw IOException("YouTube sent no audio for this song")
        val kbps = { o: JSONObject -> (o.optInt("averageBitrate").takeIf { it > 0 } ?: o.optInt("bitrate")) / 1000 }
        val chosen = if (maxKbps <= 0) audio.minByOrNull { Itags.indexOf(it.optInt("itag")) }
        else audio.filter { kbps(it) in 1..maxKbps }.maxByOrNull { kbps(it) } ?: audio.minByOrNull { kbps(it) }
        return chosen!!.optString("url")
    }

    fun isVisionLink(url: String) = url.contains("c=VISIONOS")
}
