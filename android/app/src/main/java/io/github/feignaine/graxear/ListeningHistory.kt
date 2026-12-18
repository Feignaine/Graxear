package io.github.feignaine.graxear

import org.json.JSONArray
import org.json.JSONObject
import java.io.ByteArrayInputStream
import java.io.InputStream
import java.time.Instant
import java.time.LocalDate
import java.time.LocalDateTime
import java.time.OffsetDateTime
import java.time.ZoneOffset
import java.time.format.DateTimeFormatter
import java.util.zip.ZipInputStream

/** One song from someone's listening history, every play of it added up. [videoId] is set when YouTube Music names the song itself. */
class HeardSong(val title: String, val artist: String) {
    var videoId: String? = null
    var plays = 0
    var last = 0L
}

/**
 * Listening history from Spotify (account data or extended history), YouTube Music (Google Takeout) and Apple Music.
 * Files can be picked as they are or inside the export's .zip (Apple sends a zip inside a zip).
 */
object ListeningHistory {
    const val Top = 50
    const val Recent = 50
    private const val LargestFile = 200L * 1024 * 1024
    private const val ShortestPlayMs = 30000.0   // shorter plays are skips, as Spotify counts them
    private val WatchedWords = listOf(
        "Watched ", "Menonton ", "Ditonton ", "Visto ", "Has visto ", "Vu ", "Vous avez regardé ", "Angesehen: ",
        "hat angesehen ", "Assistiu a ", "Assistiu ", "Hai guardato ", "Bekeken: ", "Просмотрено: ", "İzlendi: ", "Đã xem ",
    )
    private val HtmlSong = Regex("<a href=\"https://music\\.youtube\\.com/watch\\?v=([\\w-]{11})[^\"]*\">([^<]*)</a>(?:\\s*<br>\\s*<a [^>]*>([^<]*)</a>)?")

    class Reader {
        private val songs = LinkedHashMap<String, HeardSong>()
        private var order = 0

        val result: List<HeardSong> get() = songs.values.toList()

        /** A file as picked: a .zip is opened, anything else is read by what is in it. */
        fun read(name: String, input: InputStream) {
            if (name.endsWith(".zip", ignoreCase = true)) readZip(input, 0)
            else text(input.readBytes().toString(Charsets.UTF_8))
        }

        private fun readZip(input: InputStream, depth: Int) {
            val zip = ZipInputStream(input)
            while (true) {
                val entry = zip.nextEntry ?: break
                if (entry.isDirectory || entry.size > LargestFile) continue
                val path = entry.name
                val kind = path.substringAfterLast('.', "").lowercase()
                if (kind == "zip" && depth < 2) {
                    val inner = zip.readBytes()
                    try { readZip(ByteArrayInputStream(inner), depth + 1) } catch (e: java.util.zip.ZipException) { }
                } else if (kind in setOf("json", "html", "csv") && looksLikeHistory(path)) {
                    text(zip.readBytes().toString(Charsets.UTF_8))
                }
            }
        }

        /** What a file is follows from what is in it: Takeout names files in the account's language. */
        fun text(raw: String) {
            val text = raw.trimStart('\uFEFF', ' ', '\r', '\n', '\t')
            when {
                text.startsWith("[") -> json(text)
                text.startsWith("<") -> takeoutHtml(text)
                else -> appleCsv(text)
            }
        }

        private fun json(text: String) {
            val items = try { JSONArray(text) } catch (e: Exception) { return }
            for (i in 0 until items.length()) {
                val item = items.optJSONObject(i) ?: continue
                when {
                    // Spotify account data: StreamingHistory_music_0.json
                    item.has("trackName") -> if (item.optDouble("msPlayed", 0.0) >= ShortestPlayMs)
                        add(item.str("trackName"), item.str("artistName"), null, time(item.str("endTime")))
                    // Spotify extended history: Streaming_History_Audio_2024.json; podcasts have no track name.
                    item.has("master_metadata_track_name") -> if (item.optDouble("ms_played", 0.0) >= ShortestPlayMs)
                        add(item.str("master_metadata_track_name"), item.str("master_metadata_album_artist_name"), null, time(item.str("ts")))
                    // Google Takeout watch-history.json; plain YouTube videos are not music and are left out.
                    item.has("titleUrl") -> {
                        val link = item.str("titleUrl")
                        if (item.str("header") != "YouTube Music" && !link.contains("music.youtube.com")) continue
                        val id = Regex("[?&]v=([\\w-]{11})").find(link)?.groupValues?.get(1) ?: continue
                        val artist = item.optJSONArray("subtitles")?.optJSONObject(0)?.str("name") ?: ""
                        add(watchedTitle(item.str("title")), channel(artist), id, time(item.str("time")))
                    }
                }
            }
        }

        /** The HTML watch-history lists the newest first; its dates are in the account's language, so the order is used. */
        private fun takeoutHtml(text: String) {
            val newest = System.currentTimeMillis()
            for (cell in text.split("class=\"outer-cell")) {
                val m = HtmlSong.find(cell) ?: continue
                order++
                add(unescape(m.groupValues[2]), channel(unescape(m.groupValues[3])), m.groupValues[1], newest - order * 60_000L)
            }
        }

        /** Apple: "Apple Music - Play History Daily Tracks.csv" (a row per song per day) or the older "Play Activity" file. */
        private fun appleCsv(text: String) {
            val lines = text.lines().filter { it.isNotBlank() }
            if (lines.size < 2) return
            val header = PlaylistImport.splitCsv(lines[0], ',').map { it.trim().lowercase() }
            fun column(vararg names: String) = names.map { header.indexOf(it) }.firstOrNull { it >= 0 } ?: -1
            val description = column("track description")
            val title = column("song name", "track name", "title", "content name")
            val artist = column("artist name", "artist", "container artist name")
            val date = column("date played", "event start timestamp", "event received timestamp", "last played date")
            val duration = column("play duration milliseconds")
            val count = column("play count")
            if (description < 0 && title < 0) return
            for (line in lines.drop(1)) {
                val cells = PlaylistImport.splitCsv(line, ',')
                fun cell(i: Int) = cells.getOrNull(i)?.trim() ?: ""
                var songTitle = cell(title)
                var songArtist = cell(artist)
                if (songTitle.isEmpty() && description >= 0) {
                    // "Artist - Title"; the artist can hold " - " too, the title seldom does.
                    val both = cell(description)
                    val split = both.indexOf(" - ")
                    if (split < 0) continue
                    songArtist = both.substring(0, split)
                    songTitle = both.substring(split + 3)
                }
                var plays = 1
                if (count >= 0) {
                    // Daily rows add up the plays of that day; skipped plays are not in the count.
                    plays = cell(count).toDoubleOrNull()?.toInt() ?: 0
                    if (plays < 1) continue
                } else if (duration >= 0 && (cell(duration).toDoubleOrNull() ?: ShortestPlayMs) < ShortestPlayMs) continue
                add(songTitle, songArtist, null, time(cell(date)), plays)
            }
        }

        private fun add(rawTitle: String, rawArtist: String, id: String?, whenMs: Long, plays: Int = 1) {
            val title = rawTitle.trim()
            val artist = rawArtist.trim()
            if (title.isEmpty() || title.startsWith("http", ignoreCase = true)) return
            val key = PlaylistImport.simplify(artist) + "|" + PlaylistImport.simplify(title)
            if (key == "|") return
            val song = songs.getOrPut(key) { HeardSong(title, artist) }
            song.plays += plays
            if (whenMs > song.last) song.last = whenMs
            if (song.videoId == null) song.videoId = id
        }
    }

    /** The most played songs and the latest ones. */
    fun choose(songs: List<HeardSong>): Pair<List<HeardSong>, List<HeardSong>> {
        val top = songs.sortedWith(compareByDescending<HeardSong> { it.plays }.thenByDescending { it.last }).take(Top)
        val recent = songs.sortedWith(compareByDescending<HeardSong> { it.last }.thenByDescending { it.plays }).take(Recent)
        return top to recent
    }

    fun wanted(song: HeardSong): WantedSong = WantedSong(song.title, song.artist, 0.0,
        song.videoId?.let { YouTube.song(it, song.title, song.artist, 0, "https://i.ytimg.com/vi/$it/hqdefault.jpg") })

    private fun looksLikeHistory(path: String) =
        Regex("streaming|history|histori|riwayat|youtube|play activity|play history|endsong", RegexOption.IGNORE_CASE).containsMatchIn(path)

    private fun JSONObject.str(key: String): String = if (isNull(key)) "" else optString(key, "")

    private fun watchedTitle(title: String): String =
        WatchedWords.firstOrNull { title.startsWith(it, ignoreCase = true) }?.let { title.substring(it.length) } ?: title

    /** Songs come from the artist's "Artist - Topic" channel. */
    private fun channel(name: String) = name.trim().replace(Regex("\\s+-\\s+(Topic|Topik|Tema|Thème|Thema)$", RegexOption.IGNORE_CASE), "")

    private fun unescape(text: String) = text.replace("&amp;", "&").replace("&quot;", "\"").replace("&#39;", "'")
        .replace("&lt;", "<").replace("&gt;", ">").replace("&nbsp;", " ")

    fun time(text: String): Long {
        val value = text.trim()
        if (value.isEmpty()) return 0
        return try {
            when {
                Regex("^\\d{8}$").matches(value) -> LocalDate.parse(value, DateTimeFormatter.BASIC_ISO_DATE).atStartOfDay().toInstant(ZoneOffset.UTC).toEpochMilli()
                Regex("^\\d{4}-\\d{2}-\\d{2} \\d{2}:\\d{2}$").matches(value) ->
                    LocalDateTime.parse(value, DateTimeFormatter.ofPattern("yyyy-MM-dd HH:mm")).toInstant(ZoneOffset.UTC).toEpochMilli()
                value.endsWith("Z") -> Instant.parse(value).toEpochMilli()
                else -> OffsetDateTime.parse(value).toInstant().toEpochMilli()
            }
        } catch (e: Exception) {
            0
        }
    }
}
