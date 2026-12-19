package io.github.feignaine.graxear

import android.net.Uri
import androidx.media3.common.util.UnstableApi
import androidx.media3.datasource.DataSpec
import org.schabi.newpipe.extractor.InfoItem
import org.schabi.newpipe.extractor.NewPipe
import org.schabi.newpipe.extractor.Page
import org.schabi.newpipe.extractor.ServiceList
import org.schabi.newpipe.extractor.downloader.Downloader
import org.schabi.newpipe.extractor.downloader.Request
import org.schabi.newpipe.extractor.downloader.Response
import org.schabi.newpipe.extractor.exceptions.ReCaptchaException
import org.schabi.newpipe.extractor.linkhandler.SearchQueryHandler
import org.schabi.newpipe.extractor.localization.ContentCountry
import org.schabi.newpipe.extractor.localization.Localization
import org.schabi.newpipe.extractor.playlist.PlaylistInfo
import org.schabi.newpipe.extractor.search.SearchInfo
import org.schabi.newpipe.extractor.services.youtube.YoutubeParsingHelper
import org.schabi.newpipe.extractor.services.youtube.linkHandler.YoutubeSearchQueryHandlerFactory
import org.schabi.newpipe.extractor.stream.AudioStream
import org.schabi.newpipe.extractor.stream.AudioTrackType
import org.schabi.newpipe.extractor.stream.DeliveryMethod
import org.schabi.newpipe.extractor.stream.StreamInfo
import org.schabi.newpipe.extractor.stream.StreamInfoItem
import org.json.JSONArray
import org.json.JSONObject
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.util.Locale
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicLong
import java.util.zip.GZIPInputStream

/** Paths of songs from YouTube Music start with this, followed by the video ID. */
const val YouTubePrefix = "yt:"

/** Media URIs of those songs ("ytm:<video ID>"); the player turns them into a real stream link just before playing. */
const val YouTubeScheme = "ytm"

/** One page of search results; [more] fetches the next one. */
class YouTubeResults(val songs: List<Song>, private val handler: SearchQueryHandler?, private val next: Page?) {
    val hasMore: Boolean get() = handler != null && Page.isValid(next)

    fun more(): YouTubeResults {
        val h = handler ?: return YouTubeResults(emptyList(), null, null)
        val page = SearchInfo.getMoreItems(ServiceList.YouTube, h, next)
        return YouTubeResults(page.items.mapNotNull(YouTube::toSong), h, page.nextPage)
    }
}

/**
 * Streaming from YouTube Music through NewPipeExtractor: search, song radio and the audio link of a song.
 * Nothing is downloaded to files; the player streams the audio like any other online song.
 */
object YouTube {
    private const val BrowserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:140.0) Gecko/20100101 Firefox/140.0"

    @Volatile
    private var ready = false

    private fun init() {
        if (ready) return
        synchronized(this) {
            if (ready) return
            val locale = Locale.getDefault()
            val country = locale.country.takeIf { it.length == 2 } ?: "ID"
            NewPipe.init(Fetcher, Localization(if (locale.language == "in") "id" else locale.language, country), ContentCountry(country))
            ready = true
        }
    }

    /** The video ID of a YouTube song, or null for other songs. */
    fun idOf(song: Song): String? = if (song.path.startsWith(YouTubePrefix)) song.path.removePrefix(YouTubePrefix) else null

    fun search(query: String): YouTubeResults {
        init()
        val service = ServiceList.YouTube
        val handler = service.searchQHFactory.fromQuery(query, listOf(YoutubeSearchQueryHandlerFactory.MUSIC_SONGS), "")
        val info = SearchInfo.getInfo(service, handler)
        if (info.relatedItems.isEmpty() && info.errors.isNotEmpty()) throw IOException(info.errors.first().message ?: "Search failed")
        return YouTubeResults(info.relatedItems.mapNotNull(::toSong), handler, info.nextPage)
    }

    /** Songs like this one (YouTube Music's "song radio"), starting with the song itself. */
    fun radio(song: Song): List<Song> {
        init()
        val id = idOf(song) ?: return listOf(song)
        val info = PlaylistInfo.getInfo(ServiceList.YouTube, "https://www.youtube.com/watch?v=$id&list=RDAMVM$id")
        val songs = info.relatedItems.mapNotNull { toSong(it, fromVideos = true) }.filter { it.path != song.path }
        return listOf(song) + songs.distinctBy { it.path }
    }

    /** The name and songs of a public or unlisted playlist (or an album's "OLAK5uy_…" playlist), page by page. */
    fun playlist(id: String): Pair<String, List<Song>> {
        init()
        val service = ServiceList.YouTube
        val url = "https://www.youtube.com/playlist?list=$id"
        val info = PlaylistInfo.getInfo(service, url)
        val songs = ArrayList<Song>()
        info.relatedItems.mapNotNullTo(songs) { toSong(it, fromVideos = true) }
        var next = info.nextPage
        var pages = 0
        while (Page.isValid(next) && pages++ < 100) {
            val page = PlaylistInfo.getMoreItems(service, url, next)
            page.items.mapNotNullTo(songs) { toSong(it, fromVideos = true) }
            next = page.nextPage
        }
        return (info.name ?: "") to songs.distinctBy { it.path }
    }

    fun toSong(item: InfoItem): Song? = toSong(item, fromVideos = false)

    /** [fromVideos]: the item may be a music video, named "Artist - Title (Official Video)" on the singer's channel. */
    fun toSong(item: InfoItem, fromVideos: Boolean): Song? {
        if (item !is StreamInfoItem) return null
        val id = videoId(item.url) ?: return null
        val uploader = (item.uploaderName ?: "").trim()
        var title = item.name ?: id
        var artist = uploader.removeSuffix(" - Topic").trim()
        if (fromVideos && !uploader.endsWith(" - Topic")) {
            val (videoArtist, videoTitle) = splitVideoTitle(title)
            title = videoTitle
            if (videoArtist != null) artist = videoArtist
        }
        val cover = item.thumbnails.maxByOrNull { it.height * it.width }?.url?.let(::bigCover)
        return song(id, title, artist, item.duration.coerceAtLeast(0) * 1000, cover)
    }

    private val VideoWords = Regex(
        "\\s*[(\\[【][^)\\]】]*(official|video|lyric|lirik|audio|music|mv|visuali[sz]er|live performance|performance video)[^)\\]】]*[)\\]】]",
        RegexOption.IGNORE_CASE,
    )

    /** "Raisa - Bila (Official Video)" → ("Raisa", "Bila"); a title without " - " keeps its artist unknown. */
    fun splitVideoTitle(name: String): Pair<String?, String> {
        val clean = name.replace(VideoWords, "").trim()
        val dash = Regex("\\s+[-–—|]\\s+").find(clean) ?: return null to clean.ifEmpty { name }
        val artist = clean.substring(0, dash.range.first).trim()
        // "Title | Official 4K Video": the part after the bar is about the video, not the song.
        val title = clean.substring(dash.range.last + 1)
            .replace(Regex("\\s+[|｜]\\s+[^|｜]*(official|video|lyric|lirik|audio|remaster|visuali[sz]er|mv)[^|｜]*$", RegexOption.IGNORE_CASE), "")
            .trim()
        return if (artist.isEmpty() || title.isEmpty()) null to clean else artist to title
    }

    fun song(id: String, title: String, artist: String, durationMs: Long, cover: String?): Song = Song(
        id = remoteId(YouTubePrefix + id),
        title = title,
        artist = artist,
        album = "",
        albumArtist = "",
        albumId = remoteId("ytalbum:$id"),
        durationMs = durationMs,
        track = 0,
        disc = 0,
        year = 0,
        mime = "",
        path = YouTubePrefix + id,
        coverId = cover,
    )

    private val VideoIdPattern = Regex("(?:[?&]v=|youtu\\.be/|/shorts/)([A-Za-z0-9_-]{11})")

    fun videoId(url: String?): String? = url?.let { VideoIdPattern.find(it)?.groupValues?.get(1) }

    /** YouTube Music covers come small ("=w120-h120-…"); ask for a big square one. */
    fun bigCover(url: String): String =
        if (url.contains("googleusercontent.com")) url.replace(Regex("=w\\d+-h\\d+.*$"), "=w544-h544-l90-rj") else url

    // ── The audio link of a song ──

    private class Resolved(val url: String, val maxKbps: Int, val time: Long)

    private val links = ConcurrentHashMap<String, Resolved>()
    private val requestNumber = AtomicLong()

    /**
     * Forget a song's link (it expired or was refused), so the next try fetches a new one. [switchWay]: it was refused
     * again, so the way that made it is left alone for a while and the other one goes first.
     */
    fun forget(id: String, switchWay: Boolean = false) {
        val known = links.remove(id) ?: return
        val vision = known.url in visionLinks
        if (vision) YouTubeVision.forgetVisitor()
        if (switchWay) {
            val until = System.currentTimeMillis() + 10 * 60_000L
            if (vision) visionRefusedUntil = until else newPipeBlockedUntil = until
        }
    }

    /** Links made by [YouTubeVision]: fetched with its User-Agent and a plain GET. */
    private val visionLinks: MutableSet<String> = ConcurrentHashMap.newKeySet()

    /** True for a link that is fetched with a plain GET request (made by [YouTubeVision]). */
    fun usesGet(url: String) = url.substringBefore("&range=").substringBefore("&rn=") in visionLinks

    /** A way YouTube refused lately goes second for a while, so songs start without waiting. */
    @Volatile
    private var newPipeBlockedUntil = 0L
    @Volatile
    private var visionRefusedUntil = 0L

    /**
     * The audio link of a video, the best up to [maxKbps] (0 = no limit). YouTube's visionOS client goes first (YouTube
     * lets it through on most networks, as on Windows and Linux); NewPipe is the second way.
     */
    fun audioUrl(id: String, maxKbps: Int): String {
        links[id]?.let { if (it.maxKbps == maxKbps && System.currentTimeMillis() - it.time < 2 * 3600_000L) return it.url }
        val now = System.currentTimeMillis()
        val visionFirst = now >= visionRefusedUntil || now < newPipeBlockedUntil
        val ways: List<() -> String> = if (visionFirst) listOf({ byVision(id, maxKbps) }, { byNewPipeKept(id, maxKbps) })
        else listOf({ byNewPipeKept(id, maxKbps) }, { byVision(id, maxKbps) })
        var problem: Exception? = null
        for (way in ways) {
            try {
                return way()
            } catch (e: Exception) {
                if (problem == null) problem = e else problem.addSuppressed(e)
            }
        }
        throw problem ?: IOException("No audio stream for this song")
    }

    private fun byNewPipeKept(id: String, maxKbps: Int): String {
        val url = try {
            byNewPipe(id, maxKbps)
        } catch (e: Exception) {
            if (YouTubeVision.isBlocked(e)) newPipeBlockedUntil = System.currentTimeMillis() + 15 * 60_000L
            throw e
        }
        links[id] = Resolved(url, maxKbps, System.currentTimeMillis())
        return url
    }

    private fun byNewPipe(id: String, maxKbps: Int): String {
        init()
        val info = StreamInfo.getInfo(ServiceList.YouTube, "https://www.youtube.com/watch?v=$id")
        val streams = info.audioStreams.filter { it.deliveryMethod == DeliveryMethod.PROGRESSIVE_HTTP && it.isUrl }
        // Dubbed videos have several languages; keep the original one.
        val original = streams.filter { it.audioTrackType == null || it.audioTrackType == AudioTrackType.ORIGINAL }.ifEmpty { streams }
        val best = pick(original, maxKbps) ?: throw IOException("No audio stream for this song")
        return best.content
    }

    private fun byVision(id: String, maxKbps: Int): String {
        val url = YouTubeVision.audioUrl(id, maxKbps)
        visionLinks.add(url)
        links[id] = Resolved(url, maxKbps, System.currentTimeMillis())
        return url
    }

    private fun pick(streams: List<AudioStream>, maxKbps: Int): AudioStream? {
        val sorted = streams.sortedByDescending { it.averageBitrate }
        if (maxKbps <= 0) return sorted.firstOrNull()
        return sorted.firstOrNull { it.averageBitrate in 1..maxKbps } ?: sorted.lastOrNull()
    }

    /** Turns "ytm:<id>" into the request the player sends to YouTube's servers (the way NewPipe's player does). */
    @UnstableApi
    fun resolve(spec: DataSpec, maxKbps: Int): DataSpec {
        val id = spec.uri.schemeSpecificPart ?: throw IOException("No video ID")
        val url = audioUrl(id, maxKbps)
        // The part of the file goes in the link ("&range=from-to") instead of a Range header, as YouTube's own apps
        // do: after a while YouTube refuses the header (HTTP 403) but still accepts the link.
        val size = Regex("[?&]clen=(\\d+)").find(url)?.groupValues?.get(1)?.toLongOrNull()
        // Links of the second way are plain GET requests, as in the Windows and Linux versions.
        val vision = url in visionLinks
        val method = if (vision) DataSpec.HTTP_METHOD_GET else DataSpec.HTTP_METHOD_POST
        val body = if (vision) null else StreamBody
        if (size != null && size > 0 && spec.position < size) {
            val end = if (spec.length != androidx.media3.common.C.LENGTH_UNSET.toLong()) minOf(size, spec.position + spec.length) - 1 else size - 1
            return spec.buildUpon()
                .setUri(Uri.parse(url + "&range=" + spec.position + "-" + end + "&rn=" + requestNumber.incrementAndGet()))
                .setPosition(0)
                .setLength(androidx.media3.common.C.LENGTH_UNSET.toLong())
                .setHttpMethod(method)
                .setHttpBody(body)
                .setHttpRequestHeaders(HashMap(spec.httpRequestHeaders) + streamHeaders(url))
                .build()
        }
        return spec.buildUpon()
            .setUri(Uri.parse(url + "&rn=" + requestNumber.incrementAndGet()))
            .setHttpMethod(method)
            .setHttpBody(body)
            .setHttpRequestHeaders(HashMap(spec.httpRequestHeaders) + streamHeaders(url))
            .build()
    }

    /** Stream links are fetched with a POST request with this body. */
    val StreamBody = byteArrayOf(0x78, 0)

    /** The headers YouTube expects with a stream link from the client that made it. */
    fun streamHeaders(url: String): Map<String, String> {
        val headers = HashMap<String, String>()
        if (url.substringBefore("&range=").substringBefore("&rn=") in visionLinks) {
            headers["User-Agent"] = YouTubeVision.agent
            return headers
        }
        headers["User-Agent"] = if (YoutubeParsingHelper.isVisionOsStreamingUrl(url)) YoutubeParsingHelper.getVisionOsUserAgent(null) else BrowserAgent
        if (YoutubeParsingHelper.isWebStreamingUrl(url)) {
            headers["Origin"] = "https://www.youtube.com"
            headers["Referer"] = "https://www.youtube.com"
        }
        headers["TE"] = "trailers"
        return headers
    }

    // Saving the songs the user keeps (favorites, playlists, recently played).
    fun toJson(songs: Collection<Song>): String {
        val array = JSONArray()
        songs.forEach { s ->
            array.put(
                JSONObject().put("id", idOf(s) ?: s.path).put("path", s.path).put("title", s.title).put("album", s.album).put("artist", s.artist)
                    .put("duration", s.durationMs).put("cover", s.coverId ?: "")
            )
        }
        return array.toString()
    }

    fun fromJson(text: String): List<Song> = try {
        val array = JSONArray(text)
        (0 until array.length()).mapNotNull { i ->
            val o = array.getJSONObject(i)
            val id = o.optString("id").ifEmpty { return@mapNotNull null }
            val path = o.optString("path")
            if (path.startsWith(AudiusPrefix)) {
                return@mapNotNull Audius.song(path.removePrefix(AudiusPrefix), o.optString("title"), o.optString("artist"),
                    o.optLong("duration"), o.optString("cover").ifEmpty { null })
            }
            if (path.startsWith(JamendoPrefix)) {
                return@mapNotNull Jamendo.song(path.removePrefix(JamendoPrefix), o.optString("title"), o.optString("artist"),
                    o.optString("album"), o.optLong("duration"), o.optString("cover").ifEmpty { null })
            }
            song(id, o.optString("title"), o.optString("artist"), o.optLong("duration"), o.optString("cover").ifEmpty { null })
        }
    } catch (e: Exception) {
        emptyList()
    }

    /** NewPipeExtractor's HTTP requests. */
    private object Fetcher : Downloader() {
        override fun execute(request: Request): Response {
            val connection = URL(request.url()).openConnection() as HttpURLConnection
            try {
                connection.connectTimeout = 15000
                connection.readTimeout = 20000
                connection.requestMethod = request.httpMethod()
                connection.setRequestProperty("User-Agent", BrowserAgent)
                for ((name, values) in request.headers()) {
                    values.forEachIndexed { i, value ->
                        if (i == 0) connection.setRequestProperty(name, value) else connection.addRequestProperty(name, value)
                    }
                }
                val body = request.dataToSend()
                if (body != null) {
                    connection.doOutput = true
                    connection.setFixedLengthStreamingMode(body.size)
                    connection.outputStream.use { it.write(body) }
                }
                val code = connection.responseCode
                if (code == 429) throw ReCaptchaException("YouTube asks to confirm you are not a bot", request.url())
                val raw = (if (code >= 400) connection.errorStream else connection.inputStream)
                val input = if (raw != null && connection.contentEncoding.equals("gzip", true)) GZIPInputStream(raw) else raw
                val text = input?.bufferedReader()?.use { it.readText() } ?: ""
                val headers = connection.headerFields.filterKeys { it != null }
                return Response(code, connection.responseMessage, headers, text, connection.url.toString())
            } finally {
                connection.disconnect()
            }
        }
    }
}
