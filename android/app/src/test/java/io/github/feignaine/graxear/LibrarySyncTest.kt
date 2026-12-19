package io.github.feignaine.graxear

import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class LibrarySyncTest {
    private fun songFor(path: String): JSONObject = JSONObject().put("title", path.substringAfterLast('/')).put("artist", "").put("path", path)

    private fun resolveHere(song: JSONObject): String? = song.optString("videoId").takeIf { it.isNotEmpty() }?.let { "yt:$it" }

    @Test
    fun firstSyncSendsEverything() {
        val body = LibrarySync.request(listOf(Playlist("a", "Mine", listOf("/m/1.flac"))), setOf("/m/1.flac"), null, 5, ::songFor)
        assertTrue(body.getBoolean("first"))
        assertEquals(1, body.getJSONArray("changed").length())
        assertEquals(5L, body.getJSONArray("changed").getJSONObject(0).getLong("at"))
        assertEquals(1, body.getJSONObject("favorites").getJSONArray("added").length())
    }

    @Test
    fun onlyChangesAfterwards() {
        val reply = JSONObject().put("version", 3).put("playlists", JSONArray()
            .put(JSONObject().put("id", "a").put("name", "Mine").put("songs", JSONArray()
                .put(JSONObject().put("title", "Song").put("artist", "X").put("videoId", "dQw4w9WgXcQ"))
                .put(JSONObject().put("title", "Far away").put("artist", "Y").put("path", "C:\\Music\\far.flac"))))
            .put(JSONObject().put("id", "b").put("name", "Other").put("songs", JSONArray())))
            .put("favorites", JSONArray().put(JSONObject().put("title", "Song").put("artist", "X").put("videoId", "dQw4w9WgXcQ")))
        val applied = LibrarySync.apply(reply, emptyList(), emptySet(), "me", ::resolveHere)
        assertEquals(listOf("yt:dQw4w9WgXcQ"), applied.playlists[0].paths)
        assertEquals(setOf("yt:dQw4w9WgXcQ"), applied.favorites)

        // Nothing changed: nothing is sent.
        val quiet = LibrarySync.request(applied.playlists, applied.favorites, applied.snapshot, 9, ::songFor)
        assertFalse(quiet.has("first"))
        assertEquals(0, quiet.getJSONArray("changed").length())
        assertEquals(0, quiet.getJSONArray("deleted").length())
        assertEquals(0, quiet.getJSONObject("favorites").getJSONArray("added").length())

        // A song added, one playlist deleted, the favorite removed.
        val edited = listOf(applied.playlists[0].copy(paths = applied.playlists[0].paths + "/m/new.flac", changedAt = 7))
        val body = LibrarySync.request(edited, emptySet(), applied.snapshot, 9, ::songFor)
        val changed = body.getJSONArray("changed")
        assertEquals(1, changed.length())
        assertEquals(7L, changed.getJSONObject(0).getLong("at"))
        val titles = (0 until 3).map { changed.getJSONObject(0).getJSONArray("songs").getJSONObject(it).getString("title") }
        assertEquals(listOf("Song", "Far away", "new.flac"), titles)
        assertEquals("b", body.getJSONArray("deleted").getJSONObject(0).getString("id"))
        assertEquals("v:dQw4w9WgXcQ", body.getJSONObject("favorites").getJSONArray("removed").getString(0))
    }

    @Test
    fun snapshotOfAnotherAccountIsNotUsed() {
        val snapshot = JSONObject().put("account", "alice").put("playlists", JSONObject())
        assertEquals(null, LibrarySync.mine(snapshot, "bob"))
        assertEquals(snapshot, LibrarySync.mine(snapshot, "alice"))
    }
}

/** Two devices against `wrangler dev` (DEV_LOG_CODES=1): GRAXIFY_ACCOUNT_URL and GRAXIFY_WRANGLER_LOG must be set. */
class LibrarySyncLiveTest {
    @Test
    fun twoDevices() {
        val url = System.getenv("GRAXIFY_ACCOUNT_URL")
        val log = System.getenv("GRAXIFY_WRANGLER_LOG")
        org.junit.Assume.assumeTrue(url != null && log != null)
        AccountApi.server = url!!
        val email = "sync-" + java.lang.Long.toHexString(System.nanoTime()) + "@example.com"
        AccountApi.call("POST", "/auth/start", JSONObject().put("email", email), null)
        var code: String? = null
        repeat(50) {
            if (code == null) {
                code = Regex("DEV sign-in code for " + Regex.escape(email) + ": (\\d{6})").findAll(java.io.File(log!!).readText()).lastOrNull()?.groupValues?.get(1)
                if (code == null) Thread.sleep(200)
            }
        }
        val token = AccountApi.call("POST", "/auth/verify", JSONObject().put("email", email).put("code", code), null).getString("token")
        fun resolve(song: JSONObject): String? = song.optString("videoId").takeIf { it.isNotEmpty() }?.let { "yt:$it" }
            ?: song.optString("path").takeIf { it.startsWith("/phone/") }

        // Phone A makes a playlist.
        val aList = listOf(Playlist("pa", "Road", listOf("yt:dQw4w9WgXcQ", "/phone/a.mp3")))
        var aReply = AccountApi.call("POST", "/me/sync", LibrarySync.request(aList, setOf("yt:dQw4w9WgXcQ"), null, System.currentTimeMillis()) {
            if (it.startsWith("yt:")) JSONObject().put("title", "Rick").put("artist", "R").put("videoId", it.removePrefix("yt:"))
            else JSONObject().put("title", "A").put("artist", "").put("path", it)
        }, token)
        val a = LibrarySync.apply(aReply, aList, setOf("yt:dQw4w9WgXcQ"), "me", ::resolve)

        // Phone B signs in: it gets the playlist, without the file that is only on A.
        val bReply = AccountApi.call("POST", "/me/sync", LibrarySync.request(emptyList(), emptySet(), null, System.currentTimeMillis()) { JSONObject() }, token)
        val b = LibrarySync.apply(bReply, emptyList(), emptySet(), "me") { song -> song.optString("videoId").takeIf { it.isNotEmpty() }?.let { "yt:$it" } }
        assertEquals(listOf("yt:dQw4w9WgXcQ"), b.playlists.single().paths)
        assertEquals(setOf("yt:dQw4w9WgXcQ"), b.favorites)

        // B renames it; A sees the new name and keeps its own file in it.
        val renamed = listOf(b.playlists.single().copy(name = "Road 2", changedAt = System.currentTimeMillis()))
        AccountApi.call("POST", "/me/sync", LibrarySync.request(renamed, b.favorites, b.snapshot, System.currentTimeMillis()) { JSONObject() }, token)
        aReply = AccountApi.call("POST", "/me/sync", LibrarySync.request(a.playlists, a.favorites, a.snapshot, System.currentTimeMillis()) { JSONObject() }, token)
        val a2 = LibrarySync.apply(aReply, a.playlists, a.favorites, "me", ::resolve)
        assertEquals("Road 2", a2.playlists.single().name)
        assertEquals(listOf("yt:dQw4w9WgXcQ", "/phone/a.mp3"), a2.playlists.single().paths)

        // A deletes it; it is gone on the account.
        val gone = AccountApi.call("POST", "/me/sync", LibrarySync.request(emptyList(), emptySet(), a2.snapshot, System.currentTimeMillis()) { JSONObject() }, token)
        assertEquals(0, gone.getJSONArray("playlists").length())
        assertEquals(0, gone.getJSONArray("favorites").length())
    }
}
