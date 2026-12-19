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
    const val PREFS = "graxear" // the saved settings keep the old name, so they survive the rename
    const val LANGUAGE = "language"
    const val SKIP_SILENCE = "skip_silence"
    const val PLAY_IN_CALLS = "play_in_calls"
    /** Sleep timer: when to pause (epoch ms), -1 for "at the end of this song", 0 or missing for off. */
    const val SLEEP_AT = "sleep_at"
    const val AUTOPLAY = "autoplay"
    const val JAM_MEMBER = "jam_member"
    const val JAM_NAME = "jam_name"
    const val LYRICS_ONLINE = "lyrics_online"
    const val LYRICS_FOLDER = "lyrics_folder"
    const val DEVICE_NAMES = "device_names"
    const val THEME_MODE = "theme_mode"
    const val THEME_COLOR = "theme_color"
    const val THEME_TINT = "theme_tint"
    const val BAR_STYLE = "bar_style"
    const val BAR_COLOR = "bar_color"
    const val BAR_TINT = "bar_tint"
    const val MINI_FLOATING = "mini_floating"
    const val MINI_TINTED = "mini_tinted"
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
/** [shown]: the playlist is on the account's profile for others to see. */
/** [changedAt]: when it changed here and is not synced with the account yet (ms since 1970), else 0. */
data class Playlist(val id: String, val name: String, val paths: List<String>, val shown: Boolean = false, val changedAt: Long = 0)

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
    internal val prefs: SharedPreferences = context.getSharedPreferences(Keys.PREFS, Context.MODE_PRIVATE)

    var language by mutableStateOf(prefs.getString(Keys.LANGUAGE, null) ?: defaultLanguage())
        private set
    var skipSilence by mutableStateOf(prefs.getBoolean(Keys.SKIP_SILENCE, false))
        private set
    var playInCalls by mutableStateOf(prefs.getBoolean(Keys.PLAY_IN_CALLS, false))
        private set
    /** The sleep timer, kept in the settings so the playback service sees it even when the app is closed. */
    var sleepAt by mutableStateOf(prefs.getLong(Keys.SLEEP_AT, 0L))
        private set

    fun changeSleepAt(value: Long) {
        sleepAt = value
        prefs.edit().putLong(Keys.SLEEP_AT, value).apply()
    }

    /** The service turned the timer off after pausing. */
    fun refreshSleepAt() {
        sleepAt = prefs.getLong(Keys.SLEEP_AT, 0L)
    }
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

    // ── Appearance ──

    /** "system", "light", "dark" or "black" (for OLED screens). */
    var themeMode by mutableStateOf(prefs.getString(Keys.THEME_MODE, null) ?: "dark")
        private set
    /** Where the colours come from: "graxify", "wallpaper" (Monet), "cover" (the playing song) or "custom". */
    var themeColor by mutableStateOf(prefs.getString(Keys.THEME_COLOR, null)?.let { if (it == "graxear") "graxify" else it } ?: "graxify")
        private set
    var themeTint by mutableStateOf(loadTint(Keys.THEME_TINT))
        private set
    /** One of [BarStyles]. */
    var barStyle by mutableStateOf(prefs.getString(Keys.BAR_STYLE, null) ?: "classic")
        private set
    /** "theme", "cover" or "custom". */
    var barColor by mutableStateOf(prefs.getString(Keys.BAR_COLOR, null) ?: "theme")
        private set
    var barTint by mutableStateOf(loadTint(Keys.BAR_TINT))
        private set
    var miniFloating by mutableStateOf(prefs.getBoolean(Keys.MINI_FLOATING, false))
        private set
    var miniTinted by mutableStateOf(prefs.getBoolean(Keys.MINI_TINTED, false))
        private set

    private fun loadTint(key: String): Tint {
        val parts = prefs.getString(key, null)?.split(",")?.mapNotNull { it.toFloatOrNull() }
        return if (parts?.size == 2) Tint(parts[0], parts[1]) else GraxifyTint
    }

    private fun saveTint(key: String, tint: Tint) = prefs.edit().putString(key, "${tint.hue},${tint.chroma}").apply()

    fun changeThemeMode(value: String) {
        themeMode = value
        prefs.edit().putString(Keys.THEME_MODE, value).apply()
    }

    fun changeThemeColor(value: String) {
        themeColor = value
        prefs.edit().putString(Keys.THEME_COLOR, value).apply()
    }

    fun changeThemeTint(value: Tint) {
        themeTint = value
        saveTint(Keys.THEME_TINT, value)
    }

    fun changeBarStyle(value: String) {
        barStyle = value
        prefs.edit().putString(Keys.BAR_STYLE, value).apply()
    }

    fun changeBarColor(value: String) {
        barColor = value
        prefs.edit().putString(Keys.BAR_COLOR, value).apply()
    }

    fun changeBarTint(value: Tint) {
        barTint = value
        saveTint(Keys.BAR_TINT, value)
    }

    fun changeMiniFloating(value: Boolean) {
        miniFloating = value
        prefs.edit().putBoolean(Keys.MINI_FLOATING, value).apply()
    }

    fun changeMiniTinted(value: Boolean) {
        miniTinted = value
        prefs.edit().putBoolean(Keys.MINI_TINTED, value).apply()
    }

    // ── Lyrics and sound devices ──

    var lyricsOnline by mutableStateOf(prefs.getBoolean(Keys.LYRICS_ONLINE, true))
        private set
    /** A folder (tree URI) the user opened to Graxify, for .lrc files; empty when there is none. */
    var lyricsFolder by mutableStateOf(prefs.getString(Keys.LYRICS_FOLDER, null) ?: "")
        private set
    /** Names the user gave to headphones and other sound devices, by [AudioOutput.key]. */
    var deviceNames by mutableStateOf(loadDeviceNames())
        private set

    /** Smart autoplay: similar songs from YouTube Music are added when the last song starts. */
    var autoplay by mutableStateOf(prefs.getBoolean(Keys.AUTOPLAY, true))
        private set

    /** Who this phone is in a Jam: made up once, so rejoining after a network change counts as the same person. */
    val jamMember: String = prefs.getString(Keys.JAM_MEMBER, null) ?: java.util.UUID.randomUUID().toString().also {
        prefs.edit().putString(Keys.JAM_MEMBER, it).apply()
    }

    var jamName by mutableStateOf(prefs.getString(Keys.JAM_NAME, null) ?: "")
        private set

    fun changeJamName(value: String) {
        jamName = value
        prefs.edit().putString(Keys.JAM_NAME, value).apply()
    }

    fun changeAutoplay(value: Boolean) {
        autoplay = value
        prefs.edit().putBoolean(Keys.AUTOPLAY, value).apply()
    }

    fun changeLyricsOnline(value: Boolean) {
        lyricsOnline = value
        prefs.edit().putBoolean(Keys.LYRICS_ONLINE, value).apply()
    }

    fun changeLyricsFolder(value: String) {
        lyricsFolder = value
        prefs.edit().putString(Keys.LYRICS_FOLDER, value).apply()
    }

    /** An empty name goes back to the device's own name. */
    fun nameDevice(key: String, name: String) {
        deviceNames = if (name.isBlank()) deviceNames - key else deviceNames + (key to name)
        prefs.edit().putString(Keys.DEVICE_NAMES, JSONObject(deviceNames).toString()).apply()
    }

    private fun loadDeviceNames(): Map<String, String> = try {
        val data = JSONObject(prefs.getString(Keys.DEVICE_NAMES, "{}") ?: "{}")
        data.keys().asSequence().associateWith { data.getString(it) }
    } catch (e: Exception) {
        emptyMap()
    }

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

    fun setPlaylistPaths(id: String, paths: List<String>) =
        savePlaylists(playlists.map { if (it.id == id) it.copy(paths = paths.distinct()) else it })

    fun renamePlaylist(id: String, name: String) =
        savePlaylists(playlists.map { if (it.id == id) it.copy(name = name) else it })

    fun deletePlaylist(id: String) = savePlaylists(playlists.filter { it.id != id })

    fun setPlaylistShown(id: String, shown: Boolean) =
        savePlaylists(playlists.map { if (it.id == id) it.copy(shown = shown) else it })

    private fun loadPlaylists(): List<Playlist> = try {
        val array = JSONArray(prefs.getString(Keys.PLAYLISTS, "[]"))
        (0 until array.length()).map { i ->
            val item = array.getJSONObject(i)
            val paths = item.getJSONArray("paths")
            Playlist(item.getString("id"), item.getString("name"), (0 until paths.length()).map { paths.getString(it) }, item.optBoolean("shown"),
                item.optLong("changedAt"))
        }
    } catch (e: Exception) {
        emptyList()
    }

    /** Saves the playlists; the ones that changed note when, for the sync with the account. */
    private fun savePlaylists(list: List<Playlist>, stamp: Boolean = true) {
        val before = playlists.associateBy { it.id }
        val now = System.currentTimeMillis()
        val stamped = if (!stamp) list else list.map { p ->
            val old = before[p.id]
            if (old == null || old.name != p.name || old.paths != p.paths || old.shown != p.shown) p.copy(changedAt = now) else p
        }
        playlists = stamped
        val array = JSONArray()
        stamped.forEach { p ->
            val item = JSONObject().put("id", p.id).put("name", p.name).put("paths", JSONArray(p.paths)).put("shown", p.shown)
            if (p.changedAt > 0) item.put("changedAt", p.changedAt)
            array.put(item)
        }
        prefs.edit().putString(Keys.PLAYLISTS, array.toString()).apply()
    }

    /** The library after a sync with the account. */
    fun replaceLibrary(list: List<Playlist>, favoritePaths: Set<String>) {
        savePlaylists(list, stamp = false)
        favorites = favoritePaths
        prefs.edit().putStringSet(Keys.FAVORITES, HashSet(favorites)).apply()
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
