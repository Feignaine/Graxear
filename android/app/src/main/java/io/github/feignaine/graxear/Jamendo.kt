package io.github.feignaine.graxear

import android.net.Uri
import org.json.JSONObject
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder

/** Paths of songs from Jamendo start with this, followed by the track ID. */
const val JamendoPrefix = "jamendo:"

/**
 * Jamendo: hundreds of thousands of songs under Creative Commons licences, full length and free.
 * The client ID belongs to Graxify's Jamendo application; it is public by design (it goes in every request).
 */
object Jamendo {
    private const val Api = "https://api.jamendo.com/v3.0"
    private const val ClientId = "95e5832d"
    private const val StreamHost = "prod-1.storage.jamendo.com"

    fun streamUrl(id: String) = "https://$StreamHost/?trackid=" + URLEncoder.encode(id, "UTF-8") + "&format=mp32"

    /** The track ID of a stream link made by [streamUrl], or null. */
    fun idOfStream(uri: Uri?): String? =
        if (uri != null && uri.host == StreamHost) uri.getQueryParameter("trackid") else null

    fun search(query: String): List<Song> {
        val url = "$Api/tracks/?client_id=$ClientId&format=json&limit=50&audioformat=mp32&search=" + URLEncoder.encode(query, "UTF-8")
        val connection = URL(url).openConnection() as HttpURLConnection
        val text = try {
            connection.connectTimeout = 15000
            connection.readTimeout = 20000
            if (connection.responseCode >= 400) throw IOException("Jamendo: HTTP ${connection.responseCode}")
            connection.inputStream.bufferedReader().use { it.readText() }
        } finally {
            connection.disconnect()
        }
        return songs(JSONObject(text))
    }

    fun songs(reply: JSONObject): List<Song> {
        val status = reply.optJSONObject("headers")?.optString("status")
        if (status != null && status != "success") throw IOException("Jamendo: " + reply.optJSONObject("headers")?.optString("error_message"))
        val results = reply.optJSONArray("results") ?: return emptyList()
        return (0 until results.length()).mapNotNull { i ->
            val track = results.optJSONObject(i) ?: return@mapNotNull null
            val id = track.optString("id").ifEmpty { return@mapNotNull null }
            song(id, track.optString("name"), track.optString("artist_name"), track.optString("album_name"),
                track.optLong("duration") * 1000, track.optString("image").ifEmpty { null })
        }
    }

    fun song(id: String, title: String, artist: String, album: String, durationMs: Long, cover: String?): Song = Song(
        id = remoteId(JamendoPrefix + id),
        title = title,
        artist = artist,
        album = album,
        albumArtist = "",
        albumId = remoteId("jamendoalbum:$id"),
        durationMs = durationMs,
        track = 0,
        disc = 0,
        year = 0,
        mime = "",
        path = JamendoPrefix + id,
        coverId = cover,
    )
}
