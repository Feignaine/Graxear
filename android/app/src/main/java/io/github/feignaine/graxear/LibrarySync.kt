package io.github.feignaine.graxear

import org.json.JSONArray
import org.json.JSONObject

/**
 * Sync of playlists and favorites with the account, the same way on Windows and Linux.
 *
 * The snapshot is the library as it was after the last sync: {account, version, playlists: {id: {state, items:
 * [{path, song}]}}, favorites: {path: songKey}}. A sync sends only what changed since then (a playlist missing here
 * was deleted here), and the server answers with the merged library, which then becomes the library here. Each song
 * of a synced playlist keeps its path here, or an empty one when it is not here (a file on another device): those
 * stay in the playlist on the account.
 */
object LibrarySync {
    fun state(playlist: Playlist): String = JSONArray().put(playlist.name).put(playlist.shown).put(JSONArray(playlist.paths)).toString()

    fun songKey(song: JSONObject): String {
        val id = song.optString("videoId")
        if (id.isNotEmpty()) return "v:$id"
        val path = song.optString("path")
        if (path.isNotEmpty()) return "p:$path"
        return "t:" + song.optString("artist").lowercase() + "|" + song.optString("title").lowercase()
    }

    /** The snapshot when it belongs to this account, else null (the next sync is a first one). */
    fun mine(snapshot: JSONObject?, handle: String): JSONObject? = snapshot?.takeIf { it.optString("account") == handle }

    /** The body of POST /me/sync. [songFor] makes the song of a path here. */
    fun request(playlists: List<Playlist>, favorites: Set<String>, snapshot: JSONObject?, now: Long, songFor: (String) -> JSONObject): JSONObject {
        val first = snapshot == null
        val known = snapshot?.optJSONObject("playlists") ?: JSONObject()
        val changed = JSONArray()
        val here = HashSet<String>()
        for (playlist in playlists) {
            here += playlist.id
            val before = known.optJSONObject(playlist.id)
            if (!first && before != null && before.optString("state") == state(playlist)) continue
            val items = before?.optJSONArray("items") ?: JSONArray()
            val byPath = HashMap<String, JSONObject>()
            for (i in 0 until items.length()) {
                val item = items.optJSONObject(i) ?: continue
                val path = item.optString("path")
                if (path.isNotEmpty() && path !in byPath) item.optJSONObject("song")?.let { byPath[path] = it }
            }
            val songs = playlist.paths.map { byPath[it] ?: songFor(it) }.toMutableList()
            for (i in 0 until items.length()) {
                val item = items.optJSONObject(i) ?: continue
                if (item.optString("path").isEmpty()) item.optJSONObject("song")?.let { songs.add(minOf(i, songs.size), it) }
            }
            changed.put(JSONObject().put("id", playlist.id).put("name", playlist.name).put("public", playlist.shown)
                .put("at", if (playlist.changedAt > 0) playlist.changedAt else now).put("songs", JSONArray(songs)))
        }
        val deleted = JSONArray()
        known.keys().forEach { id -> if (id !in here) deleted.put(JSONObject().put("id", id).put("at", now)) }
        val knownFavorites = snapshot?.optJSONObject("favorites") ?: JSONObject()
        val added = JSONArray(favorites.filter { !knownFavorites.has(it) }.sorted().map(songFor))
        val removed = JSONArray()
        knownFavorites.keys().forEach { path -> if (path !in favorites) removed.put(knownFavorites.optString(path)) }
        val body = JSONObject().put("app", "android").put("changed", changed).put("deleted", deleted)
            .put("favorites", JSONObject().put("added", added).put("removed", removed))
        if (first) body.put("first", true)
        return body
    }

    class Applied(val playlists: List<Playlist>, val favorites: Set<String>, val snapshot: JSONObject)

    /** The account's library as the library here. [resolve] finds a song here (or online by its id), or null. */
    fun apply(reply: JSONObject, playlists: List<Playlist>, favorites: Set<String>, handle: String, resolve: (JSONObject) -> String?): Applied {
        val here = HashSet(favorites)
        playlists.forEach { here.addAll(it.paths) }
        fun find(song: JSONObject): String? {
            val path = song.optString("path")
            return if (path.isNotEmpty() && path in here) path else resolve(song)
        }
        val next = mutableListOf<Playlist>()
        val snapshotPlaylists = JSONObject()
        val server = reply.optJSONArray("playlists") ?: JSONArray()
        for (i in 0 until server.length()) {
            val playlist = server.optJSONObject(i) ?: continue
            val id = playlist.optString("id")
            if (id.isEmpty() || snapshotPlaylists.has(id)) continue
            val items = JSONArray()
            val paths = mutableListOf<String>()
            val songs = playlist.optJSONArray("songs") ?: JSONArray()
            for (j in 0 until songs.length()) {
                val song = songs.optJSONObject(j) ?: continue
                val path = find(song)?.takeIf { it !in paths }
                items.put(JSONObject().put("path", path ?: "").put("song", song))
                if (path != null) paths += path
            }
            val local = Playlist(id, playlist.optString("name").ifEmpty { "Playlist" }, paths, playlist.optBoolean("public"))
            next += local
            snapshotPlaylists.put(id, JSONObject().put("state", state(local)).put("items", items))
        }
        val snapshotFavorites = JSONObject()
        val nextFavorites = LinkedHashSet<String>()
        val serverFavorites = reply.optJSONArray("favorites") ?: JSONArray()
        for (i in 0 until serverFavorites.length()) {
            val song = serverFavorites.optJSONObject(i) ?: continue
            val path = find(song) ?: continue
            if (nextFavorites.add(path)) snapshotFavorites.put(path, songKey(song))
        }
        val snapshot = JSONObject().put("account", handle).put("version", reply.optLong("version"))
            .put("playlists", snapshotPlaylists).put("favorites", snapshotFavorites)
        return Applied(next, nextFavorites, snapshot)
    }
}
