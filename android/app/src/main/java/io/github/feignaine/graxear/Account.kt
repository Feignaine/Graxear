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

class Person(val handle: String, val name: String, val mutual: Boolean)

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
        array!!.optJSONObject(i)?.let { Person(it.optString("handle"), it.optString("name"), it.optBoolean("mutual")) }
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
class AccountSession(private val app: AppState, private val scope: CoroutineScope, folder: File) {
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
    private var tasteShared = 0L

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
                shareTaste(true)
                loadFriends()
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
}
