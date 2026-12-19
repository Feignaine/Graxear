package io.github.feignaine.graxear

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.net.URLEncoder
import java.util.concurrent.TimeUnit

/** The server said no; [code] is its reason ("wrong-code", "not-mutual", "signed-out"…). */
class AccountException(val code: String) : IOException(code)

class Person(
    val handle: String,
    val name: String,
    val mutual: Boolean,
    /** When the photo last changed; null without a photo. */
    val photo: Long? = null,
    /** In someone's follower lists: whether you follow this person, and whether it is you. */
    val following: Boolean = false,
    val self: Boolean = false,
)

/** Someone's profile, a follower list or a shown playlist, open in the Friends tab. */
class AccountView(val kind: String, val handle: String, val data: JSONObject)

object AccountApi {
    private val http = JamClient.http.newBuilder().readTimeout(20, TimeUnit.SECONDS).build()

    /** The Jam server; tests point it at a local one. */
    var server = JamServer

    /** One call to the Graxify server. Blocking: call it off the main thread. */
    fun call(method: String, path: String, body: JSONObject?, token: String?): JSONObject {
        val payload = when {
            body != null -> body.toString().toRequestBody("application/json".toMediaType())
            method == "GET" -> null
            else -> ByteArray(0).toRequestBody(null)
        }
        val request = Request.Builder().url(server + path).method(method, payload)
            .header("Accept", "application/json").header("User-Agent", "Graxify-Android")
            .apply { if (!token.isNullOrEmpty()) header("Authorization", "Bearer $token") }
            .build()
        http.newCall(request).execute().use { response ->
            val text = response.body?.string().orEmpty()
            val json = try { JSONObject(text.ifEmpty { "{}" }) } catch (e: Exception) { JSONObject() }
            if (!response.isSuccessful) throw AccountException(json.optString("error").ifEmpty { "server" })
            return json
        }
    }

    fun quote(handle: String): String = URLEncoder.encode(handle, "UTF-8")

    fun people(array: JSONArray?): List<Person> = (0 until (array?.length() ?: 0)).mapNotNull { i ->
        array!!.optJSONObject(i)?.let {
            Person(it.optString("handle"), it.optString("name"), it.optBoolean("mutual"), photoOf(it), it.optBoolean("following"), it.optBoolean("self"))
        }
    }

    fun photoOf(json: JSONObject?): Long? = json?.optLong("photo", 0L)?.takeIf { it > 0 }

    fun photoUrl(handle: String, photo: Long?): String? = photo?.let { server + "/photo/" + quote(handle) + "?v=" + it }

    /** A song saved in a backup or shown on a profile, as a playlist-import song. */
    fun wanted(song: JSONObject, known: (String) -> Song?): WantedSong {
        val title = song.optString("title")
        val artist = song.optString("artist")
        val id = song.optString("videoId").takeIf { it.length == 11 }
        val seconds = song.optDouble("duration", 0.0)
        val path = song.optString("path")
        val found = path.takeIf { it.isNotEmpty() }?.let(known)
            ?: path.takeIf { it.startsWith(AudiusPrefix) }?.let { Audius.song(it.removePrefix(AudiusPrefix), title, artist, (seconds * 1000).toLong(), null) }
            ?: path.takeIf { it.startsWith(JamendoPrefix) }?.let { Jamendo.song(it.removePrefix(JamendoPrefix), title, artist, song.optString("album"), (seconds * 1000).toLong(), null) }
            ?: id?.let { YouTube.song(it, title, artist, (seconds * 1000).toLong(), "https://i.ytimg.com/vi/$it/hqdefault.jpg") }
        return WantedSong(title, artist, seconds, found)
    }

    /** The Blend's songs as playlist-import songs: a song with a video id is already found. */
    fun blendSongs(reply: JSONObject): List<WantedSong> {
        val songs = reply.optJSONArray("songs") ?: return emptyList()
        return (0 until songs.length()).mapNotNull { i ->
            val song = songs.optJSONObject(i) ?: return@mapNotNull null
            val title = song.optString("title")
            val artist = song.optString("artist")
            val id = song.optString("videoId").takeIf { it.length == 11 }
            WantedSong(title, artist, 0.0, id?.let { YouTube.song(it, title, artist, 0, "https://i.ytimg.com/vi/$it/hqdefault.jpg") })
        }
    }
}

/**
 * Who is signed in, and the Friends tab's state. The session lives in the no-backup folder, so it is never
 * copied to a cloud backup.
 */
class AccountSession(private val app: AppState, private val scope: CoroutineScope, private val folder: File) {
    private val file = File(folder, "account.json")
    var token by mutableStateOf<String?>(null)
    var handle by mutableStateOf("")
    var name by mutableStateOf("")
    var email by mutableStateOf("")
    var pendingEmail by mutableStateOf<String?>(null)
    var status by mutableStateOf("")
    var statusIsProblem by mutableStateOf(false)
    var busy by mutableStateOf(false)
    var following by mutableStateOf<List<Person>>(emptyList())
    var followers by mutableStateOf<List<Person>>(emptyList())
    var friendsLoaded by mutableStateOf(false)
    var results by mutableStateOf<List<Person>?>(null)
    /** GET /me: photo, counts, showFollows, backedUp. */
    var me by mutableStateOf<JSONObject?>(null)
    var view by mutableStateOf<AccountView?>(null)
    private var tasteShared = 0L
    private var lastBackup: String? = null
    var restoring by mutableStateOf(false)
        private set

    val signedIn: Boolean get() = !token.isNullOrEmpty()

    init {
        try {
            if (file.exists()) {
                val saved = JSONObject(file.readText())
                token = saved.optString("token").ifEmpty { null }
                handle = saved.optString("handle")
                name = saved.optString("name")
                email = saved.optString("email")
            }
        } catch (e: Exception) {
        }
    }

    private fun save() {
        val json = JSONObject().put("token", token ?: "").put("handle", handle).put("name", name).put("email", email).toString()
        scope.launch(Dispatchers.IO) { file.writeText(json) }
    }

    fun describe(e: Exception): String = when (e) {
        is AccountException -> app.t("err-" + e.code).let { if (it == "err-" + e.code) app.t("err-server") else it }
        else -> app.t("err-offline")
    }

    private fun setStatus(text: String, problem: Boolean = false) {
        status = text
        statusIsProblem = problem
    }

    /** A signed-in call; a lost session signs out here too. */
    fun call(method: String, path: String, body: JSONObject?, done: (JSONObject) -> Unit, failed: ((Exception) -> Unit)? = null) =
        request(method, path, body, done, failed)

    private fun request(method: String, path: String, body: JSONObject?, done: (JSONObject) -> Unit, failed: ((Exception) -> Unit)? = null) {
        val used = token
        scope.launch {
            try {
                val reply = withContext(Dispatchers.IO) { AccountApi.call(method, path, body, used) }
                done(reply)
            } catch (e: kotlinx.coroutines.CancellationException) {
                throw e
            } catch (e: Exception) {
                if (e is AccountException && e.code == "signed-out" && used == token) signOut(false)
                if (failed != null) failed(e) else app.toast(describe(e))
            }
        }
    }

    // ── Signing in ──

    fun sendCode(address: String) {
        val mail = address.trim().lowercase()
        if (mail.isEmpty() || busy) return
        busy = true
        setStatus(app.t("accSending"))
        val body = JSONObject().put("email", mail).put("language", app.store.language)
        scope.launch {
            try {
                withContext(Dispatchers.IO) { AccountApi.call("POST", "/auth/start", body, null) }
                pendingEmail = mail
                setStatus(app.t("accCodeSent").format(mail))
            } catch (e: kotlinx.coroutines.CancellationException) {
                throw e
            } catch (e: Exception) {
                setStatus(describe(e), true)
            } finally {
                busy = false
            }
        }
    }

    fun verify(code: String) {
        val mail = pendingEmail ?: return
        if (busy) return
        busy = true
        setStatus(app.t("accChecking"))
        val body = JSONObject().put("email", mail).put("code", code.trim())
        scope.launch {
            try {
                val reply = withContext(Dispatchers.IO) { AccountApi.call("POST", "/auth/verify", body, null) }
                token = reply.optString("token")
                handle = reply.optString("handle")
                name = reply.optString("name")
                email = mail
                pendingEmail = null
                friendsLoaded = false
                setStatus("")
                save()
                app.toast(app.t(if (reply.optBoolean("created")) "accWelcome" else "accSignedIn").format(handle))
                me = null
                view = null
                lastBackup = null
                shareTaste(true)
                loadFriends()
                loadMe()
                restore()
            } catch (e: kotlinx.coroutines.CancellationException) {
                throw e
            } catch (e: Exception) {
                setStatus(describe(e), true)
            } finally {
                busy = false
            }
        }
    }

    fun otherEmail() {
        pendingEmail = null
        setStatus("")
    }

    fun signOut(tellServer: Boolean = true) {
        val used = token
        if (tellServer && used != null) scope.launch(Dispatchers.IO) {
            try { AccountApi.call("POST", "/auth/logout", null, used) } catch (e: Exception) { }
        }
        token = null
        me = null
        view = null
        forgetSync()
        app.social.forget()
        following = emptyList()
        followers = emptyList()
        friendsLoaded = false
        results = null
        tasteShared = 0
        save()
    }

    // ── People ──

    fun loadFriends() {
        if (!signedIn) return
        request("GET", "/friends", null, { reply ->
            following = AccountApi.people(reply.optJSONArray("following"))
            followers = AccountApi.people(reply.optJSONArray("followers"))
            friendsLoaded = true
        }, { e -> setStatus(describe(e), true) })
    }

    fun search(query: String) {
        val text = query.trim().removePrefix("@")
        if (text.length < 2) {
            results = null
            return
        }
        request("GET", "/users?q=" + AccountApi.quote(text), null, { reply -> results = AccountApi.people(reply.optJSONArray("users")) })
    }

    fun follow(who: String, on: Boolean, done: () -> Unit = {}) {
        request(if (on) "POST" else "DELETE", "/follow/" + AccountApi.quote(who), null, {
            results = null
            done()
            loadFriends()
        })
    }

    fun saveProfile(newName: String, newHandle: String) {
        val body = JSONObject().put("name", newName.trim()).put("handle", newHandle.trim().removePrefix("@"))
        request("PATCH", "/me", body, { reply ->
            name = reply.optString("name")
            handle = reply.optString("handle")
            save()
            app.toast(app.t("accSaved"))
        })
    }

    fun deleteAccount() {
        request("DELETE", "/me", null, {
            email = ""
            signOut(false)
            app.toast(app.t("accDeleted"))
        })
    }

    // ── Taste and Blend ──

    /** Most played (from imported history) first, then favorites, then recently played; the order stands in for play counts. */
    fun tasteSongs(): JSONArray {
        val songs = mutableListOf<Song>()
        app.store.playlists.firstOrNull { it.name == "Most played" || it.name == "Paling sering diputar" }
            ?.let { playlist -> songs += playlist.paths.mapNotNull { app.songByPath(it) } }
        songs += app.store.favorites.mapNotNull { app.songByPath(it) }
        songs += app.recentYouTube
        val array = JSONArray()
        val seen = HashSet<String>()
        for (song in songs) {
            if (song.title.isBlank() || !seen.add(PlaylistImport.simplify(song.artist) + "|" + PlaylistImport.simplify(song.title))) continue
            val item = JSONObject().put("title", song.title).put("artist", song.artist).put("plays", maxOf(1, 200 - array.length()))
            if (song.youtube) item.put("videoId", song.path.removePrefix(YouTubePrefix))
            array.put(item)
            if (array.length() >= 200) break
        }
        return array
    }

    fun shareTaste(now: Boolean) {
        if (!signedIn || (!now && System.currentTimeMillis() - tasteShared < 20 * 3600_000L)) return
        val songs = tasteSongs()
        if (songs.length() == 0 && !now) return
        tasteShared = System.currentTimeMillis()
        request("PUT", "/me/taste", JSONObject().put("songs", songs), { reply ->
            if (now) app.toast(app.t("accTasteShared").format(reply.optInt("songs")))
        }, { e -> if (now) app.toast(describe(e)) })
    }

    fun blend(who: String) {
        if (app.importStatus != null) {
            app.toast(app.t("importBusy"))
            return
        }
        val used = token
        val mine = tasteSongs()
        app.toast(app.t("accBlendMaking").format("@$who"))
        scope.launch {
            try {
                val reply = withContext(Dispatchers.IO) {
                    if (mine.length() > 0) AccountApi.call("PUT", "/me/taste", JSONObject().put("songs", mine), used)
                    AccountApi.call("GET", "/blend/" + AccountApi.quote(who), null, used)
                }
                tasteShared = System.currentTimeMillis()
                val them = reply.optJSONObject("with")?.optString("name") ?: who
                val wanted = AccountApi.blendSongs(reply)
                if (wanted.isEmpty()) {
                    app.toast(app.t("accBlendEmpty").format(them))
                    return@launch
                }
                app.makePlaylistFrom(app.t("accBlendName").format(name, them), wanted, replace = true) {
                    app.toast(app.t("accBlendDone").format(them, reply.optInt("score")))
                }
            } catch (e: kotlinx.coroutines.CancellationException) {
                throw e
            } catch (e: Exception) {
                if (e is AccountException && e.code == "signed-out") signOut(false)
                app.toast(describe(e))
            }
        }
    }

    // ── Profile ──

    fun loadMe() {
        if (!signedIn) return
        request("GET", "/me", null, { reply -> me = reply }, { })
    }

    fun setShowFollows(show: Boolean) {
        request("PATCH", "/me", JSONObject().put("showFollows", show), { loadMe() })
    }

    /** Any picture becomes a square JPEG of 320 pixels. */
    fun uploadPhoto(uri: android.net.Uri) {
        val context = app.context
        scope.launch {
            val data = withContext(Dispatchers.IO) {
                try {
                    val source = context.contentResolver.openInputStream(uri)?.use { android.graphics.BitmapFactory.decodeStream(it) }
                        ?: return@withContext null
                    val side = minOf(source.width, source.height)
                    val square = android.graphics.Bitmap.createBitmap(source, (source.width - side) / 2, (source.height - side) / 2, side, side)
                    val small = android.graphics.Bitmap.createScaledBitmap(square, 320, 320, true)
                    val out = java.io.ByteArrayOutputStream()
                    small.compress(android.graphics.Bitmap.CompressFormat.JPEG, 85, out)
                    android.util.Base64.encodeToString(out.toByteArray(), android.util.Base64.NO_WRAP)
                } catch (e: Exception) {
                    null
                }
            }
            if (data == null) {
                app.toast(app.t("prPhotoBad"))
                return@launch
            }
            request("PUT", "/me/photo", JSONObject().put("data", data), {
                app.toast(app.t("prPhotoSaved"))
                loadMe()
            })
        }
    }

    fun removePhoto() = request("DELETE", "/me/photo", null, { loadMe() })

    private fun show(kind: String, who: String, path: String) {
        request("GET", path, null, { reply -> view = AccountView(kind, who, reply) }, { e -> app.toast(describeProfile(e)) })
    }

    fun openProfile(who: String) = show("profile", who, "/users/" + AccountApi.quote(who))

    fun openList(who: String, which: String) = show(which, who, "/users/" + AccountApi.quote(who) + "/" + which)

    fun openPlaylist(who: String, id: String) = show("playlist", who, "/users/" + AccountApi.quote(who) + "/playlists/" + AccountApi.quote(id))

    fun closeView() {
        view = null
    }

    fun describeProfile(e: Exception): String =
        if (e is AccountException && app.t("err-" + e.code) != "err-" + e.code) app.t("err-" + e.code) else describe(e)

    /** Someone's shown playlist becomes one of yours. */
    fun saveShownPlaylist(data: JSONObject) {
        val songs = data.optJSONArray("songs") ?: JSONArray()
        val wanted = (0 until songs.length()).mapNotNull { songs.optJSONObject(it) }.map { AccountApi.wanted(it, app::songByPath) }
        app.makePlaylistFrom(data.optString("name"), wanted, replace = false) {
            app.toast(app.t("prSaved").format(data.optString("name")))
        }
    }

    // ── Sync: playlists and favorites stay the same on every device signed in to the account (see LibrarySync) ──

    private val syncFile = File(folder, "sync.json")
    private var snapshot: JSONObject? = try { if (syncFile.exists()) JSONObject(syncFile.readText()) else null } catch (e: Exception) { null }
    private var syncBusy = false
    private var syncAgain = false

    private fun songJson(song: Song): JSONObject {
        val item = JSONObject().put("title", song.title).put("artist", song.artist)
        if (song.album.isNotEmpty()) item.put("album", song.album)
        if (song.durationMs > 0) item.put("duration", song.durationMs / 1000)
        if (song.youtube) item.put("videoId", song.path.removePrefix(YouTubePrefix)) else item.put("path", song.path)
        return item
    }

    /** A song whose file is missing right now keeps its path, and its name lets it be found again elsewhere. */
    private fun songForPath(path: String): JSONObject = app.songByPath(path)?.let(::songJson)
        ?: JSONObject().put("title", path.substringAfterLast('/').substringBeforeLast('.')).put("artist", "").put("path", path)

    private fun writeSnapshot() {
        val text = snapshot?.toString()
        scope.launch(Dispatchers.IO) {
            try { if (text == null) syncFile.delete() else syncFile.writeText(text) } catch (e: Exception) { }
        }
    }

    private fun forgetSync() {
        snapshot = null
        lastBackup = null
        writeSnapshot()
    }

    /** Syncs now: sends what changed here, and takes what changed on other devices. [now]: asked for, with a message. */
    fun backup(now: Boolean, done: ((Boolean) -> Unit)? = null) {
        if (!signedIn || restoring) return done?.invoke(false) ?: Unit
        if (syncBusy) {
            syncAgain = true
            return done?.invoke(false) ?: Unit
        }
        val body = LibrarySync.request(app.store.playlists.filter { !it.collab }, app.store.favorites, LibrarySync.mine(snapshot, handle),
            System.currentTimeMillis(), ::songForPath)
        val recent = JSONArray(app.recentYouTube.map(::songJson))
        val history = tasteSongs()
        val extra = recent.toString() + history.toString()
        if (extra != lastBackup) body.put("recent", recent).put("history", history)
        val playlistsBefore = app.store.playlists
        val favoritesBefore = app.store.favorites
        val who = handle
        syncBusy = true
        request("POST", "/me/sync", body, { reply ->
            syncBusy = false
            if (who != handle || !signedIn) return@request done?.invoke(false) ?: Unit
            lastBackup = extra
            me?.let { me = JSONObject(it.toString()).put("backedUp", reply.optLong("updated")) }
            if (app.store.playlists == playlistsBefore && app.store.favorites == favoritesBefore) applySync(reply, who)
            else syncAgain = true
            if (now) app.toast(app.t("prBackupDone"))
            done?.invoke(true)
            if (syncAgain) {
                syncAgain = false
                backup(false)
            }
        }, { e ->
            syncBusy = false
            if (now) app.toast(describeProfile(e))
            done?.invoke(false)
        })
    }

    private fun resolve(song: JSONObject): String? {
        val wanted = AccountApi.wanted(song, app::songByPath)
        wanted.found?.let { found ->
            app.keep(listOf(found))
            return found.path
        }
        val title = PlaylistImport.simplify(wanted.title)
        if (title.isEmpty()) return null
        val artist = PlaylistImport.simplify(wanted.artist)
        return app.library.songs.firstOrNull {
            PlaylistImport.simplify(it.title) == title && (artist.isEmpty() || PlaylistImport.simplify(it.artist) == artist)
        }?.path
    }

    private fun applySync(reply: JSONObject, who: String) {
        val collabs = app.store.playlists.filter { it.collab }
        val applied = LibrarySync.apply(reply, app.store.playlists.filter { !it.collab }, app.store.favorites, who, ::resolve)
        if (app.recentYouTube.isEmpty()) {
            val recent = reply.optJSONArray("recent") ?: JSONArray()
            app.restoreRecent((0 until recent.length()).mapNotNull { recent.optJSONObject(it) }
                .mapNotNull { AccountApi.wanted(it, app::songByPath).found }.filter { it.online })
        }
        if (applied.playlists + collabs != app.store.playlists || applied.favorites != app.store.favorites)
            app.store.replaceLibrary(applied.playlists + collabs, applied.favorites)
        snapshot = applied.snapshot
        writeSnapshot()
    }

    /** After signing in: what is on this phone and what the account keeps are joined, then kept in sync. */
    fun restore() {
        if (!signedIn) return
        if (LibrarySync.mine(snapshot, handle) == null) snapshot = null
        val names = app.store.playlists.map { it.name.lowercase() }.toSet()
        val favoritesBefore = app.store.favorites
        lastBackup = null
        app.social.pull()
        app.toast(app.t("prRestoring"))
        backup(false) { ok ->
            if (ok) app.toast(app.t("prRestored").format(app.store.playlists.count { it.name.lowercase() !in names },
                app.store.favorites.count { it !in favoritesBefore }))
        }
    }
}
