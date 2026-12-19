package io.github.feignaine.graxear

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import java.time.LocalDate
import java.time.ZoneOffset

const val CollabPrefix = "collab:"

val Playlist.collab: Boolean get() = id.startsWith(CollabPrefix)

/**
 * With friends: the song you play now (mutuals see it), top artists of the month on profiles, and playlists made
 * together. A playlist made together is kept here as a playlist with the id "collab:<id>", outside the library sync;
 * what the account sent last is remembered per song, so changes here go back as songs added and removed.
 */
class Social(private val app: AppState, private val scope: CoroutineScope) {
    private val account get() = app.account

    var friendsNow by mutableStateOf<List<JSONObject>>(emptyList())
        private set
    private var friendsAt = 0L
    private var friendsBusy = false

    private var nowSent: String? = null
    private var nowSentAt = 0L
    private var statsSentAt = 0L

    private class Mirror(val id: String) {
        var view: JSONObject? = null
        val keyByPath = LinkedHashMap<String, String>()
        var busy = false
        var again = false
    }

    private val mirrors = HashMap<String, Mirror>()
    /** Songs others added that are not here, found on YouTube Music once (null: not found). */
    private val found = HashMap<String, Song?>()
    private val searching = HashSet<String>()
    private var pulling = false

    /** What the account knows about a playlist made together, for the page: members and who made it. */
    var views by mutableStateOf<Map<String, JSONObject>>(emptyMap())
        private set

    val sharesActivity: Boolean get() = account.me?.optBoolean("showActivity", true) ?: true

    // ── Listening now and stats ──

    /** Called every few seconds while a song plays, with how long it was heard. */
    fun playing(song: Song, heardSeconds: Int) {
        if (!account.signedIn) return
        val now = System.currentTimeMillis()
        if (sharesActivity && heardSeconds >= 8 && (nowSent != song.path || now - nowSentAt > 5 * 60_000)) {
            nowSent = song.path
            nowSentAt = now
            account.call("PUT", "/me/now", JSONObject().put("song", songJson(song)), { }, { })
        }
        if (now - statsSentAt > 6 * 3600_000L) {
            statsSentAt = now
            sendStats()
        }
    }

    private fun sendStats() {
        val start = LocalDate.now(ZoneOffset.UTC).withDayOfMonth(1)
        val from = start.atStartOfDay(ZoneOffset.UTC).toInstant().toEpochMilli()
        val month = app.plays.all.filter { it.at >= from }
        if (month.isEmpty()) return
        val top = month.filter { it.artist.isNotEmpty() }.groupBy { it.artist.lowercase() }.values
            .sortedByDescending { it.size }.take(10)
            .map { JSONObject().put("name", it.first().artist).put("plays", it.size) }
        val body = JSONObject().put("month", start.toString().substring(0, 7))
            .put("minutes", month.sumOf { it.seconds.toLong() } / 60).put("topArtists", JSONArray(top))
        account.call("PUT", "/me/stats", body, { }, { })
    }

    fun setShowActivity(show: Boolean) {
        account.call("PATCH", "/me", JSONObject().put("showActivity", show), {
            nowSent = null
            if (show) statsSentAt = 0
            account.loadMe()
        })
    }

    // ── Friends listening ──

    fun loadActivity(force: Boolean = false) {
        if (!account.signedIn || friendsBusy) return
        if (!force && System.currentTimeMillis() - friendsAt < 60_000) return
        friendsBusy = true
        account.call("GET", "/friends/activity", null, { reply ->
            friendsBusy = false
            friendsAt = System.currentTimeMillis()
            val list = reply.optJSONArray("friends") ?: JSONArray()
            friendsNow = (0 until list.length()).mapNotNull { list.optJSONObject(it) }
        }, {
            friendsBusy = false
            friendsAt = System.currentTimeMillis()
        })
    }

    /** A song from the account: from this phone when it is here, or by its id online. */
    fun resolve(song: JSONObject): Song? {
        val wanted = AccountApi.wanted(song, app::songByPath)
        wanted.found?.let { return it }
        val title = PlaylistImport.simplify(wanted.title)
        if (title.isEmpty()) return null
        val artist = PlaylistImport.simplify(wanted.artist)
        return app.library.songs.firstOrNull {
            PlaylistImport.simplify(it.title) == title && (artist.isEmpty() || PlaylistImport.simplify(it.artist) == artist)
        }
    }

    fun play(song: JSONObject) {
        val here = resolve(song)
        if (here != null) {
            app.keep(listOf(here))
            app.player.play(listOf(here))
            return
        }
        val title = song.optString("title")
        app.toast(app.t("soFinding").format(title))
        scope.launch {
            val match = try {
                withContext(Dispatchers.IO) {
                    PlaylistImport.match(listOf(WantedSong(title, song.optString("artist"))), app.library.songs) { _, _ -> }.firstOrNull()
                }
            } catch (e: Exception) { null }
            if (match == null) app.toast(app.t("soNotFound").format(title)) else {
                app.keep(listOf(match))
                app.seen(listOf(match))
                app.player.play(listOf(match))
            }
        }
    }

    // ── Playlists made together ──

    private fun songJson(song: Song): JSONObject {
        val item = JSONObject().put("title", song.title).put("artist", song.artist)
        if (song.album.isNotEmpty()) item.put("album", song.album)
        if (song.durationMs > 0) item.put("duration", song.durationMs / 1000)
        if (song.youtube) item.put("videoId", song.path.removePrefix(YouTubePrefix)) else item.put("path", song.path)
        return item
    }

    private fun songForPath(path: String): JSONObject = app.songByPath(path)?.let(::songJson)
        ?: JSONObject().put("title", path.substringAfterLast('/').substringBeforeLast('.')).put("artist", "").put("path", path)

    /** The key the server gives a song (it keeps no file paths). */
    private fun key(song: JSONObject): String {
        val video = song.optString("videoId")
        if (video.length == 11) return "v:$video"
        val path = song.optString("path")
        if (path.startsWith(AudiusPrefix) || path.startsWith(JamendoPrefix)) return "p:$path"
        return "t:" + song.optString("artist").lowercase() + "|" + song.optString("title").lowercase()
    }

    fun pull() {
        if (!account.signedIn || pulling) return
        pulling = true
        val who = account.handle
        account.call("GET", "/collabs", null, { reply ->
            pulling = false
            if (who != account.handle) return@call
            val list = reply.optJSONArray("collabs") ?: JSONArray()
            val ids = HashSet<String>()
            var playlists = app.store.playlists
            for (i in 0 until list.length()) {
                val view = list.optJSONObject(i) ?: continue
                val id = view.optString("id").ifEmpty { null } ?: continue
                ids += id
                val mirror = mirrors[id]
                if (mirror?.busy == true) continue
                val local = playlists.firstOrNull { it.id == CollabPrefix + id }
                if (mirror != null && local != null && changes(local, mirror) != null) {
                    push(local)
                    continue
                }
                playlists = applied(playlists, view)
            }
            playlists = playlists.filter { !it.collab || it.id.removePrefix(CollabPrefix) in ids }
            mirrors.keys.retainAll(ids)
            publish(playlists)
        }, { pulling = false })
    }

    private fun publish(playlists: List<Playlist>) {
        views = mirrors.mapNotNull { (id, m) -> m.view?.let { CollabPrefix + id to it } }.toMap()
        if (playlists != app.store.playlists) app.store.replaceLibrary(playlists, app.store.favorites)
    }

    /** The playlists with this one as the account has it. */
    private fun applied(playlists: List<Playlist>, view: JSONObject): List<Playlist> {
        val id = view.optString("id")
        val mirror = mirrors.getOrPut(id) { Mirror(id) }
        mirror.view = view
        mirror.keyByPath.clear()
        val paths = ArrayList<String>()
        val missing = ArrayList<JSONObject>()
        val songs = view.optJSONArray("songs") ?: JSONArray()
        for (i in 0 until songs.length()) {
            val song = songs.optJSONObject(i) ?: continue
            val key = key(song)
            val here = resolve(song) ?: if (found.containsKey(key)) found[key] else {
                missing += song
                null
            }
            if (here == null || here.path in mirror.keyByPath) continue
            app.keep(listOf(here))
            mirror.keyByPath[here.path] = key
            paths += here.path
        }
        if (missing.isNotEmpty()) findMissing(missing)
        val name = view.optString("name").ifEmpty { "Playlist" }
        val local = playlists.firstOrNull { it.id == CollabPrefix + id }
        return if (local == null) playlists + Playlist(CollabPrefix + id, name, paths)
        else playlists.map { if (it.id == local.id) it.copy(name = name, paths = paths, shown = false, changedAt = 0) else it }
    }

    private fun findMissing(songs: List<JSONObject>) {
        val wanted = songs.filter { searching.add(key(it)) }.take(60)
        if (wanted.isEmpty()) return
        scope.launch {
            val results = try {
                withContext(Dispatchers.IO) {
                    PlaylistImport.match(wanted.map { WantedSong(it.optString("title"), it.optString("artist"), it.optDouble("duration", 0.0)) },
                        emptyList()) { _, _ -> }
                }
            } catch (e: Exception) { return@launch }
            wanted.forEachIndexed { i, song -> found[key(song)] = results.getOrNull(i) }
            var playlists = app.store.playlists
            for (mirror in mirrors.values.toList()) {
                val view = mirror.view ?: continue
                if (!mirror.busy) playlists = applied(playlists, view)
            }
            publish(playlists)
        }
    }

    private fun changes(playlist: Playlist, mirror: Mirror): JSONObject? {
        val here = playlist.paths.toSet()
        val added = playlist.paths.filter { it !in mirror.keyByPath }.map(::songForPath)
        val removed = mirror.keyByPath.filter { it.key !in here }.values.toList()
        if (added.isEmpty() && removed.isEmpty()) return null
        return JSONObject().put("add", JSONArray(added)).put("remove", JSONArray(removed))
    }

    /** Called when the playlists here change. */
    fun pushAll() {
        if (!account.signedIn) return
        app.store.playlists.filter { it.collab }.forEach(::push)
    }

    private fun push(playlist: Playlist) {
        val mirror = mirrors[playlist.id.removePrefix(CollabPrefix)] ?: return
        if (mirror.busy) {
            mirror.again = true
            return
        }
        val body = changes(playlist, mirror) ?: return
        mirror.busy = true
        val sent = playlist.paths
        account.call("POST", "/collabs/${mirror.id}/songs", body, { reply ->
            mirror.busy = false
            val local = app.store.playlists.firstOrNull { it.id == playlist.id } ?: return@call
            if (local.paths != sent || mirror.again) {
                // Changed again meanwhile: send that too (songs already added are not added twice).
                mirror.again = false
                val songs = reply.optJSONArray("songs") ?: JSONArray()
                val kept = HashSet<String>()
                for (i in 0 until songs.length()) songs.optJSONObject(i)?.let { song ->
                    kept += key(song)
                    resolve(song)?.let { if (it.path !in mirror.keyByPath) mirror.keyByPath[it.path] = key(song) }
                }
                mirror.keyByPath.entries.removeAll { it.value !in kept }
                push(local)
                return@call
            }
            publish(applied(app.store.playlists, reply))
        }, { e ->
            mirror.busy = false
            mirror.again = false
            app.toast(describe(e))
        })
    }

    fun describe(e: Exception): String =
        if (e is AccountException && app.t("so-" + e.code) != "so-" + e.code) app.t("so-" + e.code) else account.describeProfile(e)

    /** A playlist here becomes one made together: it moves from the library sync to the account's shared playlists. */
    fun makeCollaborative(playlist: Playlist, done: (String) -> Unit) {
        if (!account.signedIn) return app.toast(app.t("soSignIn"))
        val body = JSONObject().put("name", playlist.name).put("songs", JSONArray(playlist.paths.map(::songForPath)))
        account.call("POST", "/collabs", body, { reply ->
            val id = reply.optString("id").ifEmpty { null } ?: return@call
            val moved = app.store.playlists.map { if (it.id == playlist.id) it.copy(id = CollabPrefix + id) else it }
            publish(applied(moved, reply))
            app.toast(app.t("soMade").format(playlist.name))
            done(CollabPrefix + id)
        }, { e -> app.toast(describe(e)) })
    }

    fun rename(playlist: Playlist, name: String) {
        val mirror = mirrors[playlist.id.removePrefix(CollabPrefix)] ?: return
        account.call("PATCH", "/collabs/${mirror.id}", JSONObject().put("name", name), { reply ->
            publish(applied(app.store.playlists, reply))
        }, { e -> app.toast(describe(e)) })
    }

    /** The maker deletes it for everyone; others leave it. */
    fun remove(playlist: Playlist) {
        val id = playlist.id.removePrefix(CollabPrefix)
        mirrors.remove(id)
        account.call("DELETE", "/collabs/$id", null, { }, { })
        app.store.deletePlaylist(playlist.id)
        views = views - playlist.id
    }

    fun invite(playlist: Playlist, handle: String) {
        val mirror = mirrors[playlist.id.removePrefix(CollabPrefix)] ?: return
        account.call("POST", "/collabs/${mirror.id}/members", JSONObject().put("handle", handle), { reply ->
            mirror.view = reply
            views = views + (playlist.id to reply)
            app.toast(app.t("soInvited").format(handle, playlist.name))
        }, { e -> app.toast(describe(e)) })
    }

    fun owns(playlist: Playlist): Boolean = !playlist.collab || views[playlist.id]?.optString("owner")?.let { it == account.handle } ?: true

    fun forget() {
        mirrors.clear()
        views = emptyMap()
        friendsNow = emptyList()
        friendsAt = 0
        nowSent = null
        statsSentAt = 0
        val left = app.store.playlists.filter { !it.collab }
        if (left != app.store.playlists) app.store.replaceLibrary(left, app.store.favorites)
    }
}
