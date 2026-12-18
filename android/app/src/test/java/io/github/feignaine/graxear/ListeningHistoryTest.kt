package io.github.feignaine.graxear

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Test
import java.io.ByteArrayOutputStream
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

class ListeningHistoryTest {
    private val spotify = """[
        {"endTime":"2026-11-01 10:00","artistName":"Queen","trackName":"Bohemian Rhapsody","msPlayed":354000},
        {"endTime":"2026-11-02 10:00","artistName":"Queen","trackName":"Bohemian Rhapsody","msPlayed":354000},
        {"endTime":"2026-11-03 10:00","artistName":"Skip","trackName":"Skipped","msPlayed":3000}]"""
    private val extended = """[
        {"ts":"2026-12-01T12:00:00Z","ms_played":233000,"master_metadata_track_name":"Shape of You","master_metadata_album_artist_name":"Ed Sheeran"},
        {"ts":"2026-12-02T12:00:00Z","ms_played":1500000,"master_metadata_track_name":null,"episode_name":"A podcast"}]"""
    private val takeout = """[
        {"header":"YouTube Music","title":"Watched Never Gonna Give You Up","titleUrl":"https://music.youtube.com/watch?v=dQw4w9WgXcQ","subtitles":[{"name":"Rick Astley - Topic"}],"time":"2026-12-18T15:00:00.000Z"},
        {"header":"YouTube","title":"Watched cooking","titleUrl":"https://www.youtube.com/watch?v=abcdefghijk","time":"2026-12-18T16:00:00.000Z"}]"""
    private val html = "<div class=\"outer-cell mdl-cell\"><p>YouTube Music<br></p>Menonton&nbsp;<a href=\"https://music.youtube.com/watch?v=fJ9rUzIMcZQ\">Bohemian Rhapsody (Remastered 2011)</a><br><a href=\"https://www.youtube.com/channel/x\">Queen - Topic</a><br>18 Des 2026</div>" +
        "<div class=\"outer-cell\">Menonton <a href=\"https://www.youtube.com/watch?v=abcdefghijk\">Not music</a></div>"
    private val apple = "\"Country\",\"Date Played\",\"Play Duration Milliseconds\",\"Play Count\",\"Skip Count\",\"Track Description\"\n" +
        "\"IDN\",\"20261210\",\"800000\",\"4\",\"0\",\"Coldplay - Yellow\"\n\"IDN\",\"20261211\",\"3000\",\"0\",\"1\",\"Someone - Skipped\"\n"

    private fun read(vararg files: Pair<String, ByteArray>): List<HeardSong> {
        val reader = ListeningHistory.Reader()
        files.forEach { (name, bytes) -> reader.read(name, bytes.inputStream()) }
        return reader.result
    }

    private fun zip(vararg entries: Pair<String, ByteArray>): ByteArray {
        val out = ByteArrayOutputStream()
        ZipOutputStream(out).use { z -> entries.forEach { (name, bytes) -> z.putNextEntry(ZipEntry(name)); z.write(bytes); z.closeEntry() } }
        return out.toByteArray()
    }

    @Test
    fun readsSpotify() {
        val songs = read("StreamingHistory_music_0.json" to spotify.toByteArray(), "Streaming_History_Audio_2026.json" to extended.toByteArray())
        assertEquals(2, songs.size)
        assertEquals(2, songs.first { it.title == "Bohemian Rhapsody" }.plays)
        assertEquals(ListeningHistory.time("2026-12-01T12:00:00Z"), songs.first { it.title == "Shape of You" }.last)
    }

    @Test
    fun readsTakeout() {
        val json = read("watch-history.json" to takeout.toByteArray())
        assertEquals(1, json.size)
        assertEquals("Never Gonna Give You Up", json[0].title)
        assertEquals("Rick Astley", json[0].artist)
        assertEquals("dQw4w9WgXcQ", json[0].videoId)
        val page = read("histori tontonan.html" to html.toByteArray())
        assertEquals(1, page.size)
        assertEquals("Queen", page[0].artist)
        assertEquals("fJ9rUzIMcZQ", page[0].videoId)
    }

    @Test
    fun readsAppleInsideZips() {
        val inner = zip("Apple Music Activity/Apple Music - Play History Daily Tracks.csv" to apple.toByteArray())
        val outer = zip("Apple Media Services information.zip" to inner, "Photos/readme.json" to "[1]".toByteArray())
        val songs = read("export.zip" to outer)
        assertEquals(1, songs.size)
        assertEquals("Coldplay", songs[0].artist)
        assertEquals("Yellow", songs[0].title)
        assertEquals(4, songs[0].plays)
    }

    @Test
    fun mergesAndChooses() {
        val songs = read("a.json" to spotify.toByteArray(), "b.html" to html.toByteArray(), "c.json" to takeout.toByteArray())
        val queen = songs.first { it.title == "Bohemian Rhapsody" }
        assertEquals(3, queen.plays)
        assertEquals("fJ9rUzIMcZQ", queen.videoId)
        val (top, recent) = ListeningHistory.choose(songs)
        assertEquals("Bohemian Rhapsody", top[0].title)
        assertEquals(2, recent.size)
        assertNotNull(ListeningHistory.wanted(queen).found)
    }
}
