package io.github.feignaine.graxear

import android.content.Context
import android.content.SharedPreferences
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import org.json.JSONArray
import org.json.JSONObject
import java.util.Locale
import java.util.UUID

object Keys {
    const val PREFS = "graxear"
    const val LANGUAGE = "language"
    const val SKIP_SILENCE = "skip_silence"
    const val PLAY_IN_CALLS = "play_in_calls"
    const val MIN_DURATION = "min_duration"
    const val FAVORITES = "favorites"
    const val PLAYLISTS = "playlists"
    const val EQ_ENABLED = "eq_enabled"
    const val EQ_PRESET = "eq_preset"
    const val EQ_LEVELS = "eq_levels"
    /** Written by the playback service: "min,max|band Hz,…|preset;…", or empty when there is no equalizer. */
    const val EQ_INFO = "eq_info"
    const val SERVER_URL = "server_url"
    const val SERVER_USER = "server_user"
    const val SERVER_SALT = "server_salt"
    const val SERVER_TOKEN = "server_token"
    const val MOBILE_BITRATE = "mobile_bitrate"
    const val RADIO_SAVED = "radio_saved"
    const val ONLINE_ONLY = "online_only"
}

/** Songs are stored by file path, which stays the same when Android rescans the phone. */
data class Playlist(val id: String, val name: String, val paths: List<String>)

data class EqInfo(val min: Int, val max: Int, val bandsHz: List<Int>, val presets: List<String>) {
    companion object {
        fun parse(text: String?): EqInfo? {
            if (text.isNullOrEmpty()) return null
            return try {
                val parts = text.split("|")
                val range = parts[0].split(",")
                EqInfo(
                    range[0].toInt(),
                    range[1].toInt(),
                    parts[1].split(",").filter { it.isNotEmpty() }.map { it.toInt() },
                    parts.getOrNull(2)?.split(";")?.filter { it.isNotEmpty() } ?: emptyList(),
                ).takeIf { it.bandsHz.isNotEmpty() && it.max > it.min }
            } catch (e: Exception) {
                null
            }
        }
    }
}

fun parseLevels(text: String?): List<Int> =
    text?.split(",")?.mapNotNull { it.trim().toIntOrNull() } ?: emptyList()

/** Settings, favorites and playlists, saved on the phone and observable by the UI. */
class Store(context: Context) {
    private val prefs: SharedPreferences = context.getSharedPreferences(Keys.PREFS, Context.MODE_PRIVATE)

    var language by mutableStateOf(prefs.getString(Keys.LANGUAGE, null) ?: defaultLanguage())
        private set
    var skipSilence by mutableStateOf(prefs.getBoolean(Keys.SKIP_SILENCE, false))
        private set
    var playInCalls by mutableStateOf(prefs.getBoolean(Keys.PLAY_IN_CALLS, false))
        private set
    var minDurationSec by mutableIntStateOf(prefs.getInt(Keys.MIN_DURATION, 30))
        private set
    var favorites by mutableStateOf(prefs.getStringSet(Keys.FAVORITES, emptySet())?.toSet() ?: emptySet())
        private set
    var playlists by mutableStateOf(loadPlaylists())
        private set
    var eqEnabled by mutableStateOf(prefs.getBoolean(Keys.EQ_ENABLED, false))
        private set
    var eqPreset by mutableIntStateOf(prefs.getInt(Keys.EQ_PRESET, -1))
        private set
    var eqLevels by mutableStateOf(parseLevels(prefs.getString(Keys.EQ_LEVELS, "")))
        private set
    var eqInfo by mutableStateOf(EqInfo.parse(prefs.getString(Keys.EQ_INFO, "")))
        private set

    var server by mutableStateOf(loadServer())
        private set
    /** Bit rate (kbps) for server songs on mobile data; 0 = original quality. */
    var mobileBitRate by mutableIntStateOf(prefs.getInt(Keys.MOBILE_BITRATE, 192))
        private set
    var savedStations by mutableStateOf(loadStations())
        private set
    /** The user chose to skip the music-files permission and only use the server and radio. */
    var onlineOnly by mutableStateOf(prefs.getBoolean(Keys.ONLINE_ONLY, false))
        private set

    // Kept in a field: SharedPreferences only holds a weak reference to its listeners.
    private val listener = SharedPreferences.OnSharedPreferenceChangeListener { p, key ->
        when (key) {
            Keys.EQ_INFO -> eqInfo = EqInfo.parse(p.getString(Keys.EQ_INFO, ""))
            Keys.EQ_LEVELS -> eqLevels = parseLevels(p.getString(Keys.EQ_LEVELS, ""))
            Keys.EQ_PRESET -> eqPreset = p.getInt(Keys.EQ_PRESET, -1)
            Keys.EQ_ENABLED -> eqEnabled = p.getBoolean(Keys.EQ_ENABLED, false)
        }
    }

    init {
        prefs.registerOnSharedPreferenceChangeListener(listener)
    }

    private fun defaultLanguage(): String =
        if (Locale.getDefault().language in setOf("in", "id")) "id" else "en"

    fun changeLanguage(value: String) {
        language = value
        prefs.edit().putString(Keys.LANGUAGE, value).apply()
    }

    fun changeSkipSilence(value: Boolean) {
        skipSilence = value
        prefs.edit().putBoolean(Keys.SKIP_SILENCE, value).apply()
    }

    fun changePlayInCalls(value: Boolean) {
        playInCalls = value
        prefs.edit().putBoolean(Keys.PLAY_IN_CALLS, value).apply()
    }

    fun setMinDuration(seconds: Int) {
        minDurationSec = seconds
        prefs.edit().putInt(Keys.MIN_DURATION, seconds).apply()
    }

    fun isFavorite(song: Song): Boolean = song.path in favorites

    fun toggleFavorite(song: Song) {
        favorites = if (song.path in favorites) favorites - song.path else favorites + song.path
        prefs.edit().putStringSet(Keys.FAVORITES, HashSet(favorites)).apply()
    }

    // ── Playlists ──

    fun playlist(id: String): Playlist? = playlists.firstOrNull { it.id == id }

    fun createPlaylist(name: String, paths: List<String>): Playlist {
        val playlist = Playlist(UUID.randomUUID().toString(), name, paths.distinct())
        savePlaylists(playlists + playlist)
        return playlist
    }

    /** Adds the songs that are not in the playlist yet; returns how many were added. */
    fun addToPlaylist(id: String, paths: List<String>): Int {
        var added = 0
        savePlaylists(playlists.map { p ->
            if (p.id != id) p else {
                val fresh = paths.distinct().filter { it !in p.paths }
                added = fresh.size
                p.copy(paths = p.paths + fresh)
            }
        })
        return added
    }

    fun removeFromPlaylist(id: String, path: String) =
        savePlaylists(playlists.map { if (it.id == id) it.copy(paths = it.paths - path) else it })

    fun renamePlaylist(id: String, name: String) =
        savePlaylists(playlists.map { if (it.id == id) it.copy(name = name) else it })

    fun deletePlaylist(id: String) = savePlaylists(playlists.filter { it.id != id })

    private fun loadPlaylists(): List<Playlist> = try {
        val array = JSONArray(prefs.getString(Keys.PLAYLISTS, "[]"))
        (0 until array.length()).map { i ->
            val item = array.getJSONObject(i)
            val paths = item.getJSONArray("paths")
            Playlist(item.getString("id"), item.getString("name"), (0 until paths.length()).map { paths.getString(it) })
        }
    } catch (e: Exception) {
        emptyList()
    }

    private fun savePlaylists(list: List<Playlist>) {
        playlists = list
        val array = JSONArray()
        list.forEach { p ->
            array.put(JSONObject().put("id", p.id).put("name", p.name).put("paths", JSONArray(p.paths)))
        }
        prefs.edit().putString(Keys.PLAYLISTS, array.toString()).apply()
    }

    // ── Music server and radio ──

    private fun loadServer(): ServerConfig? {
        val url = prefs.getString(Keys.SERVER_URL, null) ?: return null
        val token = prefs.getString(Keys.SERVER_TOKEN, null) ?: return null
        return ServerConfig(url, prefs.getString(Keys.SERVER_USER, "") ?: "", prefs.getString(Keys.SERVER_SALT, "") ?: "", token)
    }

    fun saveServer(config: ServerConfig?) {
        server = config
        val edit = prefs.edit()
        if (config == null) {
            edit.remove(Keys.SERVER_URL).remove(Keys.SERVER_USER).remove(Keys.SERVER_SALT).remove(Keys.SERVER_TOKEN)
        } else {
            edit.putString(Keys.SERVER_URL, config.url).putString(Keys.SERVER_USER, config.user)
                .putString(Keys.SERVER_SALT, config.salt).putString(Keys.SERVER_TOKEN, config.token)
        }
        edit.apply()
    }

    fun changeOnlineOnly(value: Boolean) {
        onlineOnly = value
        prefs.edit().putBoolean(Keys.ONLINE_ONLY, value).apply()
    }

    fun changeMobileBitRate(value: Int) {
        mobileBitRate = value
        prefs.edit().putInt(Keys.MOBILE_BITRATE, value).apply()
    }

    fun isSaved(station: Station): Boolean = savedStations.any { it.id == station.id }

    fun toggleStation(station: Station) {
        savedStations = if (isSaved(station)) savedStations.filter { it.id != station.id } else savedStations + station
        val array = JSONArray()
        savedStations.forEach { array.put(it.toJson()) }
        prefs.edit().putString(Keys.RADIO_SAVED, array.toString()).apply()
    }

    private fun loadStations(): List<Station> = try {
        val array = JSONArray(prefs.getString(Keys.RADIO_SAVED, "[]"))
        (0 until array.length()).mapNotNull { Station.fromJson(array.getJSONObject(it)) }
    } catch (e: Exception) {
        emptyList()
    }

    // ── Equalizer (applied by the playback service) ──

    fun changeEqEnabled(value: Boolean) {
        eqEnabled = value
        prefs.edit().putBoolean(Keys.EQ_ENABLED, value).apply()
    }

    fun chooseEqPreset(index: Int) {
        eqPreset = index
        eqEnabled = true
        prefs.edit().putInt(Keys.EQ_PRESET, index).putBoolean(Keys.EQ_ENABLED, true).apply()
    }

    fun setEqLevel(band: Int, level: Int, bandCount: Int) {
        val levels = MutableList(bandCount) { eqLevels.getOrElse(it) { 0 } }
        levels[band] = level
        eqLevels = levels
        eqPreset = -1
        prefs.edit().putInt(Keys.EQ_PRESET, -1).putString(Keys.EQ_LEVELS, levels.joinToString(",")).apply()
    }

    fun resetEq(bandCount: Int) {
        eqLevels = List(bandCount) { 0 }
        eqPreset = -1
        prefs.edit().putInt(Keys.EQ_PRESET, -1).putString(Keys.EQ_LEVELS, eqLevels.joinToString(",")).apply()
    }
}
