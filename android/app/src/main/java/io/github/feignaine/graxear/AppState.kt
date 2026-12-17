package io.github.feignaine.graxear

import android.app.Application
import android.content.Context
import android.widget.Toast
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.AndroidViewModel
import androidx.media3.common.MediaItem
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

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
class AppState(val context: Context) {
    val store = Store(context)
    val player = PlayerConnection(context)

    private var allSongs: List<Song> = emptyList()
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
            allSongs = withContext(Dispatchers.IO) { MediaStoreScanner.load(context) }
            rebuild()
        } catch (e: Exception) {
            toast(e.message ?: e.toString())
        } finally {
            loading = false
            loaded = true
        }
    }

    /** Applies the "hide short clips" setting. */
    fun rebuild() {
        val minimum = store.minDurationSec * 1000L
        library = Library(allSongs.filter { it.durationMs <= 0 || it.durationMs >= minimum })
    }

    fun songOf(item: MediaItem?): Song? = item?.mediaId?.toLongOrNull()?.let { library.byId[it] }

    fun t(key: String): String = Texts.get(store.language, key)

    fun toast(text: String) = Toast.makeText(context, text, Toast.LENGTH_SHORT).show()
}

class MainViewModel(application: Application) : AndroidViewModel(application) {
    val state = AppState(application)
}
