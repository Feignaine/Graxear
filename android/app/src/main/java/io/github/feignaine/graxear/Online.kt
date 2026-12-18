package io.github.feignaine.graxear

import android.net.Uri
import org.json.JSONArray
import org.json.JSONObject
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder
import java.security.MessageDigest
import java.security.SecureRandom

private val UserAgent = "Graxify/${BuildConfig.VERSION_NAME} (Android; +https://github.com/Feignaine/Graxify)"

/** 64-bit FNV-1a, turned negative so it can never equal a (positive) Android media ID. */
fun remoteId(text: String): Long {
    var hash = -0x340d631b7bdddcdbL
    for (ch in text) {
        hash = hash xor ch.code.toLong()
        hash *= 0x100000001b3L
    }
    return hash or Long.MIN_VALUE
}

fun enc(value: String): String = URLEncoder.encode(value, "UTF-8")

fun httpGet(url: String, timeoutMs: Int = 15000): String {
    val connection = URL(url).openConnection() as HttpURLConnection
    try {
        connection.connectTimeout = timeoutMs
        connection.readTimeout = timeoutMs * 2
        connection.setRequestProperty("User-Agent", UserAgent)
        connection.setRequestProperty("Accept", "application/json")
        val code = connection.responseCode
        if (code !in 200..299) throw IOException("HTTP $code")
        return connection.inputStream.bufferedReader().use { it.readText() }
    } finally {
        connection.disconnect()
    }
}

// ───────────────────────────── Music server (Subsonic / OpenSubsonic: Navidrome, Jellyfin, Gonic…) ─────────────────────────────

/** The password itself is never saved: only a salted token, which is what the Subsonic API asks for. */
data class ServerConfig(val url: String, val user: String, val salt: String, val token: String) {
    private fun auth(): String =
        "u=${enc(user)}&t=$token&s=$salt&v=1.16.1&c=Graxify&f=json"

    fun api(method: String, params: String = ""): String =
        "$url/rest/$method.view?${auth()}" + if (params.isEmpty()) "" else "&$params"

    fun streamUrl(songId: String, maxBitRate: Int): String =
        "$url/rest/stream.view?${auth()}&id=${enc(songId)}" + if (maxBitRate > 0) "&maxBitRate=$maxBitRate" else ""

    fun coverUrl(coverId: String, size: Int = 600): String =
        "$url/rest/getCoverArt.view?${auth()}&id=${enc(coverId)}&size=$size"

    val host: String get() = Uri.parse(url).host ?: url

    companion object {
        fun create(address: String, user: String, password: String): ServerConfig {
            val salt = ByteArray(8).also { SecureRandom().nextBytes(it) }.joinToString("") { "%02x".format(it) }
            val token = MessageDigest.getInstance("MD5").digest((password + salt).toByteArray())
                .joinToString("") { "%02x".format(it) }
            return ServerConfig(normalizeAddress(address), user.trim(), salt, token)
        }

        fun normalizeAddress(address: String): String {
            var url = address.trim().trimEnd('/')
            if (!url.startsWith("http://", true) && !url.startsWith("https://", true)) url = "http://$url"
            if (url.endsWith("/rest", true)) url = url.dropLast(5)
            return url
        }
    }
}

/** Where songs from the server get their stream and cover links (set when a server is connected). */
object ServerLinks {
    @Volatile
    var config: ServerConfig? = null

    /** Highest bit rate (kbps) to ask for right now; 0 = the original file. Set by the app (lower on mobile data). */
    @Volatile
    var maxBitRateProvider: () -> Int = { 0 }

    val maxBitRate: Int get() = maxBitRateProvider()
}

object Subsonic {
    private fun call(config: ServerConfig, method: String, params: String = ""): JSONObject {
        val text = httpGet(config.api(method, params))
        val response = JSONObject(text).optJSONObject("subsonic-response")
            ?: throw IOException("This address is not a Subsonic music server.")
        if (response.optString("status") != "ok") {
            val error = response.optJSONObject("error")
            throw IOException(error?.optString("message")?.takeIf { it.isNotEmpty() } ?: "The server refused the request.")
        }
        return response
    }

    fun ping(config: ServerConfig) {
        call(config, "ping")
    }

    /** Every song on the server. Uses one big search when the server allows it, otherwise album by album. */
    fun loadSongs(config: ServerConfig): List<Song> {
        val songs = ArrayList<Song>()
        val seen = HashSet<String>()
        var offset = 0
        val page = 500
        while (true) {
            val result = call(config, "search3", "query=&artistCount=0&albumCount=0&songCount=$page&songOffset=$offset")
                .optJSONObject("searchResult3")
            val array = result?.optJSONArray("song") ?: JSONArray()
            for (i in 0 until array.length()) toSong(array.getJSONObject(i))?.let { if (seen.add(it.path)) songs += it }
            if (array.length() < page) break
            offset += page
        }
        if (songs.isNotEmpty()) return songs

        // Servers that do not list everything for an empty search.
        var albumOffset = 0
        while (true) {
            val list = call(config, "getAlbumList2", "type=alphabeticalByName&size=500&offset=$albumOffset")
                .optJSONObject("albumList2")?.optJSONArray("album") ?: JSONArray()
            for (i in 0 until list.length()) {
                val albumId = list.getJSONObject(i).optString("id")
                val tracks = call(config, "getAlbum", "id=${enc(albumId)}").optJSONObject("album")?.optJSONArray("song") ?: continue
                for (t in 0 until tracks.length()) toSong(tracks.getJSONObject(t))?.let { if (seen.add(it.path)) songs += it }
            }
            if (list.length() < 500) break
            albumOffset += 500
        }
        return songs
    }

    private fun toSong(item: JSONObject): Song? {
        val id = item.optString("id").ifEmpty { return null }
        if (item.optBoolean("isVideo", false)) return null
        val albumKey = item.optString("albumId").ifEmpty { item.optString("album") }
        val albumArtist = item.optString("displayAlbumArtist").ifEmpty {
            item.optJSONArray("albumArtists")?.optJSONObject(0)?.optString("name") ?: ""
        }
        return Song(
            id = remoteId("song:$id"),
            title = item.optString("title").ifEmpty { id },
            artist = item.optString("artist"),
            album = item.optString("album"),
            albumArtist = albumArtist,
            albumId = remoteId("album:$albumKey"),
            durationMs = item.optLong("duration") * 1000,
            track = item.optInt("track"),
            disc = item.optInt("discNumber"),
            year = item.optInt("year"),
            mime = item.optString("contentType"),
            path = RemotePrefix + id,
            coverId = item.optString("coverArt").ifEmpty { null },
            serverAlbumKey = albumKey,
            serverFile = item.optString("path").substringAfterLast('/').ifEmpty { null },
        )
    }

    /** Lyrics from the server, as LRC when it has the times. Null when it has none. */
    fun lyrics(config: ServerConfig, song: Song): String? {
        try {
            val list = call(config, "getLyricsBySongId", "id=${enc(song.path.removePrefix(RemotePrefix))}")
                .optJSONObject("lyricsList")?.optJSONArray("structuredLyrics") ?: JSONArray()
            val all = (0 until list.length()).map { list.getJSONObject(it) }
            val best = all.firstOrNull { it.optBoolean("synced") } ?: all.firstOrNull()
            val lines = best?.optJSONArray("line")
            if (best != null && lines != null && lines.length() > 0) {
                val offset = best.optLong("offset")
                val parsed = (0 until lines.length()).map { i ->
                    lines.getJSONObject(i).let { LyricLine(it.optLong("start") - offset, it.optString("value")) }
                }
                return if (best.optBoolean("synced")) Lrc.format(parsed) else parsed.joinToString("\n") { it.text }
            }
        } catch (e: IOException) {
            // Older servers only know the next method.
        }
        return call(config, "getLyrics", "artist=${enc(song.artist)}&title=${enc(song.title)}")
            .optJSONObject("lyrics")?.optString("value")?.takeIf { it.isNotBlank() }
    }

    // A small cache so the server's songs show up immediately when the app starts.
    fun toJson(songs: List<Song>): String {
        val array = JSONArray()
        songs.forEach { s ->
            array.put(
                JSONObject().put("id", s.path.removePrefix(RemotePrefix)).put("title", s.title).put("artist", s.artist)
                    .put("album", s.album).put("displayAlbumArtist", s.albumArtist).put("albumId", s.serverAlbumKey ?: "")
                    .put("duration", s.durationMs / 1000).put("track", s.track).put("discNumber", s.disc).put("year", s.year)
                    .put("contentType", s.mime).put("coverArt", s.coverId ?: "")
                    .put("path", s.serverFile ?: "")
            )
        }
        return array.toString()
    }

    fun fromJson(text: String): List<Song> = try {
        val array = JSONArray(text)
        (0 until array.length()).mapNotNull { toSong(array.getJSONObject(it)) }
    } catch (e: Exception) {
        emptyList()
    }
}

// ───────────────────────────── Internet radio (radio-browser.info, a free community directory) ─────────────────────────────

data class Station(
    val id: String,
    val name: String,
    val url: String,
    val favicon: String,
    val country: String,
    val tags: String,
    val codec: String,
    val bitrate: Int,
) {
    val detail: String
        get() = listOf(country, if (bitrate > 0) "$codec $bitrate kbps".trim() else codec, tags.split(",").take(3).joinToString(", "))
            .filter { it.isNotBlank() }.joinToString(" · ")

    fun toJson(): JSONObject = JSONObject().put("stationuuid", id).put("name", name).put("url_resolved", url)
        .put("favicon", favicon).put("country", country).put("tags", tags).put("codec", codec).put("bitrate", bitrate)

    companion object {
        fun fromJson(o: JSONObject): Station? {
            val url = o.optString("url_resolved").ifEmpty { o.optString("url") }
            val id = o.optString("stationuuid")
            if (url.isEmpty() || id.isEmpty()) return null
            return Station(
                id, o.optString("name").trim().ifEmpty { url }, url, o.optString("favicon"), o.optString("country"),
                o.optString("tags"), o.optString("codec"), o.optInt("bitrate"),
            )
        }
    }
}

object RadioBrowser {
    // radio-browser.info runs several mirrors; the first one that answers is used.
    private val hosts = listOf("de1.api.radio-browser.info", "de2.api.radio-browser.info", "fi1.api.radio-browser.info", "nl1.api.radio-browser.info")
    private var working: String? = null

    private fun get(path: String): String {
        var last: Exception? = null
        for (host in listOfNotNull(working) + hosts.filter { it != working }) {
            try {
                val text = httpGet("https://$host$path", 10000)
                working = host
                return text
            } catch (e: Exception) {
                last = e
            }
        }
        throw last ?: IOException("Radio directory unavailable")
    }

    private fun parse(text: String): List<Station> {
        val array = JSONArray(text)
        return (0 until array.length()).mapNotNull { Station.fromJson(array.getJSONObject(it)) }.distinctBy { it.id }
    }

    fun search(query: String, countryCode: String?): List<Station> {
        val params = StringBuilder("hidebroken=true&order=clickcount&reverse=true&limit=150")
        if (query.isNotBlank()) params.append("&name=").append(enc(query.trim()))
        if (!countryCode.isNullOrEmpty()) params.append("&countrycode=").append(countryCode)
        return parse(get("/json/stations/search?$params"))
    }

    fun top(): List<Station> = parse(get("/json/stations/topclick/150?hidebroken=true"))

    /** Indonesian stations: the best-known ones (Prambors, I-Radio, Jak FM…) first, then the rest by popularity. */
    fun indonesia(query: String): List<Station> {
        val params = StringBuilder("hidebroken=true&order=clickcount&reverse=true&limit=500&countrycode=ID")
        if (query.isNotBlank()) params.append("&name=").append(enc(query.trim()))
        return featuredFirst(parse(get("/json/stations/search?$params")))
    }

    private val featured = listOf(
        Regex("""prambors""", RegexOption.IGNORE_CASE),
        Regex("""\bi-?radio\b|iradio""", RegexOption.IGNORE_CASE),
        Regex("""\bjak\s*(fm|101)""", RegexOption.IGNORE_CASE),
        Regex("""\bgen\s*(98|fm)""", RegexOption.IGNORE_CASE),
        Regex("""\bdelta\s*fm""", RegexOption.IGNORE_CASE),
        Regex("""hard\s*rock\s*fm""", RegexOption.IGNORE_CASE),
        Regex("""elshinta""", RegexOption.IGNORE_CASE),
        Regex("""\brri\b""", RegexOption.IGNORE_CASE),
        Regex("""\bhot\s*93""", RegexOption.IGNORE_CASE),
        Regex("""\bkis\s*(95|fm)""", RegexOption.IGNORE_CASE),
        Regex("""\bmost\s*(105|fm)""", RegexOption.IGNORE_CASE),
        Regex("""trijaya""", RegexOption.IGNORE_CASE),
        Regex("""^\s*v\s*radio""", RegexOption.IGNORE_CASE),
        Regex("""\bardan\b""", RegexOption.IGNORE_CASE),
        Regex("""suara\s*surabaya""", RegexOption.IGNORE_CASE),
        Regex("""\boz\s*radio""", RegexOption.IGNORE_CASE),
        Regex("""\bfemale\s*(radio|fm)""", RegexOption.IGNORE_CASE),
        Regex("""\btrax\s*fm""", RegexOption.IGNORE_CASE),
        Regex("""\bmustang\b""", RegexOption.IGNORE_CASE),
        Regex("""\bsonora\b""", RegexOption.IGNORE_CASE),
        Regex("""\bsmart\s*fm""", RegexOption.IGNORE_CASE),
        Regex("""\bglobal\s*radio""", RegexOption.IGNORE_CASE),
        Regex("""swaragama""", RegexOption.IGNORE_CASE),
        Regex("""\bradio\s*dangdut\s*indonesia|\brdi\b""", RegexOption.IGNORE_CASE),
    )

    /** One station per well-known name (the most listened-to copy), in [featured] order; then the others. */
    fun featuredFirst(stations: List<Station>): List<Station> {
        val seenUrls = HashSet<String>()
        val unique = stations.filter { seenUrls.add(it.url.substringBefore('?').trimEnd('/', ';').lowercase()) }
        val top = featured.mapNotNull { pattern -> unique.firstOrNull { pattern.containsMatchIn(it.name) } }.distinct()
        return top + unique.filter { it !in top }
    }

    /** Counts a listen, as the directory asks apps to do. */
    fun click(station: Station) {
        try {
            get("/json/url/${station.id}")
        } catch (e: Exception) {
        }
    }
}
