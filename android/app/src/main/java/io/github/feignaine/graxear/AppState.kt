@file:androidx.annotation.OptIn(androidx.media3.common.util.UnstableApi::class)

package io.github.feignaine.graxear

import android.Manifest
import android.app.Application
import android.content.Context
import android.content.pm.PackageManager
import android.net.ConnectivityManager
import android.net.Uri
import android.os.Build
import android.widget.Toast
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.core.content.ContextCompat
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import androidx.media3.common.MediaItem
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File
import java.util.Locale
import java.util.concurrent.ConcurrentHashMap

sealed interface Screen {
    data object Home : Screen
    data object Search : Screen
    data object Player : Screen
    data object Queue : Screen
    data object Lyrics : Screen
    data object Appearance : Screen
    data object Settings : Screen
    data object Equalizer : Screen
    data object Favorites : Screen
    data object Downloads : Screen
    data class AlbumPage(val albumId: Long) : Screen
    data class ArtistPage(val name: String) : Screen
    data class PlaylistPage(val id: String) : Screen
    data object Recap : Screen
}

/** Everything the screens share: library, settings, player and navigation. Survives screen rotation. */
class AppState(val context: Context, private val scope: CoroutineScope) {
    val store = Store(context)
    val player = PlayerConnection(context)
    /** Listening together with friends (see [JamSession]). */
    val jam = JamSession(this, scope)
    val account by lazy { AccountSession(this, scope, context.noBackupFilesDir) }
    /** Plays counted here (for Home, mixes and Recap), and what mutuals see. */
    val plays = PlayLog(context.filesDir, scope)
    val social by lazy { Social(this, scope) }
    private val listening = Listening(this)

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
    /** The bar at the bottom: 0 Home, 1 Library, 2 Friends. */
    var section by mutableIntStateOf(0)

    /** Songs waiting for the "Add to playlist" / "New playlist" dialogs. */
    var playlistRequest by mutableStateOf<List<Song>?>(null)
    var newPlaylistRequest by mutableStateOf<List<Song>?>(null)

    /** The "Import a playlist" link dialog, and the progress of an import while it runs. */
    var importLinkRequest by mutableStateOf(false)
    var importStatus by mutableStateOf<String?>(null)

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
    /** 0 = Indonesia, 1 = most popular worldwide, 2 = saved, 3 = the phone's country (when it is not Indonesia). */
    var radioMode by mutableIntStateOf(0)
    var radioQuery by mutableStateOf("")
    var stations by mutableStateOf<List<Station>>(emptyList())
        private set
    var radioLoading by mutableStateOf(false)
        private set
    var radioError by mutableStateOf<String?>(null)
        private set
    private var radioJob: Job? = null

    // ── YouTube Music ──
    /** YouTube songs the user keeps (in favorites or playlists), by path. Saved, because they are not in the library. */
    private val keptYouTube = ConcurrentHashMap<String, Song>()
    private val keptFile = File(context.filesDir, "youtube-songs.json")
    private val recentFile = File(context.filesDir, "youtube-recent.json")
    /** Every YouTube song shown or played in this session, so the player screen knows them. */
    private val seenYouTube = ConcurrentHashMap<Long, Song>()
    var recentYouTube by mutableStateOf<List<Song>>(emptyList())
        private set
    var ytQuery by mutableStateOf("")
    /** Where the Online tab searches: YouTube Music, or Audius (free songs uploaded by the artists themselves). */
    var onlineSource by mutableStateOf(store.prefs.getString("onlineSource", "youtube").takeIf { it == "audius" || it == "jamendo" } ?: "youtube")
        private set

    fun changeOnlineSource(source: String) {
        if (source == onlineSource) return
        onlineSource = source
        store.prefs.edit().putString("onlineSource", source).apply()
        searchYouTube(force = true)
    }
    var ytSongs by mutableStateOf<List<Song>>(emptyList())
        private set
    var ytLoading by mutableStateOf(false)
        private set
    var ytMoreLoading by mutableStateOf(false)
        private set
    var ytError by mutableStateOf<String?>(null)
        private set
    private var ytResults: YouTubeResults? = null
    private var ytSearched: String? = null
    private var ytJob: Job? = null

    val countryCode: String = Locale.getDefault().country.takeIf { it.length == 2 } ?: "ID"

    init {
        ServerLinks.config = store.server
        // Server songs at full quality on Wi-Fi, at the chosen bit rate on mobile data.
        ServerLinks.maxBitRateProvider = { if (isMetered()) store.mobileBitRate else 0 }
        player.onError = { message ->
            val blocked = message.contains("not a bot", true) || message.contains("blocked anonymous", true) ||
                message.contains("Got HTML document", true)
            toast(t("playError") + ": " + if (blocked) t("ytBlocked") else message)
        }
        if (store.server != null && serverCache.exists()) {
            serverSongs = try {
                Subsonic.fromJson(serverCache.readText())
            } catch (e: Exception) {
                emptyList()
            }
            serverSongCount = serverSongs.size
        }
        if (keptFile.exists()) YouTube.fromJson(keptFile.readText()).forEach { keptYouTube[it.path] = it }
        if (recentFile.exists()) recentYouTube = YouTube.fromJson(recentFile.readText())
        scope.launch(Dispatchers.IO) {
            Offline.init(context)
            savedPaths = Offline.saved()
        }
        // The library is synced with the account a little after something changes here.
        scope.launch {
            kotlinx.coroutines.delay(8000)
            snapshotFlow { Triple(store.playlists, store.favorites, recentYouTube) }.collectLatest {
                kotlinx.coroutines.delay(20000)
                account.backup(false)
            }
        }
        // What changed on other devices comes here: when Graxify is opened, and every minute while it is on screen.
        scope.launch {
            kotlinx.coroutines.delay(8000)
            while (true) {
                if (onScreen) {
                    account.backup(false)
                    social.pull()
                }
                kotlinx.coroutines.delay(60_000)
            }
        }
        // Listening time is counted once a second while a song plays.
        scope.launch {
            while (true) {
                kotlinx.coroutines.delay(1000)
                listening.tick()
            }
        }
        // Changes to playlists made together go to the account right away.
        scope.launch {
            snapshotFlow { store.playlists.filter { it.collab } }.collectLatest {
                kotlinx.coroutines.delay(1500)
                social.pushAll()
            }
        }
        // Blends follow what you listen to: taste is shared at most once a day, quietly.
        scope.launch {
            kotlinx.coroutines.delay(5000)
            account.shareTaste(false)
        }
        // Every YouTube song that starts playing goes to the top of "Recently played".
        scope.launch {
            snapshotFlow { player.current }.collect { item ->
                val song = songOf(item)
                if (song != null && song.online) addRecent(song)
            }
        }
        // Smart autoplay: when the last song of the queue starts, songs like it are added after it.
        scope.launch {
            snapshotFlow { Triple(player.current, player.hasNext, store.autoplay) }.collect { (item, hasNext, on) ->
                if (on && item != null && !hasNext && !player.isRadio && !jam.active) autoplay(item)
            }
        }
    }

    private var autoplayFor: String? = null

    private fun autoplay(item: androidx.media3.common.MediaItem) {
        val id = item.mediaId
        if (autoplayFor == id) return
        val seed = songOf(item) ?: return
        autoplayFor = id
        val inQueue = player.queue.map { it.mediaId }.toSet()
        val titles = player.queue.mapNotNull { it.mediaMetadata.title?.toString()?.let(::simplify) }.toSet()
        scope.launch {
            try {
                val found = withContext(Dispatchers.IO) { similarTo(seed) }
                if (player.current?.mediaId != id || player.hasNext) return@launch
                val added = found.filter { it.id.toString() !in inQueue && simplify(it.title) !in titles }.take(25)
                if (added.isEmpty()) return@launch
                seen(added)
                player.addToQueue(added)
                toast(t("autoplayAdded").format(added.size))
            } catch (e: kotlinx.coroutines.CancellationException) {
                throw e
            } catch (e: Exception) {
                autoplayFor = null
            }
        }
    }

    /** Songs like this one, without it. A song on the phone or server is looked up on YouTube Music first. */
    fun similarTo(song: Song): List<Song> {
        if (song.youtube) return YouTube.radio(song).drop(1)
        val query = listOf(song.artist, song.title).filter { it.isNotBlank() && !it.startsWith("<") }.joinToString(" ")
        val start = YouTube.search(query).songs.firstOrNull() ?: return emptyList()
        val radio = YouTube.radio(start)
        return if (simplify(start.title) == simplify(song.title)) radio.drop(1) else radio
    }

    private fun simplify(text: String): String =
        text.lowercase().replace(Regex("[(\\[].*?[)\\]]"), "").replace(Regex("[^\\p{L}\\p{N}]"), "")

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
                        mode == 0 -> RadioBrowser.indonesia(query)
                        mode == 3 -> RadioBrowser.search(query, countryCode)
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

    // ── Lyrics of the playing song ──

    private val lyricsRepository = LyricsRepository(context, store)
    private var lyricsJob: Job? = null
    private var lyricsKey: String? = null
    var lyrics by mutableStateOf<FoundLyrics?>(null)
        private set
    var lyricsLoading by mutableStateOf(false)
        private set
    /** Why the search failed (no connection, for example); null when there simply are no lyrics. */
    var lyricsError by mutableStateOf<String?>(null)
        private set
    /** Added to the playing position: above 0 the lyrics come earlier. */
    var lyricsOffset by mutableLongStateOf(0L)
        private set

    fun lyricsQuery(): LyricsQuery? {
        val item = player.current ?: return null
        songOf(item)?.let { return LyricsQuery(it.title, it.artist, it.album, it.durationMs, it) }
        val meta = player.metadata
        val title = (meta.title ?: item.mediaMetadata.title ?: "").toString()
        // Radio stations send "Artist - Title".
        return if (player.isRadio) LyricsQuery(title.substringAfter(" - ", ""), title.substringBefore(" - ", ""), "", 0, null)
        else LyricsQuery(title, (meta.artist ?: "").toString(), (meta.albumTitle ?: "").toString(), player.duration, null)
    }

    fun loadLyrics(refresh: Boolean = false) {
        val query = lyricsQuery()
        if (!refresh && query?.key == lyricsKey && (lyrics != null || lyricsLoading)) return
        lyricsJob?.cancel()
        lyrics = null
        lyricsError = null
        lyricsOffset = 0
        lyricsKey = query?.key
        lyricsLoading = query != null
        if (query == null) return
        lyricsJob = scope.launch {
            try {
                val (found, offset) = withContext(Dispatchers.IO) { lyricsRepository.load(query, refresh) to lyricsRepository.offset(query.key) }
                // A radio song cannot be followed: when it started is unknown.
                lyrics = if (player.isRadio) found?.copy(lyrics = found.lyrics.copy(synced = false)) else found
                lyricsOffset = offset
            } catch (e: kotlinx.coroutines.CancellationException) {
                throw e
            } catch (e: Exception) {
                val offline = e is java.net.UnknownHostException || e is java.net.ConnectException || e is java.net.SocketTimeoutException
                lyricsError = if (offline) t("lyricsNoConnection") else describe(e)
            }
            lyricsLoading = false
        }
    }

    fun chooseLyrics(uri: Uri) {
        val key = lyricsQuery()?.key ?: return
        scope.launch {
            val worked = withContext(Dispatchers.IO) {
                try {
                    lyricsRepository.choose(key, uri)
                } catch (e: Exception) {
                    false
                }
            }
            if (worked) {
                lyrics = null
                loadLyrics()
            } else {
                toast(t("lyricsBadFile"))
            }
        }
    }

    fun shiftLyrics(changeMs: Long) {
        val key = lyricsKey ?: return
        lyricsOffset += changeMs
        val offset = lyricsOffset
        scope.launch(Dispatchers.IO) { lyricsRepository.saveOffset(key, offset) }
    }

    fun chooseLyricsFolder(uri: Uri) {
        val old = store.lyricsFolder
        try {
            val read = android.content.Intent.FLAG_GRANT_READ_URI_PERMISSION
            context.contentResolver.takePersistableUriPermission(uri, read)
            if (old.isNotEmpty() && old != uri.toString()) context.contentResolver.releasePersistableUriPermission(Uri.parse(old), read)
        } catch (e: SecurityException) {
            // The old folder was already gone.
        }
        store.changeLyricsFolder(uri.toString())
        lyrics = null
        lyricsKey = null
    }

    fun songOf(item: MediaItem?): Song? {
        val id = item?.mediaId?.toLongOrNull() ?: return null
        library.byId[id]?.let { return it }
        seenYouTube[id]?.let { return it }
        // A YouTube song still in the player's queue from before the app was closed.
        val uri = item.requestMetadata.mediaUri ?: item.localConfiguration?.uri
        val meta = item.mediaMetadata
        Jamendo.idOfStream(uri)?.let { jamendoId ->
            return Jamendo.song(jamendoId, (meta.title ?: "").toString(), (meta.artist ?: "").toString(),
                (meta.albumTitle ?: "").toString(), meta.durationMs ?: 0L, meta.artworkUri?.toString()).also { seenYouTube[id] = it }
        }
        Audius.idOfStream(uri)?.let { audiusId ->
            return Audius.song(audiusId, (meta.title ?: "").toString(), (meta.artist ?: "").toString(),
                meta.durationMs ?: 0L, meta.artworkUri?.toString()).also { seenYouTube[id] = it }
        }
        if (uri?.scheme != YouTubeScheme) return null
        return YouTube.song(
            uri.schemeSpecificPart, (meta.title ?: "").toString(), (meta.artist ?: "").toString(),
            meta.durationMs ?: 0L, meta.artworkUri?.toString(),
        ).also { seenYouTube[id] = it }
    }

    /** A song by its path: from the library, or a YouTube song the user kept. */
    fun songByPath(path: String): Song? = library.byPath[path] ?: keptYouTube[path]

    /** Favorite songs: from the library and from YouTube. */
    fun favoriteSongs(): List<Song> {
        val favorites = store.favorites
        val youtube = favorites.filter { it.startsWith(YouTubePrefix) || it.startsWith(AudiusPrefix) || it.startsWith(JamendoPrefix) }.mapNotNull { keptYouTube[it] }
        return (library.songsByTitle.filter { it.path in favorites } + youtube)
            .sortedWith(compareBy(String.CASE_INSENSITIVE_ORDER, Song::title))
    }

    /** Remembers YouTube songs that go into favorites or playlists. */
    fun keep(songs: List<Song>) {
        val added = songs.filter { it.online && keptYouTube.put(it.path, it) == null }
        if (added.isEmpty()) return
        val all = keptYouTube.values.toList()
        scope.launch(Dispatchers.IO) { keptFile.writeText(YouTube.toJson(all)) }
    }

    // ── Offline: songs saved to play without internet ──
    /** Paths of the songs that are saved. */
    var savedPaths by mutableStateOf<Set<String>>(emptySet())
        private set
    /** Songs waiting to be saved or being saved, with how far along they are (0..1). */
    val saving = androidx.compose.runtime.mutableStateMapOf<String, Float>()
    private val saveQueue = ArrayDeque<Song>()
    private var saveJob: Job? = null
    @Volatile
    private var saveWriter: Pair<String, androidx.media3.datasource.cache.CacheWriter>? = null

    fun canSave(song: Song): Boolean = song.youtube || song.remote

    fun savedSongs(): List<Song> = savedPaths.mapNotNull { songByPath(it) }
        .sortedWith(compareBy(String.CASE_INSENSITIVE_ORDER, Song::title))

    fun save(songs: List<Song>) {
        val todo = songs.filter { canSave(it) && it.path !in savedPaths && it.path !in saving }.distinctBy { it.path }
        if (todo.isEmpty()) return
        keep(todo)
        todo.forEach { saving[it.path] = 0f; saveQueue.addLast(it) }
        if (todo.size > 1) toast(String.format(t("downloadStarted"), todo.size))
        if (saveJob?.isActive == true) return
        saveJob = scope.launch {
            var ready = 0
            var failed = 0
            var problem: String? = null
            while (true) {
                val song = saveQueue.removeFirstOrNull() ?: break
                if (song.path !in saving) continue // cancelled while waiting
                try {
                    withContext(Dispatchers.IO) {
                        var shown = 0
                        val writer = Offline.save(context, song) { part ->
                            val percent = (part * 100).toInt()
                            if (percent != shown) {
                                shown = percent
                                if (song.path in saving) saving[song.path] = part
                            }
                        }
                        if (writer != null) {
                            saveWriter = song.path to writer
                            writer.cache()
                        }
                        Offline.finished(context, song)
                    }
                    if (Offline.has(song.path)) ready++ else if (song.path in saving) failed++
                } catch (e: kotlinx.coroutines.CancellationException) {
                    throw e
                } catch (e: Exception) {
                    if (song.path in saving) {
                        failed++
                        problem = if (song.youtube) describeYouTube(e) else (e.message ?: e.javaClass.simpleName)
                    }
                } finally {
                    saveWriter = null
                    saving.remove(song.path)
                    savedPaths = Offline.saved()
                }
            }
            if (failed > 0) toast(String.format(t("downloadFailed"), failed, problem ?: ""))
            else if (ready > 0) toast(String.format(t("downloadsDone"), ready))
        }
    }

    fun unsave(songs: List<Song>) {
        val paths = songs.map { it.path }.toSet()
        paths.forEach { saving.remove(it) }
        saveWriter?.let { (path, writer) -> if (path in paths) writer.cancel() }
        savedPaths = savedPaths - paths
        scope.launch(Dispatchers.IO) {
            Offline.remove(context, paths)
            savedPaths = Offline.saved()
        }
    }

    fun unsaveAll() {
        saving.clear()
        saveQueue.clear()
        saveWriter?.second?.cancel()
        savedPaths = emptySet()
        scope.launch(Dispatchers.IO) {
            Offline.removeAll(context)
            savedPaths = Offline.saved()
        }
    }

    suspend fun savedBytes(): Long = withContext(Dispatchers.IO) { Offline.size(context) }

    fun toggleFavorite(song: Song) {
        keep(listOf(song))
        store.toggleFavorite(song)
    }

    /** Graxify is on screen: the library is synced with the account now and then. */
    var onScreen = false
        set(value) {
            if (value && !field) account.backup(false)
            field = value
        }

    /** Recently played YouTube songs from the account's backup, on a phone that has none yet. */
    fun restoreRecent(songs: List<Song>) {
        if (recentYouTube.isNotEmpty() || songs.isEmpty()) return
        keep(songs)
        recentYouTube = songs.distinctBy { it.path }.take(50)
        val list = recentYouTube
        scope.launch(Dispatchers.IO) { recentFile.writeText(YouTube.toJson(list)) }
    }

    private fun addRecent(song: Song) {
        if (recentYouTube.firstOrNull()?.path == song.path) return
        recentYouTube = (listOf(song) + recentYouTube.filter { it.path != song.path }).take(50)
        val list = recentYouTube
        scope.launch(Dispatchers.IO) { recentFile.writeText(YouTube.toJson(list)) }
    }

    fun seen(songs: List<Song>) = songs.forEach { seenYouTube[it.id] = it }

    private fun describeYouTube(e: Exception): String = when (e) {
        is java.net.UnknownHostException, is java.net.ConnectException, is java.net.SocketTimeoutException -> t("ytOffline")
        is org.schabi.newpipe.extractor.exceptions.ReCaptchaException,
        is org.schabi.newpipe.extractor.exceptions.SignInConfirmNotBotException -> t("ytBlocked")
        else -> e.message ?: e.toString()
    }

    /** Searches YouTube Music for [ytQuery] (unless that search is already shown). */
    fun searchYouTube(force: Boolean = false) {
        val query = ytQuery.trim()
        if (!force && query == ytSearched && (ytLoading || ytError == null)) return
        ytJob?.cancel()
        ytSearched = query
        ytError = null
        ytMoreLoading = false
        if (query.isEmpty()) {
            ytSongs = emptyList()
            ytResults = null
            ytLoading = false
            return
        }
        ytLoading = true
        ytJob = scope.launch {
            try {
                val results = withContext(Dispatchers.IO) {
                    when (onlineSource) {
                        "audius" -> YouTubeResults(Audius.search(query), null, null)
                        "jamendo" -> YouTubeResults(Jamendo.search(query), null, null)
                        else -> YouTube.search(query)
                    }
                }
                seen(results.songs)
                ytResults = results
                ytSongs = results.songs
            } catch (e: kotlinx.coroutines.CancellationException) {
                throw e
            } catch (e: Exception) {
                ytSongs = emptyList()
                ytResults = null
                ytError = describeYouTube(e)
            } finally {
                ytLoading = false
            }
        }
    }

    /** The next page of results, when scrolling reaches the end. */
    fun moreYouTube() {
        val results = ytResults ?: return
        if (ytMoreLoading || ytLoading || !results.hasMore) return
        ytMoreLoading = true
        ytJob = scope.launch {
            try {
                val more = withContext(Dispatchers.IO) { results.more() }
                seen(more.songs)
                ytResults = more
                ytSongs = (ytSongs + more.songs).distinctBy { it.path }
            } catch (e: kotlinx.coroutines.CancellationException) {
                throw e
            } catch (e: Exception) {
                ytResults = null // stop asking
            } finally {
                ytMoreLoading = false
            }
        }
    }

    fun playYouTube(songs: List<Song>, index: Int) {
        seen(songs)
        player.play(songs, index)
    }

    /** Plays songs like this one after it ("song radio"). The song keeps playing if it already is. */
    fun startYouTubeRadio(song: Song) {
        toast(t("songRadioLoading"))
        scope.launch {
            try {
                val songs = withContext(Dispatchers.IO) { listOf(song) + similarTo(song) }
                if (songs.size <= 1) {
                    toast(t("songRadioError"))
                    return@launch
                }
                seen(songs.filter { it.youtube })
                if (player.current?.mediaId == song.id.toString()) player.replaceUpcoming(songs.drop(1))
                else player.play(songs, 0)
            } catch (e: kotlinx.coroutines.CancellationException) {
                throw e
            } catch (e: Exception) {
                toast(t("songRadioError") + ": " + describeYouTube(e))
            }
        }
    }

    // ── Importing playlists from Spotify, YouTube, Apple Music or a song list ──

    fun importLink(link: String) {
        if (!PlaylistImport.understands(link)) {
            toast(t("importNotPlaylist"))
            return
        }
        if (importStatus != null) {
            toast(t("importBusy"))
            return
        }
        importStatus = t("importReading")
        scope.launch {
            try {
                val (name, songs) = withContext(Dispatchers.IO) { PlaylistImport.read(link) }
                matchAndCreate(name, songs)
            } catch (e: kotlinx.coroutines.CancellationException) {
                throw e
            } catch (e: Exception) {
                importStatus = null
                toast(describeImport(e))
            }
        }
    }

    /** A CSV (TuneMyMusic, Exportify…) or a text file of "Artist - Title" lines. */
    fun importFile(uri: Uri) {
        if (importStatus != null) {
            toast(t("importBusy"))
            return
        }
        importStatus = t("importReading")
        scope.launch {
            try {
                val (name, songs) = withContext(Dispatchers.IO) {
                    val text = context.contentResolver.openInputStream(uri)?.use { it.readBytes().toString(Charsets.UTF_8) } ?: ""
                    val file = context.contentResolver.query(uri, arrayOf(android.provider.OpenableColumns.DISPLAY_NAME), null, null, null)
                        ?.use { c -> if (c.moveToFirst()) c.getString(0) else null } ?: ""
                    file.substringBeforeLast('.') to PlaylistImport.fromText(text)
                }
                matchAndCreate(name, songs)
            } catch (e: kotlinx.coroutines.CancellationException) {
                throw e
            } catch (e: Exception) {
                importStatus = null
                toast(describeImport(e))
            }
        }
    }

    private suspend fun matchAndCreate(source: String, songs: List<WantedSong>) {
        if (songs.isEmpty()) {
            importStatus = null
            toast(t("importNotPlaylist"))
            return
        }
        val name = source.trim().ifEmpty { t("importDefaultName") }
        importStatus = t("importProgress").format(name, 0, songs.size)
        val local = library.songs
        try {
            val results = withContext(Dispatchers.IO) {
                PlaylistImport.match(songs, local) { done, total ->
                    scope.launch { if (importStatus != null) importStatus = t("importProgress").format(name, done, total) }
                }
            }
            val found = results.filterNotNull().distinctBy { it.path }
            importStatus = null
            if (found.isEmpty()) {
                toast(t("importNothing"))
                return
            }
            keep(found)
            seen(found.filter { it.youtube })
            val playlist = store.createPlaylist(name, found.map { it.path })
            open(Screen.PlaylistPage(playlist.id))
            val missing = results.count { it == null }
            toast(t("importDone").format(name, results.size - missing, results.size) +
                (if (missing > 0) t("importNotFound").format(missing) else ""))
        } catch (e: kotlinx.coroutines.CancellationException) {
            importStatus = null
            throw e
        } catch (e: Exception) {
            importStatus = null
            toast(describeImport(e))
        }
    }

    /** Listening history from Spotify, YouTube Music or Apple Music: the most played songs become a playlist, the latest go to recently played. */
    fun importHistory(uris: List<Uri>) {
        if (uris.isEmpty()) return
        if (importStatus != null) {
            toast(t("importBusy"))
            return
        }
        importStatus = t("historyReading")
        scope.launch {
            try {
                val songs = withContext(Dispatchers.IO) {
                    val reader = ListeningHistory.Reader()
                    for (uri in uris) {
                        val file = context.contentResolver.query(uri, arrayOf(android.provider.OpenableColumns.DISPLAY_NAME), null, null, null)
                            ?.use { c -> if (c.moveToFirst()) c.getString(0) else null } ?: ""
                        context.contentResolver.openInputStream(uri)?.use { reader.read(file, it) }
                    }
                    reader.result
                }
                matchHistory(songs)
            } catch (e: kotlinx.coroutines.CancellationException) {
                importStatus = null
                throw e
            } catch (e: Exception) {
                importStatus = null
                toast(e.message ?: e.toString())
            }
        }
    }

    private suspend fun matchHistory(songs: List<HeardSong>) {
        if (songs.isEmpty()) {
            importStatus = null
            toast(t("historyNothing"))
            return
        }
        val (top, recent) = ListeningHistory.choose(songs)
        val heard = top + recent.filter { it !in top }
        val name = t("historyPlaylist")
        importStatus = t("importProgress").format(name, 0, heard.size)
        val local = library.songs
        try {
            val results = withContext(Dispatchers.IO) {
                PlaylistImport.match(heard.map { ListeningHistory.wanted(it) }, local) { done, total ->
                    scope.launch { if (importStatus != null) importStatus = t("importProgress").format(name, done, total) }
                }
            }
            importStatus = null
            val found = HashMap<HeardSong, Song>()
            heard.forEachIndexed { i, song -> results[i]?.let { found[song] = it } }
            if (found.isEmpty()) {
                toast(t("importNothing"))
                return
            }
            keep(found.values.toList())
            seen(found.values.filter { it.youtube })
            // Recently played keeps what was played here; the imported songs come after it, newest first.
            val known = recentYouTube.map { it.path }.toMutableSet()
            val more = recent.mapNotNull { found[it] }.filter { it.youtube && known.add(it.path) }
            val list = (recentYouTube + more).take(50)
            val added = list.size - recentYouTube.size
            recentYouTube = list
            scope.launch(Dispatchers.IO) { recentFile.writeText(YouTube.toJson(list)) }
            val paths = top.mapNotNull { found[it]?.path }.distinct()
            if (paths.isNotEmpty()) {
                val old = store.playlists.firstOrNull { it.name == name }
                val playlist = if (old == null) store.createPlaylist(name, paths) else {
                    store.setPlaylistPaths(old.id, paths)
                    old
                }
                open(Screen.PlaylistPage(playlist.id))
            }
            toast(t("historyDone").format(paths.size, added))
            account.shareTaste(true)
        } catch (e: kotlinx.coroutines.CancellationException) {
            importStatus = null
            throw e
        } catch (e: Exception) {
            importStatus = null
            toast(describeImport(e))
        }
    }

    /** Finds the songs (here first, then YouTube Music) and puts them in a playlist; [replace] reuses one with that name. */
    fun makePlaylistFrom(name: String, songs: List<WantedSong>, replace: Boolean, done: () -> Unit) {
        if (importStatus != null) {
            toast(t("importBusy"))
            return
        }
        importStatus = t("importProgress").format(name, 0, songs.size)
        val local = library.songs
        scope.launch {
            try {
                val results = withContext(Dispatchers.IO) {
                    PlaylistImport.match(songs, local) { count, total ->
                        scope.launch { if (importStatus != null) importStatus = t("importProgress").format(name, count, total) }
                    }
                }
                importStatus = null
                val found = results.filterNotNull().distinctBy { it.path }
                if (found.isEmpty()) {
                    toast(t("importNothing"))
                    return@launch
                }
                keep(found)
                seen(found.filter { it.youtube })
                val old = if (replace) store.playlists.firstOrNull { it.name == name } else null
                val playlist = if (old == null) store.createPlaylist(name, found.map { it.path }) else {
                    store.setPlaylistPaths(old.id, found.map { it.path })
                    old
                }
                open(Screen.PlaylistPage(playlist.id))
                done()
            } catch (e: kotlinx.coroutines.CancellationException) {
                importStatus = null
                throw e
            } catch (e: Exception) {
                importStatus = null
                toast(describeImport(e))
            }
        }
    }

    private fun describeImport(e: Exception): String = when (e) {
        is NotAPlaylistException -> t("importNotPlaylist")
        is PrivatePlaylistException -> t("importPrivate")
        is org.schabi.newpipe.extractor.exceptions.ContentNotAvailableException -> t("importPrivate")
        else -> describeYouTube(e)
    }

    fun t(key: String): String = Texts.get(store.language, key)

    fun toast(text: String) = Toast.makeText(context, text, Toast.LENGTH_SHORT).show()
}

class MainViewModel(application: Application) : AndroidViewModel(application) {
    val state = AppState(application, viewModelScope)

    override fun onCleared() {
        state.jam.shutDown()
    }
}
