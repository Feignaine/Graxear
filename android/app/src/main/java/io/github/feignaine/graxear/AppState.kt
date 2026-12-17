package io.github.feignaine.graxear

import android.Manifest
import android.app.Application
import android.content.Context
import android.content.pm.PackageManager
import android.net.ConnectivityManager
import android.os.Build
import android.widget.Toast
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.ContextCompat
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import androidx.media3.common.MediaItem
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File
import java.util.Locale

sealed interface Screen {
    data object Home : Screen
    data object Search : Screen
    data object Player : Screen
    data object Queue : Screen
    data object Settings : Screen
    data object Equalizer : Screen
    data object Favorites : Screen
    data class AlbumPage(val albumId: Long) : Screen
    data class ArtistPage(val name: String) : Screen
    data class PlaylistPage(val id: String) : Screen
}

/** Everything the screens share: library, settings, player and navigation. Survives screen rotation. */
class AppState(val context: Context, private val scope: CoroutineScope) {
    val store = Store(context)
    val player = PlayerConnection(context)

    private var allSongs: List<Song> = emptyList()
    private var serverSongs: List<Song> = emptyList()
    private val serverCache = File(context.filesDir, "server-library.json")
    var library by mutableStateOf(Library.Empty)
        private set
    var loading by mutableStateOf(false)
        private set
    var loaded by mutableStateOf(false)
        private set

    val stack = mutableStateListOf<Screen>(Screen.Home)
    var homeTab by mutableIntStateOf(0)

    /** Songs waiting for the "Add to playlist" / "New playlist" dialogs. */
    var playlistRequest by mutableStateOf<List<Song>?>(null)
    var newPlaylistRequest by mutableStateOf<List<Song>?>(null)

    /** Whether the last scan could read the phone's music files. */
    var scannedLocal by mutableStateOf(false)
        private set

    // ── Music server ──
    var serverBusy by mutableStateOf(false)
        private set
    var serverError by mutableStateOf<String?>(null)
        private set
    var serverSongCount by mutableIntStateOf(0)
        private set

    // ── Radio ──
    /** 0 = stations from the phone's country, 1 = most popular worldwide, 2 = saved. */
    var radioMode by mutableIntStateOf(0)
    var radioQuery by mutableStateOf("")
    var stations by mutableStateOf<List<Station>>(emptyList())
        private set
    var radioLoading by mutableStateOf(false)
        private set
    var radioError by mutableStateOf<String?>(null)
        private set
    private var radioJob: Job? = null
    val countryCode: String = Locale.getDefault().country.takeIf { it.length == 2 } ?: "ID"

    init {
        ServerLinks.config = store.server
        // Server songs at full quality on Wi-Fi, at the chosen bit rate on mobile data.
        ServerLinks.maxBitRateProvider = { if (isMetered()) store.mobileBitRate else 0 }
        player.onError = { message -> toast(t("playError") + ": " + message) }
        if (store.server != null && serverCache.exists()) {
            serverSongs = try {
                Subsonic.fromJson(serverCache.readText())
            } catch (e: Exception) {
                emptyList()
            }
            serverSongCount = serverSongs.size
        }
    }

    private fun isMetered(): Boolean = try {
        (context.getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager).isActiveNetworkMetered
    } catch (e: Exception) {
        false
    }

    fun hasMusicPermission(): Boolean {
        val permission = if (Build.VERSION.SDK_INT >= 33) Manifest.permission.READ_MEDIA_AUDIO else Manifest.permission.READ_EXTERNAL_STORAGE
        return ContextCompat.checkSelfPermission(context, permission) == PackageManager.PERMISSION_GRANTED
    }

    fun open(screen: Screen) {
        if (stack.last() != screen) stack.add(screen)
    }

    fun back() {
        if (stack.size > 1) stack.removeAt(stack.lastIndex)
    }

    suspend fun reload() {
        if (loading) return
        loading = true
        try {
            scannedLocal = hasMusicPermission()
            allSongs = if (scannedLocal) withContext(Dispatchers.IO) { MediaStoreScanner.load(context) } else emptyList()
            rebuild()
            if (store.server != null) refreshServer(quiet = true)
        } catch (e: Exception) {
            toast(e.message ?: e.toString())
        } finally {
            loading = false
            loaded = true
        }
    }

    /** Phone songs (with the "hide short clips" setting applied) plus the music server's songs. */
    fun rebuild() {
        val minimum = store.minDurationSec * 1000L
        library = Library(allSongs.filter { it.durationMs <= 0 || it.durationMs >= minimum } + serverSongs)
    }

    /** Checks the login, then loads the server's songs. Returns an error message, or null when it worked. */
    suspend fun connectServer(address: String, user: String, password: String): String? {
        if (serverBusy) return null
        val config = ServerConfig.create(address, user, password)
        serverBusy = true
        try {
            withContext(Dispatchers.IO) { Subsonic.ping(config) }
        } catch (e: Exception) {
            serverBusy = false
            return describe(e)
        }
        store.saveServer(config)
        ServerLinks.config = config
        serverBusy = false
        refreshServer(quiet = false)
        return null
    }

    fun refreshServer(quiet: Boolean) {
        val config = store.server ?: return
        if (serverBusy) return
        serverBusy = true
        serverError = null
        scope.launch {
            try {
                val songs = withContext(Dispatchers.IO) {
                    Subsonic.loadSongs(config).also { serverCache.writeText(Subsonic.toJson(it)) }
                }
                if (store.server == config) {
                    serverSongs = songs
                    serverSongCount = songs.size
                    rebuild()
                    if (!quiet) toast(String.format(t("serverLoaded"), songs.size))
                }
            } catch (e: Exception) {
                serverError = describe(e)
                if (!quiet) toast(serverError ?: "")
            } finally {
                serverBusy = false
            }
        }
    }

    fun disconnectServer() {
        store.saveServer(null)
        ServerLinks.config = null
        serverSongs = emptyList()
        serverSongCount = 0
        serverError = null
        serverCache.delete()
        rebuild()
    }

    private fun describe(e: Exception): String = when (e) {
        is java.net.UnknownHostException -> t("errorHost")
        is java.net.ConnectException, is java.net.SocketTimeoutException -> t("errorConnect")
        is javax.net.ssl.SSLException -> t("errorSsl")
        else -> e.message ?: e.toString()
    }

    fun loadStations() {
        radioJob?.cancel()
        radioError = null
        if (radioMode == 2) {
            val query = radioQuery.trim()
            stations = store.savedStations.filter { query.isEmpty() || it.name.contains(query, ignoreCase = true) }
            radioLoading = false
            return
        }
        radioLoading = true
        val mode = radioMode
        val query = radioQuery
        radioJob = scope.launch {
            try {
                stations = withContext(Dispatchers.IO) {
                    when {
                        mode == 0 -> RadioBrowser.search(query, countryCode)
                        query.isNotBlank() -> RadioBrowser.search(query, null)
                        else -> RadioBrowser.top()
                    }
                }
            } catch (e: kotlinx.coroutines.CancellationException) {
                throw e
            } catch (e: Exception) {
                stations = emptyList()
                radioError = describe(e)
            } finally {
                radioLoading = false
            }
        }
    }

    fun playStation(station: Station) {
        player.playStation(station)
        scope.launch(Dispatchers.IO) { RadioBrowser.click(station) }
    }

    fun songOf(item: MediaItem?): Song? = item?.mediaId?.toLongOrNull()?.let { library.byId[it] }

    fun t(key: String): String = Texts.get(store.language, key)

    fun toast(text: String) = Toast.makeText(context, text, Toast.LENGTH_SHORT).show()
}

class MainViewModel(application: Application) : AndroidViewModel(application) {
    val state = AppState(application, viewModelScope)
}
