package io.github.feignaine.graxear

import android.net.Uri
import org.json.JSONObject
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder

/** Paths of songs from Audius start with this, followed by the track ID. */
const val AudiusPrefix = "audius:"

/**
 * Audius: a free music platform where artists upload their own songs, with an open API and full-length streams.
 * No account; requests name the app, as Audius asks.
 */
object Audius {
    private const val Api = "https://api.audius.co/v1"
    private const val App = "Graxify"

    fun streamUrl(id: String) = "$Api/tracks/" + URLEncoder.encode(id, "UTF-8") + "/stream?app_name=$App"

    /** The track ID of a stream link made by [streamUrl], or null. */
    fun idOfStream(uri: Uri?): String? {
        if (uri == null || uri.host != "api.audius.co") return null
        val parts = uri.pathSegments
        return if (parts.size == 4 && parts[1] == "tracks" && parts[3] == "stream") parts[2] else null
    }

    private fun get(path: String): JSONObject {
        val connection = URL(Api + path + (if ('?' in path) "&" else "?") + "app_name=" + App).openConnection() as HttpURLConnection
        try {
            connection.connectTimeout = 15000
            connection.readTimeout = 20000
            connection.setRequestProperty("Accept", "application/json")
            val code = connection.responseCode
            if (code >= 400) throw IOException("Audius: HTTP $code")
            return JSONObject(connection.inputStream.bufferedReader().use { it.readText() })
        } finally {
            connection.disconnect()
        }
    }

    fun search(query: String): List<Song> {
        val reply = get("/tracks/search?query=" + URLEncoder.encode(query, "UTF-8") + "&limit=40")
        return songs(reply)
    }

    fun songs(reply: JSONObject): List<Song> {
        val data = reply.optJSONArray("data") ?: return emptyList()
        return (0 until data.length()).mapNotNull { i ->
            val track = data.optJSONObject(i) ?: return@mapNotNull null
            if (!track.optBoolean("is_streamable", true) || track.optBoolean("is_stream_gated", false)) return@mapNotNull null
            val id = track.optString("id").ifEmpty { return@mapNotNull null }
            val artwork = track.optJSONObject("artwork")
            val cover = artwork?.optString("480x480")?.ifEmpty { null } ?: artwork?.optString("150x150")?.ifEmpty { null }
            song(id, track.optString("title"), track.optJSONObject("user")?.optString("name").orEmpty(),
                track.optLong("duration") * 1000, cover)
        }
    }

    fun song(id: String, title: String, artist: String, durationMs: Long, cover: String?): Song = Song(
        id = remoteId(AudiusPrefix + id),
        title = title,
        artist = artist,
        album = "",
        albumArtist = "",
        albumId = remoteId("audiusalbum:$id"),
        durationMs = durationMs,
        track = 0,
        disc = 0,
        year = 0,
        mime = "",
        path = AudiusPrefix + id,
        coverId = cover,
    )
}
