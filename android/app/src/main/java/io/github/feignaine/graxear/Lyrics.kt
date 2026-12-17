package io.github.feignaine.graxear

import android.content.Context
import android.net.Uri
import android.provider.DocumentsContract
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.collectIsDraggedAsState
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.MoreVert
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.delay
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.io.FileInputStream
import java.io.IOException
import kotlin.math.abs

/** What to look lyrics up by. [song] is null for a radio station, where only the title it sends is known. */
data class LyricsQuery(val title: String, val artist: String, val album: String, val durationMs: Long, val song: Song?) {
    val key: String get() = song?.path ?: "$RadioPrefix$artist - $title"
}

enum class LyricsSource { FILE, TAGS, SERVER, LRCLIB, CHOSEN }

data class FoundLyrics(val lyrics: Lyrics, val source: LyricsSource)

/**
 * Looks for lyrics in this order: a file the user chose, an .lrc file next to the song, timed lyrics inside the song,
 * lyrics found earlier, the music server, LRCLIB; plain lyrics inside the song are used when nothing is timed.
 * Lyrics from the internet are kept on the phone, so they also work offline later.
 */
class LyricsRepository(private val context: Context, private val store: Store) {
    private val folder = File(context.filesDir, "lyrics")

    private fun file(key: String) = File(folder, java.lang.Long.toHexString(remoteId(key)) + ".json")

    private fun saved(key: String): JSONObject? = try {
        JSONObject(file(key).readText())
    } catch (e: Exception) {
        null
    }

    private fun save(key: String, change: JSONObject.() -> Unit) {
        val data = (saved(key) ?: JSONObject()).apply(change)
        folder.mkdirs()
        if (data.length() == 0) file(key).delete() else file(key).writeText(data.toString())
    }

    private fun keep(key: String, text: String, source: LyricsSource) = save(key) { put("text", text).put("source", source.name) }

    fun offset(key: String): Long = saved(key)?.optLong("offset") ?: 0L

    fun saveOffset(key: String, offsetMs: Long) = save(key) { if (offsetMs == 0L) remove("offset") else put("offset", offsetMs) }

    /** Keeps the lyrics of a text file the user picked. Returns false when there are none in it. */
    fun choose(key: String, uri: Uri): Boolean {
        val text = readText(uri) ?: return false
        if (Lrc.parse(text) == null) return false
        keep(key, text, LyricsSource.CHOSEN)
        return true
    }

    private fun readText(uri: Uri): String? = context.contentResolver.openInputStream(uri)?.use { input ->
        val buffer = ByteArray(1024 * 1024)
        var size = 0
        while (size < buffer.size) {
            val count = input.read(buffer, size, buffer.size - size)
            if (count < 0) break
            size += count
        }
        Lrc.decode(buffer.copyOf(size))
    }

    /** [refresh] forgets what was found or chosen before. Throws when only the connection kept it from finding lyrics. */
    fun load(query: LyricsQuery, refresh: Boolean): FoundLyrics? {
        val key = query.key
        if (refresh) save(key) { remove("text"); remove("source") }
        val kept = saved(key)?.let { data ->
            val source = LyricsSource.entries.firstOrNull { it.name == data.optString("source") }
            val lyrics = Lrc.parse(data.optString("text"))
            if (source == null || lyrics == null) null else FoundLyrics(lyrics, source)
        }
        if (kept?.source == LyricsSource.CHOSEN) return kept

        val song = query.song
        var plain: FoundLyrics? = null
        if (song != null && !song.remote) {
            sideFile(song)?.let { Lrc.parse(it) }?.let { return FoundLyrics(it, LyricsSource.FILE) }
            val inside = tags(song)?.let { Lrc.parse(it) }?.let { FoundLyrics(it, LyricsSource.TAGS) }
            if (inside?.lyrics?.synced == true) return inside
            plain = inside
        }
        if (kept != null) return if (kept.lyrics.synced) kept else plain ?: kept

        var problem: Exception? = null
        val config = ServerLinks.config
        if (song != null && song.remote && config != null) {
            try {
                val text = Subsonic.lyrics(config, song)
                val lyrics = text?.let { Lrc.parse(it) }
                if (text != null && lyrics != null) {
                    if (lyrics.synced) {
                        keep(key, text, LyricsSource.SERVER)
                        return FoundLyrics(lyrics, LyricsSource.SERVER)
                    }
                    plain = FoundLyrics(lyrics, LyricsSource.SERVER)
                }
            } catch (e: Exception) {
                problem = e
            }
        }
        if (store.lyricsOnline) {
            try {
                val text = LrcLib.find(query)
                val lyrics = text?.let { Lrc.parse(it) }
                if (text != null && lyrics != null && (lyrics.synced || plain == null)) {
                    keep(key, text, LyricsSource.LRCLIB)
                    return FoundLyrics(lyrics, LyricsSource.LRCLIB)
                }
                problem = null
            } catch (e: Exception) {
                problem = e
            }
        }
        if (plain == null && problem != null) throw problem
        return plain
    }

    private fun tags(song: Song): String? = try {
        context.contentResolver.openFileDescriptor(song.uri, "r")?.use { descriptor ->
            FileInputStream(descriptor.fileDescriptor).channel.use { TagLyrics.read(it) }
        }
    } catch (e: Exception) {
        null
    }

    /** "Song.lrc" next to "Song.flac". Newer Android versions hide such files unless the user opens the folder to Graxear. */
    private fun sideFile(song: Song): String? {
        val lrcPath = song.path.substringBeforeLast('.') + ".lrc"
        try {
            val direct = File(lrcPath)
            if (direct.canRead()) return Lrc.decode(direct.readBytes())
        } catch (e: Exception) {
        }
        val tree = store.lyricsFolder.takeIf { it.isNotEmpty() }?.let { Uri.parse(it) } ?: return null
        // Document IDs look like "primary:Music/Album/Song.lrc", or "1234-ABCD:…" on an SD card.
        val primary = "/storage/emulated/0/"
        val inPlace = if (lrcPath.startsWith(primary)) "primary:" + lrcPath.removePrefix(primary)
            else lrcPath.removePrefix("/storage/").let { it.substringBefore('/') + ":" + it.substringAfter('/') }
        val root = DocumentsContract.getTreeDocumentId(tree)
        val inRoot = root + (if (root.endsWith(":")) "" else "/") + lrcPath.substringAfterLast('/')
        for (id in listOf(inPlace, inRoot)) {
            try {
                readText(DocumentsContract.buildDocumentUriUsingTree(tree, id))?.let { return it }
            } catch (e: Exception) {
                // not there
            }
        }
        return null
    }
}

/** lrclib.net: a free, open lyrics database. It is sent the song's title, artist, album and length, nothing else. */
object LrcLib {
    private const val BASE = "https://lrclib.net/api"

    fun find(query: LyricsQuery): String? {
        if (query.title.isBlank() || query.artist.isBlank()) return null
        val seconds = query.durationMs / 1000
        var exact: JSONObject? = null
        if (seconds > 0 && query.album.isNotBlank()) {
            exact = get("$BASE/get?track_name=${enc(query.title)}&artist_name=${enc(query.artist)}&album_name=${enc(query.album)}&duration=$seconds")
                ?.let { JSONObject(it) }
            timed(exact)?.let { return it }
        }
        // Without "(feat. …)", "[Remastered]" and second artists, more songs are found.
        val title = query.title.replace(Regex("""\s*[(\[](feat|ft|with|remaster|live|official|lyric|audio|explicit)[^)\]]*[)\]]""", RegexOption.IGNORE_CASE), "")
            .replace(Regex("""\s+-\s+.*(remaster|version|mono|stereo).*$""", RegexOption.IGNORE_CASE), "")
        val artist = query.artist.split(Regex("""\s*[;/]\s*|,\s+|\s+(feat\.?|ft\.?|&)\s+""", RegexOption.IGNORE_CASE)).first()
        val results = get("$BASE/search?track_name=${enc(title.ifBlank { query.title })}&artist_name=${enc(artist.ifBlank { query.artist })}")
            ?.let { JSONArray(it) } ?: JSONArray()
        val list = (0 until results.length()).map { results.getJSONObject(it) }
        fun distance(item: JSONObject) = if (seconds <= 0) 0.0 else abs(item.optDouble("duration", 0.0) - seconds)
        // Timed lyrics only fit the same recording, so the length has to match.
        list.filter { timed(it) != null && distance(it) <= 3 }.minByOrNull { distance(it) }?.let { return timed(it) }
        return plain(exact) ?: list.filter { plain(it) != null }.minByOrNull { distance(it) }?.let { plain(it) }
    }

    private fun timed(item: JSONObject?): String? = text(item, "syncedLyrics")
    private fun plain(item: JSONObject?): String? = text(item, "plainLyrics")
    private fun text(item: JSONObject?, name: String): String? =
        if (item == null || item.isNull(name)) null else item.optString(name).takeIf { it.isNotBlank() }

    private fun get(url: String): String? = try {
        httpGet(url, 12000)
    } catch (e: IOException) {
        if (e.message == "HTTP 404") null else throw e
    }
}

// ───── Screen ─────

@Composable
fun LyricsScreen(state: AppState) {
    val player = state.player
    val query = state.lyricsQuery()
    val view = LocalView.current
    LaunchedEffect(query?.key) { state.loadLyrics() }
    DisposableEffect(Unit) {
        view.keepScreenOn = true
        onDispose { view.keepScreenOn = false }
    }
    val picker = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri -> if (uri != null) state.chooseLyrics(uri) }
    val pick = { picker.launch(arrayOf("*/*")) }
    var timing by remember { mutableStateOf(false) }
    val found = state.lyrics

    Column(Modifier.fillMaxSize().swipeToClose(onDown = { state.back() })) {
        TopBar(query?.title?.ifEmpty { null } ?: tr("lyrics"), state, back = true, modifier = Modifier.onSwipe(down = { state.back() })) {
            var menu by remember { mutableStateOf(false) }
            IconButton(onClick = { menu = true }) { Icon(Icons.Filled.MoreVert, contentDescription = tr("lyricsOptions")) }
            DropdownMenu(expanded = menu, onDismissRequest = { menu = false }) {
                if (found?.lyrics?.synced == true) {
                    DropdownMenuItem(text = { Text(tr("lyricsTiming")) }, onClick = { menu = false; timing = !timing })
                }
                DropdownMenuItem(text = { Text(tr("lyricsChoose")) }, onClick = { menu = false; pick() })
                DropdownMenuItem(text = { Text(tr("lyricsAgain")) }, onClick = { menu = false; state.loadLyrics(refresh = true) })
            }
        }
        if (timing && found?.lyrics?.synced == true) {
            Row(
                Modifier.fillMaxWidth().padding(horizontal = 20.dp, vertical = 4.dp),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                OutlinedButton(onClick = { state.shiftLyrics(-500) }) { Text(tr("lyricsLater"), color = GxText) }
                Text("%+.1f s".format(state.lyricsOffset / 1000f), color = GxMuted, fontSize = 13.sp)
                OutlinedButton(onClick = { state.shiftLyrics(500) }) { Text(tr("lyricsEarlier"), color = GxText) }
            }
        }
        when {
            query == null -> Hint(tr("nothingPlaying"))
            state.lyricsLoading -> Centered {
                CircularProgressIndicator(color = GxLime)
                Text(tr("lyricsLoading"), color = GxMuted, modifier = Modifier.padding(top = 16.dp))
            }
            found == null -> Centered {
                Text(tr("lyricsNone"), color = GxText, fontSize = 18.sp, fontWeight = FontWeight.SemiBold, textAlign = TextAlign.Center)
                Text(
                    state.lyricsError ?: tr(if (state.store.lyricsOnline) "lyricsNoneHint" else "lyricsOfflineHint"),
                    color = GxMuted,
                    fontSize = 14.sp,
                    textAlign = TextAlign.Center,
                    modifier = Modifier.padding(top = 6.dp, bottom = 16.dp),
                )
                OutlinedButton(onClick = { state.loadLyrics(refresh = true) }) { Text(tr("lyricsAgain"), color = GxText) }
                OutlinedButton(onClick = pick) { Text(tr("lyricsChoose"), color = GxText) }
            }
            else -> LyricsView(state, player, found)
        }
    }
}

@Composable
private fun LyricsView(state: AppState, player: PlayerConnection, found: FoundLyrics) {
    val lyrics = found.lyrics
    val list = rememberLazyListState()
    val dragged by list.interactionSource.collectIsDraggedAsState()
    var active by remember(found) { mutableIntStateOf(-1) }
    // Scrolling by hand wins for a few seconds, then the lyrics follow the song again.
    var follow by remember(found) { mutableStateOf(true) }
    LaunchedEffect(dragged) {
        if (dragged) follow = false else {
            delay(3500)
            follow = true
        }
    }
    if (lyrics.synced) {
        LaunchedEffect(found) {
            while (true) {
                active = lyrics.indexAt(player.position + state.lyricsOffset)
                delay(100)
            }
        }
        LaunchedEffect(active, follow) { if (follow) list.animateScrollToItem(active.coerceAtLeast(0)) }
    }
    BoxWithConstraints(Modifier.fillMaxSize()) {
        val center = if (lyrics.synced) maxHeight * 0.38f else 12.dp
        LazyColumn(Modifier.fillMaxSize(), state = list, contentPadding = PaddingValues(top = center, bottom = center + 24.dp)) {
            itemsIndexed(lyrics.lines) { index, line ->
                if (!lyrics.synced) {
                    Text(line.text, color = GxText, fontSize = 17.sp, lineHeight = 25.sp, modifier = Modifier.fillMaxWidth().padding(horizontal = 24.dp, vertical = 2.dp))
                } else {
                    val now = index == active
                    Text(
                        line.text.ifEmpty { "♪" },
                        color = if (now) GxLime else if (index < active) GxFaint else GxMuted,
                        fontSize = 22.sp,
                        lineHeight = 30.sp,
                        fontWeight = FontWeight.Bold,
                        modifier = Modifier.fillMaxWidth()
                            .clickable {
                                player.seekTo((line.timeMs - state.lyricsOffset).coerceAtLeast(0))
                                follow = true
                            }
                            .semantics { selected = now }
                            .padding(horizontal = 24.dp, vertical = 9.dp),
                    )
                }
            }
            item {
                val source = when (found.source) {
                    LyricsSource.FILE, LyricsSource.CHOSEN -> tr("lyricsFromFile")
                    LyricsSource.TAGS -> tr("lyricsFromTags")
                    LyricsSource.SERVER -> tr("fromServer")
                    LyricsSource.LRCLIB -> "LRCLIB"
                }
                Box(Modifier.fillMaxWidth().padding(24.dp)) {
                    Text(
                        source + if (lyrics.synced) "" else " · " + tr("lyricsPlain"),
                        color = GxMuted,
                        fontSize = 12.sp,
                        modifier = Modifier.widthIn(max = 480.dp),
                    )
                }
            }
        }
    }
}
