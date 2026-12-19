package io.github.feignaine.graxear

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.net.HttpURLConnection
import java.net.URL

/** Against the real YouTube, from this network (GitHub's runners are refused): set GRAXIFY_LIVE_YOUTUBE=1. */
class YouTubeVisionLiveTest {
    @Test
    fun audioLinkPlays() {
        org.junit.Assume.assumeTrue(System.getenv("GRAXIFY_LIVE_YOUTUBE") != null)
        for (kbps in listOf(0, 64)) {
            val url = YouTubeVision.audioUrl("dQw4w9WgXcQ", kbps)
            assertTrue(url, url.startsWith("https://") && "googlevideo" in url)
            val connection = URL("$url&range=0-4095").openConnection() as HttpURLConnection
            connection.setRequestProperty("User-Agent", YouTubeVision.agent)
            assertEquals(200, connection.responseCode)
            val bytes = connection.inputStream.use { it.readBytes() }
            assertEquals(4096, bytes.size)
            println("kbps limit $kbps: itag " + Regex("[?&]itag=(\\d+)").find(url)?.groupValues?.get(1) + ", first bytes OK")
        }
    }
}

/** Against the real Audius API: set GRAXIFY_LIVE_YOUTUBE=1 too. */
class AudiusLiveTest {
    @Test
    fun searchAndStream() {
        org.junit.Assume.assumeTrue(System.getenv("GRAXIFY_LIVE_YOUTUBE") != null)
        val songs = Audius.search("lofi")
        assertTrue(songs.size >= 5)
        val song = songs.first()
        assertTrue(song.audius && song.title.isNotEmpty() && song.durationMs > 0)
        val connection = URL(Audius.streamUrl(song.path.removePrefix(AudiusPrefix))).openConnection() as HttpURLConnection
        connection.setRequestProperty("Range", "bytes=0-4095")
        assertTrue(connection.responseCode in listOf(200, 206))
        assertEquals(4096, connection.inputStream.use { it.readBytes() }.size)
        println("Audius: " + song.title + " by " + song.artist + ", stream OK")
    }
}

/** Against the real Jamendo API: set GRAXIFY_LIVE_YOUTUBE=1 too. */
class JamendoLiveTest {
    @Test
    fun searchAndStream() {
        org.junit.Assume.assumeTrue(System.getenv("GRAXIFY_LIVE_YOUTUBE") != null)
        val songs = Jamendo.search("lofi")
        assertTrue(songs.size >= 5)
        val song = songs.first()
        assertTrue(song.jamendo && song.title.isNotEmpty() && song.durationMs > 0)
        val connection = URL(Jamendo.streamUrl(song.path.removePrefix(JamendoPrefix))).openConnection() as HttpURLConnection
        connection.setRequestProperty("Range", "bytes=0-4095")
        assertTrue(connection.responseCode in listOf(200, 206))
        assertEquals(4096, connection.inputStream.use { it.readBytes() }.size)
        println("Jamendo: " + song.title + " by " + song.artist + ", stream OK")
    }
}
