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
