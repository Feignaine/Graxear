package io.github.feignaine.graxear

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Assume.assumeTrue
import org.junit.Test
import java.net.HttpURLConnection
import java.net.URL

class YouTubeTest {
    @Test
    fun findsVideoIds() {
        assertEquals("dQw4w9WgXcQ", YouTube.videoId("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=RDAMVM"))
        assertEquals("dQw4w9WgXcQ", YouTube.videoId("https://music.youtube.com/watch?v=dQw4w9WgXcQ"))
        assertEquals("dQw4w9WgXcQ", YouTube.videoId("https://youtu.be/dQw4w9WgXcQ"))
        assertEquals(null, YouTube.videoId("https://www.youtube.com/channel/UC123"))
    }

    @Test
    fun asksForBigCovers() {
        assertEquals(
            "https://lh3.googleusercontent.com/abc=w544-h544-l90-rj",
            YouTube.bigCover("https://lh3.googleusercontent.com/abc=w60-h60-l90-rj"),
        )
        assertEquals("https://i.ytimg.com/vi/x/hqdefault.jpg", YouTube.bigCover("https://i.ytimg.com/vi/x/hqdefault.jpg"))
    }

    @Test
    fun cleansVideoTitles() {
        assertEquals("Raisa" to "Bila", YouTube.splitVideoTitle("Raisa - Bila (Official Live Performance Video)"))
        assertEquals("Afgan & Raisa" to "Percayalah", YouTube.splitVideoTitle("Afgan & Raisa - Percayalah (Official Music Video)"))
        assertEquals("Anggi Marito" to "Tak Segampang Itu", YouTube.splitVideoTitle("Anggi Marito - Tak Segampang Itu [Official Lyric Video]"))
        assertEquals(null to "Terserah", YouTube.splitVideoTitle("Terserah"))
        assertEquals(null to "Kali Kedua (Acoustic)", YouTube.splitVideoTitle("Kali Kedua (Acoustic)"))
        assertEquals("POTRET" to "Belum Tentu", YouTube.splitVideoTitle("POTRET - Belum Tentu | Official 4K Remastered Video"))
        assertEquals("Virgoun" to "Surat Cinta Untuk Starla | A Love Letter To Starla", YouTube.splitVideoTitle("Virgoun - Surat Cinta Untuk Starla | A Love Letter To Starla"))
    }

    /** Talks to YouTube for real; runs only when GRAXIFY_LIVE_YT is set (in CI). */
    @Test
    fun searchesAndStreams() {
        assumeTrue(System.getenv("GRAXIFY_LIVE_YT") != null)
        val results = YouTube.search("Raisa Kali Kedua")
        println("Search: " + results.songs.take(5).joinToString { "${it.title} – ${it.artist} (${it.durationMs / 1000}s) ${it.coverId}" })
        assertTrue("no songs found", results.songs.isNotEmpty())
        val first = results.songs.first()
        assertTrue(first.title.isNotBlank() && first.artist.isNotBlank() && first.durationMs > 0)
        println("More: " + results.hasMore + " " + (if (results.hasMore) results.more().songs.size else 0))

        val id = YouTube.idOf(first)!!
        try {
            stream(id)
        } catch (e: Exception) {
            // YouTube refuses to play for data-center addresses such as GitHub's (both ways); phones are not affected.
            // The refusal can also come as a web page ("Got HTML document") instead of a message.
            val all = listOf(e) + e.suppressed
            val refused = all.any {
                it is org.schabi.newpipe.extractor.exceptions.SignInConfirmNotBotException || YouTubeVision.isBlocked(it) ||
                    it.message?.contains("HTML", ignoreCase = true) == true
            }
            if (!refused) throw e
            println("SKIPPED streaming: " + all.joinToString { it.message ?: it.toString() })
        }

        val radio = YouTube.radio(first)
        println("Radio: " + radio.size + " songs: " + radio.take(5).joinToString { it.title + " – " + it.artist })
        assertTrue("song radio is empty", radio.size > 5)
    }

    private fun stream(id: String) {
        for (limit in listOf(0, 64)) {
            val url = YouTube.audioUrl(id, limit)
            println("Stream ($limit kbps): " + url.substringBefore("?") + " itag=" + Regex("itag=(\\d+)").find(url)?.groupValues?.get(1))
            val connection = URL("$url&rn=1").openConnection() as HttpURLConnection
            YouTube.streamHeaders(url).forEach { (k, v) -> connection.setRequestProperty(k, v) }
            connection.setRequestProperty("Range", "bytes=0-199999")
            // Links of YouTube's visionOS client are plain GET requests; NewPipe's are POST requests with a body.
            if (!YouTube.usesGet(url)) {
                connection.requestMethod = "POST"
                connection.doOutput = true
                connection.outputStream.use { it.write(YouTube.StreamBody) }
            }
            val code = connection.responseCode
            val bytes = connection.inputStream.use { it.readBytes() }.size
            println("HTTP $code, ${connection.contentType}, $bytes bytes")
            assertTrue("HTTP $code", code == 200 || code == 206)
            assertTrue("only $bytes bytes", bytes > 50000)
        }
    }
}
