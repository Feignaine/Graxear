package io.github.feignaine.graxear

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assume.assumeTrue
import org.junit.Test
import java.io.ByteArrayOutputStream
import java.io.File

class LyricsTest {
    private val lrc = "[ar:Someone]\r\n[00:01.50]Satu\r\n[00:04]Dua\r\n[00:03.5][00:09.250]Reff\r\n[01:02:30]<01:02.30>Kata <01:03.00>demi kata"

    private fun readTags(bytes: ByteArray): String? {
        val file = File.createTempFile("graxear", ".bin")
        try {
            file.writeBytes(bytes)
            return file.inputStream().channel.use { TagLyrics.read(it) }
        } finally {
            file.delete()
        }
    }

    @Test fun parsesTimes() {
        val lyrics = Lrc.parse(lrc)!!
        assertTrue(lyrics.synced)
        assertEquals(listOf(1500L, 3500L, 4000L, 9250L, 62300L), lyrics.lines.map { it.timeMs })
        assertEquals(listOf("Satu", "Reff", "Dua", "Reff", "Kata demi kata"), lyrics.lines.map { it.text })
    }

    @Test fun findsTheCurrentLine() {
        val lyrics = Lrc.parse(lrc)!!
        assertEquals(listOf(-1, 0, 1, 2, 4), listOf(0L, 1500L, 3999L, 9000L, 999999L).map { lyrics.indexAt(it) })
    }

    @Test fun offsetAndPlain() {
        assertEquals(1000L, Lrc.parse("[offset:+500]\n[00:01.50]x")!!.lines[0].timeMs)
        val plain = Lrc.parse("\nsatu\n\n[Chorus]\ndua\n")!!
        assertFalse(plain.synced)
        assertEquals(listOf("satu", "", "[Chorus]", "dua"), plain.lines.map { it.text })
        assertNull(Lrc.parse("[ar:x]\n\n"))
        val lines = listOf(LyricLine(61_005, "a"), LyricLine(3_600_000, "b"))
        assertEquals(lines, Lrc.parse(Lrc.format(lines))!!.lines)
    }

    @Test fun decodesText() {
        assertEquals("é", Lrc.decode("é".toByteArray()))
        assertEquals("é", Lrc.decode(byteArrayOf(0xE9.toByte())))
        assertEquals("é", Lrc.decode(byteArrayOf(0xFF.toByte(), 0xFE.toByte(), 0xE9.toByte(), 0)))
    }

    private fun id3(version: Int, vararg frames: Pair<String, ByteArray>): ByteArray {
        val body = ByteArrayOutputStream()
        for ((id, data) in frames) {
            body.write(id.toByteArray())
            val s = data.size
            body.write(if (version == 4) byteArrayOf((s shr 21 and 127).toByte(), (s shr 14 and 127).toByte(), (s shr 7 and 127).toByte(), (s and 127).toByte())
                else byteArrayOf((s shr 24).toByte(), (s shr 16).toByte(), (s shr 8).toByte(), s.toByte()))
            body.write(byteArrayOf(0, 0))
            body.write(data)
        }
        body.write(ByteArray(20))
        val n = body.size()
        return "ID3".toByteArray() + byteArrayOf(version.toByte(), 0, 0, 0, (n shr 14 and 127).toByte(), (n shr 7 and 127).toByte(), (n and 127).toByte()) + body.toByteArray()
    }

    @Test fun readsId3() {
        val title = "TIT2" to (byteArrayOf(3) + "x".repeat(300).toByteArray())
        val utf16 = byteArrayOf(1) + "eng".toByteArray() + "\uFEFFd\u0000\uFEFF$lrc".toByteArray(Charsets.UTF_16LE)
        assertEquals(lrc, readTags(id3(3, title, "USLT" to utf16)))
        val utf8 = byteArrayOf(3) + "eng\u0000$lrc".toByteArray()
        assertEquals(lrc, readTags(id3(4, title, "USLT" to utf8)))
        // Timed lyrics win over plain ones, whatever their order.
        val plain = "USLT" to (byteArrayOf(3) + "eng\u0000polos".toByteArray())
        val sylt = "SYLT" to (byteArrayOf(3) + "eng".toByteArray() + byteArrayOf(2, 1, 0) + "Ha".toByteArray() + byteArrayOf(0, 0, 0, 3, 0xE8.toByte()) +
            "lo".toByteArray() + byteArrayOf(0, 0, 0, 4, 0) + "\nDua".toByteArray() + byteArrayOf(0, 0, 0, 7, 0xD0.toByte()))
        assertEquals("[00:01.000]Halo\n[00:02.000]Dua", readTags(id3(3, plain, sylt)))
        assertEquals("polos", readTags(id3(3, plain)))
        assertNull(readTags(id3(3, title)))
        assertNull(readTags(ByteArray(5000) { (it * 7).toByte() }))
    }

    /** Files made by ffmpeg, in the folder GRAXEAR_TEST_MEDIA (set by the GitHub workflow). */
    @Test fun readsRealFiles() {
        val files = System.getenv("GRAXEAR_TEST_MEDIA")?.let { File(it).listFiles() }
        assumeTrue(files != null)
        assertEquals(setOf("flac", "mp3", "m4a", "ogg", "opus"), files!!.map { it.extension }.toSet())
        val expected = listOf(1000L, 3000L, 5500L)
        val found = files.associate { file -> file.extension to Lrc.parse(file.inputStream().channel.use { TagLyrics.read(it) } ?: "")?.lines?.map { it.timeMs } }
        assertEquals(files.associate { it.extension to expected }, found)
    }
}
