package io.github.feignaine.graxear

import org.json.JSONArray
import org.json.JSONObject
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger
import java.util.zip.GZIPInputStream

/** One song of a playlist from elsewhere; [found] is set when the source gives the song itself (a YouTube playlist). */
class WantedSong(val title: String, val artist: String = "", val seconds: Double = 0.0, val found: Song? = null)

class NotAPlaylistException : IOException("not-a-playlist")
class PrivatePlaylistException : IOException("private-playlist")

/**
 * Importing a playlist from Spotify, Apple Music, YouTube or a song list (TuneMyMusic, Exportify, "Artist - Title" lines).
 * Each song is matched to one on the phone or server, or else found on YouTube Music.
 */
object PlaylistImport {
    private const val BrowserAgent = "Mozilla/5.0 (Linux; Android 14) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/138.0.0.0 Mobile Safari/537.36"
    private val Unwanted = listOf("sped up", "slowed", "remix", "live", "karaoke", "instrumental", "cover", "acoustic", "nightcore")

    private val YouTubeLink = Regex("^(https?://)?([a-z]+\\.)?(youtube\\.com|youtu\\.be)/.*[?&]list=([A-Za-z0-9_-]{10,})", RegexOption.IGNORE_CASE)
    private val YouTubeBare = Regex("^(PL|OLAK5uy_|RDCLAK)[A-Za-z0-9_-]{10,}$")
    private val SpotifyLink = Regex("^(https?://)?open\\.spotify\\.com/(intl-[a-z-]+/)?(embed/)?(playlist|album)/([A-Za-z0-9]{22})", RegexOption.IGNORE_CASE)
    private val SpotifyUri = Regex("^spotify:(playlist|album):([A-Za-z0-9]{22})$")
    private val AppleLink = Regex("^(https?://)?(music|itunes)\\.apple\\.com/[a-z]{2}/(playlist|album)/", RegexOption.IGNORE_CASE)

    private fun youTubeId(link: String): String? =
        YouTubeLink.find(link)?.groupValues?.get(4) ?: link.takeIf { YouTubeBare.matches(it) }

    private fun spotifyId(link: String): Pair<String, String>? {
        SpotifyLink.find(link)?.let { return it.groupValues[4].lowercase() to it.groupValues[5] }
        return SpotifyUri.find(link)?.let { it.groupValues[1] to it.groupValues[2] }
    }

    fun understands(link: String): Boolean {
        val text = link.trim()
        return youTubeId(text) != null || spotifyId(text) != null || AppleLink.containsMatchIn(text)
    }

    /** The name and songs of a playlist link. Runs network requests: call it off the main thread. */
    fun read(link: String): Pair<String, List<WantedSong>> {
        val text = link.trim()
        youTubeId(text)?.let { id ->
            val (name, songs) = YouTube.playlist(id)
            return name to songs.map { WantedSong(it.title, it.artist, it.durationMs / 1000.0, it) }
        }
        spotifyId(text)?.let { (kind, id) -> return spotify(kind, id) }
        if (AppleLink.containsMatchIn(text)) return apple(if (text.startsWith("http", true)) text else "https://$text")
        throw NotAPlaylistException()
    }

    private fun page(url: String): String {
        val connection = URL(url).openConnection() as HttpURLConnection
        try {
            connection.connectTimeout = 15000
            connection.readTimeout = 20000
            connection.setRequestProperty("User-Agent", BrowserAgent)
            connection.setRequestProperty("Accept", "text/html,application/xhtml+xml")
            connection.setRequestProperty("Accept-Language", "en-US,en;q=0.9")
            val code = connection.responseCode
            if (code == 401 || code == 403 || code == 404) throw PrivatePlaylistException()
            if (code >= 400) throw IOException("HTTP $code")
            val raw = connection.inputStream
            val input = if (connection.contentEncoding.equals("gzip", true)) GZIPInputStream(raw) else raw
            return input.bufferedReader().use { it.readText() }
        } finally {
            connection.disconnect()
        }
    }

    /** The embedded player page lists the first 100 songs without signing in. */
    private fun spotify(kind: String, id: String): Pair<String, List<WantedSong>> {
        val html = page("https://open.spotify.com/embed/$kind/$id")
        val json = Regex("<script id=\"__NEXT_DATA__\" type=\"application/json\">(.*?)</script>", RegexOption.DOT_MATCHES_ALL)
            .find(html)?.groupValues?.get(1) ?: throw NotAPlaylistException()
        val entity = JSONObject(json).optJSONObject("props")?.optJSONObject("pageProps")?.optJSONObject("state")
            ?.optJSONObject("data")?.optJSONObject("entity") ?: throw NotAPlaylistException()
        val list = entity.optJSONArray("trackList") ?: JSONArray()
        val songs = (0 until list.length()).mapNotNull { i ->
            val item = list.optJSONObject(i) ?: return@mapNotNull null
            val title = item.optString("title").ifBlank { return@mapNotNull null }
            WantedSong(title, item.optString("subtitle").replace('\u00a0', ' '), item.optDouble("duration", 0.0) / 1000)
        }
        if (songs.isEmpty()) throw NotAPlaylistException()
        return entity.optString("name") to songs
    }

    private fun apple(url: String): Pair<String, List<WantedSong>> {
        val html = page(url)
        val json = Regex("<script type=\"application/json\" id=\"serialized-server-data\">(.*?)</script>", RegexOption.DOT_MATCHES_ALL)
            .find(html)?.groupValues?.get(1) ?: throw NotAPlaylistException()
        val name = Regex("<meta property=\"og:title\" content=\"([^\"]*)\"").find(html)?.groupValues?.get(1)
            ?.let(::unescape)?.replace(Regex("\\s+(on|di|en|auf|sur|su|no|em)\\s+Apple\\s+Music$", RegexOption.IGNORE_CASE), "")?.trim() ?: ""
        val songs = ArrayList<WantedSong>()
        val seen = HashSet<String>()
        fun walk(node: Any?, depth: Int) {
            if (depth > 40) return
            when (node) {
                is JSONObject -> {
                    if (node.has("title") && node.has("artistName") && node.has("duration")) {
                        val title = node.optString("title")
                        val artist = node.optString("artistName")
                        if (title.isNotBlank() && seen.add(title + "\u0001" + artist)) songs += WantedSong(title, artist, node.optDouble("duration", 0.0) / 1000)
                        return
                    }
                    for (key in node.keys()) walk(node.opt(key), depth + 1)
                }
                is JSONArray -> for (i in 0 until node.length()) walk(node.opt(i), depth + 1)
            }
        }
        walk(JSONObject(json), 0)
        if (songs.isEmpty()) throw NotAPlaylistException()
        return name to songs
    }

    private fun unescape(text: String): String = text
        .replace(Regex("&#(\\d+);")) { it.groupValues[1].toInt().toChar().toString() }
        .replace(Regex("&#x([0-9a-fA-F]+);")) { it.groupValues[1].toInt(16).toChar().toString() }
        .replace("&quot;", "\"").replace("&#39;", "'").replace("&apos;", "'")
        .replace("&lt;", "<").replace("&gt;", ">").replace("&amp;", "&")

    // ── Song lists ──

    private val TitleColumns = setOf("track name", "title", "name", "song", "track", "song name", "judul")
    private val ArtistColumns = setOf("artist name", "artist name(s)", "artist", "artists", "artist(s)", "artis")
    private val LengthColumns = setOf("duration (ms)", "track duration (ms)", "duration")

    /** Songs from a CSV with a header (TuneMyMusic, Exportify and similar) or from "Artist - Title" lines. */
    fun fromText(text: String): List<WantedSong> {
        val lines = text.lines().map { it.trim().trimStart('\uFEFF') }.filter { it.isNotEmpty() }
        if (lines.isEmpty()) return emptyList()
        val separator = if (lines[0].count { it == ';' } > lines[0].count { it == ',' }) ';' else ','
        val header = splitCsv(lines[0], separator).map { it.trim().lowercase() }
        val titleColumn = header.indexOfFirst { it in TitleColumns }
        val artistColumn = header.indexOfFirst { it in ArtistColumns }
        val lengthColumn = header.indexOfFirst { it in LengthColumns }
        if (titleColumn >= 0) {
            return lines.drop(1).mapNotNull { line ->
                val cells = splitCsv(line, separator)
                fun cell(i: Int) = cells.getOrNull(i)?.trim() ?: ""
                val title = cell(titleColumn).ifEmpty { return@mapNotNull null }
                var seconds = if (lengthColumn >= 0) cell(lengthColumn).toDoubleOrNull() ?: 0.0 else 0.0
                if (lengthColumn >= 0 && "ms" in header[lengthColumn]) seconds /= 1000
                WantedSong(title, cell(artistColumn), seconds)
            }
        }
        return lines.filter { !it.startsWith("#") }.map { raw ->
            val line = raw.replace(Regex("^\\d+[.)]\\s+"), "")
            val match = Regex("^(.+?)\\s+[-–—]\\s+(.+)$").find(line)
            if (match != null) WantedSong(match.groupValues[2].trim(), match.groupValues[1].trim()) else WantedSong(line)
        }
    }

    private fun splitCsv(line: String, separator: Char): List<String> {
        val cells = ArrayList<String>()
        val cell = StringBuilder()
        var quoted = false
        var i = 0
        while (i < line.length) {
            val c = line[i]
            if (quoted) {
                if (c == '"' && i + 1 < line.length && line[i + 1] == '"') { cell.append('"'); i++ }
                else if (c == '"') quoted = false
                else cell.append(c)
            } else if (c == '"') quoted = true
            else if (c == separator) { cells += cell.toString(); cell.setLength(0) }
            else cell.append(c)
            i++
        }
        cells += cell.toString()
        return cells
    }

    // ── Matching ──

    fun simplify(text: String): String =
        text.lowercase().replace(Regex("[(\\[].*?[)\\]]"), "").replace(Regex("[^\\p{L}\\p{N}]"), "")

    private fun names(text: String): Set<String> =
        text.lowercase().split(Regex("\\s*(?:,|&|\\band\\b|\\bx\\b|\\bfeat\\.?|\\bft\\.?|\\bwith\\b|/|;|\\+)\\s*"))
            .map(::simplify).filter { it.isNotEmpty() }.toSet()

    fun artistsOverlap(a: String, b: String): Boolean {
        val first = names(a)
        val second = names(b)
        if (first.isEmpty() || second.isEmpty()) return false
        if (first.any { it in second }) return true
        val joinedA = simplify(a)
        val joinedB = simplify(b)
        if (minOf(joinedA.length, joinedB.length) < 4) return false
        return joinedA.contains(joinedB) || joinedB.contains(joinedA)
    }

    private fun findLocal(song: WantedSong, byTitle: Map<String, List<Song>>): Song? =
        byTitle[simplify(song.title)]?.firstOrNull { simplify(song.artist).isEmpty() || artistsOverlap(song.artist, it.artist) }

    fun findOnYouTube(song: WantedSong): Song? {
        val query = listOf(song.artist, song.title).filter { it.isNotBlank() }.joinToString(" ")
        val found = try {
            YouTube.search(query).songs
        } catch (e: org.schabi.newpipe.extractor.exceptions.ReCaptchaException) {
            throw e
        } catch (e: Exception) {
            Thread.sleep(800)
            YouTube.search(query).songs
        }
        val title = simplify(song.title)
        var best: Song? = null
        var bestScore = -1
        for (candidate in found.take(8)) {
            var score = 0
            val name = simplify(candidate.title)
            if (name == title) score += 4
            else if (title.isNotEmpty() && name.isNotEmpty() && (name.contains(title) || title.contains(name))) score += 2
            val sameArtist = artistsOverlap(song.artist, candidate.artist)
            val sameLength = song.seconds > 0 && candidate.durationMs > 0 && Math.abs(song.seconds - candidate.durationMs / 1000.0) <= 6
            // The title has to agree, or else both the artist and the length.
            if (score == 0 && !(sameArtist && sameLength)) continue
            if (sameArtist) score += 3
            if (sameLength) score += 2
            val wanted = song.title.lowercase()
            val got = candidate.title.lowercase()
            score -= 3 * Unwanted.count { it in got && it !in wanted }
            if (score > bestScore) {
                bestScore = score
                best = candidate
            }
        }
        // Nothing alike: better left out than a wrong song.
        return if (bestScore >= 3) best else null
    }

    /** A song or null for each wanted song: the phone or server first, then YouTube Music. Blocking; [progress] runs on worker threads. */
    fun match(songs: List<WantedSong>, local: List<Song>, progress: (Int, Int) -> Unit): List<Song?> {
        val byTitle = local.groupBy { simplify(it.title) }.filterKeys { it.isNotEmpty() }
        val results = arrayOfNulls<Song>(songs.size)
        songs.forEachIndexed { i, song -> results[i] = song.found ?: findLocal(song, byTitle) }
        val done = AtomicInteger()
        val blocked = java.util.concurrent.atomic.AtomicReference<Exception>()
        val pool = Executors.newFixedThreadPool(6)
        songs.indices.forEach { i ->
            pool.execute {
                if (results[i] == null && blocked.get() == null) {
                    try {
                        results[i] = findOnYouTube(songs[i])
                    } catch (e: org.schabi.newpipe.extractor.exceptions.ReCaptchaException) {
                        blocked.set(e)
                    } catch (e: Exception) {
                        // One song that could not be looked up.
                    }
                }
                val count = done.incrementAndGet()
                if (count % 5 == 0) progress(count, songs.size)
            }
        }
        pool.shutdown()
        pool.awaitTermination(30, TimeUnit.MINUTES)
        blocked.get()?.let { if (results.all { r -> r == null }) throw it }
        return results.toList()
    }
}
