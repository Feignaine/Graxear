package io.github.feignaine.graxear

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assume.assumeTrue
import org.junit.Test

class PlaylistImportTest {
    @Test
    fun knowsPlaylistLinks() {
        assertTrue(PlaylistImport.understands("https://open.spotify.com/intl-id/playlist/37i9dQZF1DXcBWIGoYBM5M?si=x"))
        assertTrue(PlaylistImport.understands("https://music.youtube.com/playlist?list=OLAK5uy_abcdefghijk"))
        assertTrue(PlaylistImport.understands("https://music.apple.com/us/playlist/todays-hits/pl.f4d106fed2bd41149aaacabb233eb5eb"))
        assertFalse(PlaylistImport.understands("https://example.com/playlist"))
    }

    @Test
    fun readsSongLists() {
        val tune = PlaylistImport.fromText("Track name,Artist name,Album\n\"Hati-Hati di Jalan\",Tulus,Manusia\n")
        assertEquals(1, tune.size)
        assertEquals("Tulus", tune[0].artist)
        val exportify = PlaylistImport.fromText("\"Track Name\",\"Artist Name(s)\",\"Duration (ms)\"\n\"Kali Kedua\",\"Raisa\",\"236000\"\n")
        assertEquals(236.0, exportify[0].seconds, 0.01)
        val text = PlaylistImport.fromText("1. Tulus – Monokrom\nRaisa - Kali Kedua\n")
        assertEquals("Monokrom", text[0].title)
        assertEquals("Raisa", text[1].artist)
    }

    @Test
    fun comparesArtists() {
        assertTrue(PlaylistImport.artistsOverlap("Drake, Don Toliver", "Don Toliver"))
        assertFalse(PlaylistImport.artistsOverlap("nobody xyz", "YX"))
    }

    /** Talks to YouTube for real; runs only when GRAXIFY_LIVE_YT is set (in CI). */
    @Test
    fun importsForReal() {
        assumeTrue(System.getenv("GRAXIFY_LIVE_YT") != null)
        val (name, songs) = PlaylistImport.read("https://www.youtube.com/playlist?list=PLU4GTyMETaQ6_6ZSniBW8x5TGCju1B6RQ")
        println("YouTube playlist: $name · ${songs.size} songs · " + songs.take(3).joinToString { it.artist + " – " + it.title })
        assertTrue(songs.size > 500 && songs.all { it.found != null })

        val local = Song(1, "Monokrom", "Tulus", "", "", 0, 0, 0, 0, 0, "", "/music/monokrom.flac")
        val wanted = PlaylistImport.fromText("Raisa - Kali Kedua\nnobody xyz - zzqq nonexistent qqzz 12345\nTulus - Monokrom\n")
        val results = PlaylistImport.match(wanted, listOf(local)) { _, _ -> }
        println("Matched: " + results.map { it?.let { s -> s.artist + " – " + s.title + " " + s.path } })
        assertTrue(results[0]?.youtube == true)
        assertNull(results[1])
        assertEquals(local, results[2])

        for (link in listOf("https://open.spotify.com/playlist/37i9dQZF1DXcBWIGoYBM5M",
                "https://music.apple.com/us/playlist/todays-hits/pl.f4d106fed2bd41149aaacabb233eb5eb")) {
            try {
                val (title, list) = PlaylistImport.read(link)
                println("$title · ${list.size} songs · " + list.take(3).joinToString { it.artist + " – " + it.title })
                assertTrue(list.size >= 20)
            } catch (e: java.io.IOException) {
                println("SKIPPED $link: $e")
            }
        }
    }
}
