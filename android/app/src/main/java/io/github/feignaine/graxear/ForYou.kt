package io.github.feignaine.graxear

import android.content.Context
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.BitmapShader
import android.graphics.Canvas
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.RectF
import android.graphics.Shader
import android.graphics.Typeface
import android.media.MediaExtractor
import android.media.MediaFormat
import android.media.MediaMetadataRetriever
import android.net.Uri
import android.os.Build
import android.text.TextPaint
import android.text.TextUtils
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.AutoAwesome
import androidx.compose.material.icons.filled.Favorite
import androidx.compose.material.icons.filled.Home
import androidx.compose.material.icons.filled.LibraryMusic
import androidx.compose.material.icons.filled.People
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material.icons.filled.Share
import androidx.compose.material.icons.automirrored.filled.QueueMusic
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.FileProvider
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.io.File
import java.net.URL
import java.time.Instant
import java.time.LocalDate
import java.time.LocalTime
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale
import java.util.concurrent.ConcurrentHashMap
import kotlin.random.Random

// ───── For you: plays counted here, Home with shelves, Recap, quality badges and pictures to share ─────

class PlayRecord(
    val at: Long, val seconds: Int, val path: String, val title: String, val artist: String, val album: String,
    val hiRes: Boolean, val lossless: Boolean,
)

/** Every song heard (at least half of it, or 30 seconds), newest last; the same file format as on Windows and Linux. */
class PlayLog(folder: File, private val scope: CoroutineScope) {
    private val file = File(folder, "plays.tsv")
    private val records = ArrayList<PlayRecord>()
    /** Changes when a play is added, so screens that show plays are drawn again. */
    var version by mutableIntStateOf(0)
        private set

    init {
        scope.launch(Dispatchers.IO) {
            val read = try {
                if (!file.exists()) emptyList() else file.readLines().mapNotNull(::parse)
            } catch (e: Exception) { emptyList() }
            withContext(Dispatchers.Main) {
                records.addAll(0, read)
                version++
            }
        }
    }

    val all: List<PlayRecord> get() = records.toList()

    fun add(record: PlayRecord) {
        records += record
        version++
        val line = line(record)
        val trim = records.size > 60000
        if (trim) records.subList(0, records.size - 50000).clear()
        val keep = if (trim) records.toList() else null
        scope.launch(Dispatchers.IO) {
            try {
                if (keep != null) file.writeText(keep.joinToString("") { line(it) + "\n" }) else file.appendText(line + "\n")
            } catch (e: Exception) { }
        }
    }

    private fun clean(text: String) = text.replace('\t', ' ').replace('\n', ' ').replace('\r', ' ')

    // .NET ticks (100 ns since year 1), as Windows writes them.
    private fun line(r: PlayRecord) = listOf(
        (r.at * 10000 + 621355968000000000L).toString(), r.seconds.toString(), clean(r.path), clean(r.title), clean(r.artist), clean(r.album),
        (if (r.hiRes) "h" else "-") + (if (r.lossless) "l" else "-"),
    ).joinToString("\t")

    private fun parse(line: String): PlayRecord? {
        val p = line.split('\t')
        if (p.size < 7) return null
        val ticks = p[0].toLongOrNull() ?: return null
        return PlayRecord((ticks - 621355968000000000L) / 10000, p[1].toIntOrNull() ?: 0, p[2], p[3], p[4], p[5], 'h' in p[6], 'l' in p[6])
    }
}

/** What a file is: its format, bits and sample rate (read once per song). */
class Quality(val codec: String, val bits: Int, val rate: Int, val lossless: Boolean) {
    val hiRes: Boolean get() = lossless && (bits > 16 || rate > 48000)
    val text: String get() = listOfNotNull(codec, bits.takeIf { it > 0 }?.let { "$it-bit" },
        rate.takeIf { it > 0 }?.let { if (it % 1000 == 0) "${it / 1000} kHz" else String.format(Locale.US, "%.1f kHz", it / 1000.0) }).joinToString(" · ")

    companion object {
        private val cache = ConcurrentHashMap<String, Quality>()
        private val LosslessTypes = setOf("audio/flac", "audio/x-flac", "audio/wav", "audio/x-wav", "audio/alac", "audio/x-ape", "audio/ape",
            "audio/aiff", "audio/x-aiff", "audio/raw", "audio/dsd", "audio/x-dsf", "audio/x-dff")

        fun known(song: Song): Quality? = cache[song.path]

        fun lossless(mime: String) = mime.lowercase() in LosslessTypes

        /** Only for files on this phone; online songs are lossy and the music server does not say. */
        fun probe(context: Context, song: Song): Quality? {
            if (!song.local) return null
            cache[song.path]?.let { return it }
            var mime = song.mime
            var rate = 0
            var bits = 0
            try {
                val extractor = MediaExtractor()
                extractor.setDataSource(context, song.uri, null)
                for (i in 0 until extractor.trackCount) {
                    val format = extractor.getTrackFormat(i)
                    val type = format.getString(MediaFormat.KEY_MIME) ?: continue
                    if (!type.startsWith("audio/")) continue
                    mime = type
                    if (format.containsKey(MediaFormat.KEY_SAMPLE_RATE)) rate = format.getInteger(MediaFormat.KEY_SAMPLE_RATE)
                    if (format.containsKey("bits-per-sample")) bits = format.getInteger("bits-per-sample")
                    break
                }
                extractor.release()
            } catch (e: Exception) { }
            if (bits == 0 && Build.VERSION.SDK_INT >= 31) try {
                val retriever = MediaMetadataRetriever()
                retriever.setDataSource(context, song.uri)
                bits = retriever.extractMetadata(MediaMetadataRetriever.METADATA_KEY_BITS_PER_SAMPLE)?.toIntOrNull() ?: 0
                if (rate == 0) rate = retriever.extractMetadata(MediaMetadataRetriever.METADATA_KEY_SAMPLERATE)?.toIntOrNull() ?: 0
                retriever.release()
            } catch (e: Exception) { }
            val codec = when {
                mime.contains("flac") -> "FLAC"
                mime.contains("alac") -> "ALAC"
                mime.contains("wav") || mime.contains("raw") -> "WAV"
                mime.contains("aiff") -> "AIFF"
                mime.contains("ape") -> "APE"
                mime.contains("dsd") || mime.contains("dsf") || mime.contains("dff") -> "DSD"
                mime.contains("mpeg") -> "MP3"
                mime.contains("opus") -> "Opus"
                mime.contains("vorbis") || mime.contains("ogg") -> "Ogg"
                mime.contains("mp4a") || mime.contains("aac") || mime.contains("mp4") -> "AAC"
                else -> mime.substringAfter('/').uppercase()
            }
            return Quality(codec, bits, rate, lossless(mime)).also { cache[song.path] = it }
        }
    }
}

/** Counts how long the song playing now was really heard, and logs a play once it counts. */
class Listening(private val app: AppState) {
    private var path: String? = null
    private var song: Song? = null
    private var heard = 0

    /** Called once a second. */
    fun tick() {
        val player = app.player
        val item = player.current
        if (!player.isPlaying || item == null || player.isRadio) return
        val now = app.songOf(item) ?: return
        if (now.path != path) {
            flush()
            path = now.path
            song = now
            heard = 0
        }
        heard++
        if (heard % 4 == 0) app.social.playing(now, heard)
    }

    fun flush() {
        val heardSong = song ?: return
        val seconds = heard
        song = null
        path = null
        heard = 0
        val length = if (heardSong.durationMs > 0) heardSong.durationMs / 1000.0 else 240.0
        if (seconds < minOf(30.0, maxOf(10.0, length * 0.5))) return
        val quality = Quality.known(heardSong)
        app.plays.add(PlayRecord(System.currentTimeMillis(), seconds, heardSong.path, heardSong.title, heardSong.artist, heardSong.album,
            quality?.hiRes == true, quality?.lossless ?: Quality.lossless(heardSong.mime)))
    }
}

// ───── Home ─────

private fun greetingKey(): String = when (LocalTime.now().hour) {
    in 5..11 -> "fyMorning"
    in 12..14 -> "fyAfternoon"
    in 15..18 -> "fyEvening"
    else -> "fyNight"
}

/** Songs played lately, newest first, one each. */
private fun recentSongs(state: AppState, log: List<PlayRecord>): List<Song> {
    val seen = HashSet<String>()
    val out = ArrayList<Song>()
    for (record in log.asReversed()) {
        if (!seen.add(record.path)) continue
        state.songByPath(record.path)?.let { out += it }
        if (out.size >= 14) break
    }
    if (out.size < 6) state.recentYouTube.filter { seen.add(it.path) }.take(14 - out.size).forEach { out += it }
    return out
}

private fun topArtists(log: List<PlayRecord>, days: Long): List<Pair<String, Int>> {
    val from = System.currentTimeMillis() - days * 86400_000L
    return log.filter { it.at >= from && it.artist.isNotEmpty() }.groupBy { it.artist.lowercase() }.values
        .map { it.first().artist to it.size }.sortedByDescending { it.second }
}

/** Three mixes, each around one artist you play a lot, with others you play; they change every day. */
private fun dailyMixes(state: AppState, log: List<PlayRecord>): List<Pair<String, List<Song>>> {
    val songs = state.library.songs
    if (songs.isEmpty()) return emptyList()
    val top = topArtists(log, 60).map { it.first }.take(12)
    val byArtist = songs.groupBy { it.artist.lowercase() }
    val day = LocalDate.now().toEpochDay()
    val mixes = ArrayList<Pair<String, List<Song>>>()
    for ((index, artist) in top.withIndex()) {
        if (mixes.size >= 3) break
        val own = byArtist[artist.lowercase()] ?: continue
        val random = Random(day * 31 + index)
        val others = top.filter { it != artist }.flatMap { byArtist[it.lowercase()] ?: emptyList() }.shuffled(random).take(14)
        val mix = (own.shuffled(random).take(12) + others).shuffled(random).distinctBy { it.path }
        if (mix.size >= 5) mixes += artist to mix
    }
    return mixes
}

private fun rediscover(state: AppState, log: List<PlayRecord>): List<Album> {
    val recent = System.currentTimeMillis() - 30 * 86400_000L
    val playedLately = log.filter { it.at >= recent }.map { it.album.lowercase() }.toSet()
    val playedBefore = log.filter { it.at < recent }.map { it.album.lowercase() }.toSet()
    val albums = state.library.albums.filter { it.title.isNotEmpty() && it.title.lowercase() !in playedLately }
    val random = Random(LocalDate.now().toEpochDay())
    return (albums.filter { it.title.lowercase() in playedBefore }.shuffled(random) + albums.shuffled(random)).distinct().take(12)
}

@Composable
fun ForYouScreen(state: AppState) {
    val version = state.plays.version
    val log = remember(version) { state.plays.all }
    LaunchedEffect(Unit) { state.social.loadActivity() }
    val friends = state.social.friendsNow
    val recent = remember(version, state.library, state.recentYouTube) { recentSongs(state, log) }
    val mixes = remember(version, state.library) { dailyMixes(state, log) }
    val artists = remember(version, state.library) {
        topArtists(log, 90).mapNotNull { (name, _) -> state.library.artists.firstOrNull { it.name.equals(name, true) } }.take(12)
    }
    val albums = remember(version, state.library) { rediscover(state, log) }
    LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(bottom = 24.dp)) {
        item {
            Row(Modifier.fillMaxWidth().padding(start = 20.dp, end = 8.dp, top = 14.dp), verticalAlignment = Alignment.CenterVertically) {
                Column(Modifier.weight(1f)) {
                    Text(tr(greetingKey()), color = GxText, fontSize = 26.sp, fontWeight = FontWeight.Bold)
                    Text(LocalDate.now().format(DateTimeFormatter.ofPattern("EEEE, d MMMM", Locale(LocalLang.current))), color = GxMuted, fontSize = 13.sp)
                }
                IconButton(onClick = { state.open(Screen.Settings) }) { Icon(Icons.Filled.Settings, contentDescription = tr("settings"), tint = GxText) }
            }
        }
        if (state.library.songs.isEmpty() && log.isEmpty() && state.recentYouTube.isEmpty()) {
            item { Welcome(state) }
            return@LazyColumn
        }
        item { QuickTiles(state) }
        if (friends.isNotEmpty()) item {
            Shelf(tr("soFriends")) { items(friends, key = { it.optString("handle") }) { FriendCard(state, it) } }
        }
        if (recent.isNotEmpty()) item {
            Shelf(tr("fyRecent")) {
                items(recent, key = { it.path }) { song ->
                    ShelfCard(song.artworkUri, song.title, artistLabel(song.artist)) { state.player.play(recent, recent.indexOf(song)) }
                }
            }
        }
        if (mixes.isNotEmpty()) item {
            Shelf(tr("fyMixes")) {
                items(mixes.size) { i ->
                    val (artist, songs) = mixes[i]
                    MixCard(i + 1, songs.firstOrNull { it.artworkUri != null }?.artworkUri, trf("fyMixWith", artist)) { state.player.play(songs) }
                }
            }
        }
        item { RecapBanner(state, log) }
        if (artists.isNotEmpty()) item {
            Shelf(tr("fyTopArtists")) {
                items(artists, key = { it.name }) { artist ->
                    ShelfCard(artist.albums.firstNotNullOfOrNull { it.artworkUri }, artist.name, trf("songCount", artist.songCount), round = true) {
                        state.open(Screen.ArtistPage(artist.name))
                    }
                }
            }
        }
        if (albums.isNotEmpty()) item {
            Shelf(tr("fyRediscover")) {
                items(albums, key = { it.id }) { album ->
                    ShelfCard(album.artworkUri, album.title, artistLabel(album.artist)) { state.open(Screen.AlbumPage(album.id)) }
                }
            }
        }
    }
}

@Composable
private fun Welcome(state: AppState) {
    Column(Modifier.padding(20.dp).fillMaxWidth().clip(RoundedCornerShape(16.dp)).background(GxPanel).padding(24.dp)) {
        Text(tr("fyWelcome"), color = GxText, fontSize = 20.sp, fontWeight = FontWeight.Bold)
        Text(tr("fyWelcomeText"), color = GxMuted, fontSize = 14.sp, modifier = Modifier.padding(top = 6.dp))
        Button(
            onClick = { state.section = 1; state.homeTab = 4 },
            colors = ButtonDefaults.buttonColors(containerColor = GxLime, contentColor = GxOnLime),
            modifier = Modifier.padding(top = 16.dp),
        ) { Text(tr("fyOpenOnline"), fontWeight = FontWeight.SemiBold) }
    }
}

@Composable
private fun QuickTiles(state: AppState) {
    val tiles = ArrayList<Triple<String, @Composable () -> Unit, () -> Unit>>()
    tiles += Triple(tr("favorites"), @Composable { TileIcon(Icons.Filled.Favorite) }, { state.open(Screen.Favorites) })
    tiles += Triple(tr("fyRecap"), @Composable { TileIcon(Icons.Filled.AutoAwesome) }, { state.open(Screen.Recap) })
    state.store.playlists.take(4).forEach { playlist ->
        val cover = playlist.paths.firstNotNullOfOrNull { state.songByPath(it)?.artworkUri }
        tiles += Triple(playlist.name, @Composable {
            if (cover != null) Cover(cover, Modifier.fillMaxSize(), 0.dp)
            else TileIcon(if (playlist.collab) Icons.Filled.People else Icons.AutoMirrored.Filled.QueueMusic)
        }, { state.open(Screen.PlaylistPage(playlist.id)) })
    }
    Column(Modifier.padding(horizontal = 16.dp, vertical = 12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        tiles.chunked(2).forEach { row ->
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                row.forEach { (title, art, open) ->
                    Row(
                        Modifier.weight(1f).height(56.dp).clip(RoundedCornerShape(8.dp)).background(GxCard).clickable(onClick = open),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Box(Modifier.size(56.dp).background(GxLimeDark), contentAlignment = Alignment.Center) { art() }
                        Text(title, color = GxText, fontSize = 13.sp, fontWeight = FontWeight.SemiBold, maxLines = 2, overflow = TextOverflow.Ellipsis,
                            modifier = Modifier.padding(horizontal = 10.dp))
                    }
                }
                if (row.size == 1) Spacer(Modifier.weight(1f))
            }
        }
    }
}

@Composable
private fun TileIcon(icon: ImageVector) = Icon(icon, contentDescription = null, tint = GxLimeText, modifier = Modifier.size(24.dp))

@Composable
private fun Shelf(title: String, content: androidx.compose.foundation.lazy.LazyListScope.() -> Unit) {
    Text(title, color = GxText, fontSize = 20.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(start = 20.dp, top = 18.dp, bottom = 10.dp))
    LazyRow(contentPadding = PaddingValues(horizontal = 16.dp), horizontalArrangement = Arrangement.spacedBy(12.dp), content = content)
}

@Composable
private fun ShelfCard(cover: Uri?, title: String, subtitle: String, round: Boolean = false, badge: (@Composable () -> Unit)? = null, onClick: () -> Unit) {
    Column(Modifier.width(140.dp).clickable(onClick = onClick), horizontalAlignment = if (round) Alignment.CenterHorizontally else Alignment.Start) {
        Box(Modifier.size(140.dp)) {
            if (round) Box(Modifier.fillMaxSize().clip(CircleShape)) { Cover(cover, Modifier.fillMaxSize(), 0.dp) }
            else Cover(cover, Modifier.fillMaxSize(), 8.dp)
            badge?.invoke()
        }
        Text(title, color = GxText, fontSize = 13.sp, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis,
            modifier = Modifier.padding(top = 8.dp))
        Text(subtitle, color = GxMuted, fontSize = 12.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
}

@Composable
private fun MixCard(number: Int, cover: Uri?, subtitle: String, onClick: () -> Unit) {
    Column(Modifier.width(140.dp).clickable(onClick = onClick)) {
        Box(Modifier.size(140.dp).clip(RoundedCornerShape(8.dp))) {
            Cover(cover, Modifier.fillMaxSize(), 0.dp)
            Box(Modifier.fillMaxSize().background(Brush.verticalGradient(listOf(Color.Transparent, Color(0xCC0F0E17)))))
            Text(trf("fyMixName", number), color = Color.White, fontSize = 15.sp, fontWeight = FontWeight.Bold,
                modifier = Modifier.align(Alignment.BottomStart).padding(10.dp))
        }
        Text(trf("fyMixName", number), color = GxText, fontSize = 13.sp, fontWeight = FontWeight.SemiBold, modifier = Modifier.padding(top = 8.dp))
        Text(subtitle, color = GxMuted, fontSize = 12.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
}

@Composable
private fun FriendCard(state: AppState, friend: JSONObject) {
    val song = friend.optJSONObject("song") ?: JSONObject()
    val handle = friend.optString("handle")
    val name = friend.optString("name").ifEmpty { "@$handle" }
    val here = remember(song.toString(), state.library) { state.social.resolve(song) }
    val live = friend.optBoolean("live")
    val ago = ((System.currentTimeMillis() - friend.optLong("at")) / 60000).coerceAtLeast(1)
    val whenText = if (live) tr("soNow") else if (ago < 60) trf("soMinutes", ago) else trf("soHours", ago / 60)
    ShelfCard(here?.artworkUri, song.optString("title"), name + " · " + whenText, badge = {
        Box(Modifier.padding(8.dp)) {
            Avatar(handle, name, AccountApi.photoOf(friend), 34.dp,
                Modifier.border(2.dp, Color(0xFF0F0E17), CircleShape).clickable { state.section = 2; state.account.openProfile(handle) })
            if (live) Box(Modifier.offset(26.dp, 26.dp).size(11.dp).clip(CircleShape).background(Color(0xFF7FD4A0)).border(2.dp, Color(0xFF0F0E17), CircleShape))
        }
    }) { state.social.play(song) }
}

// ───── Recap ─────

class RecapData(
    val year: Boolean, val label: String, val minutes: Long, val plays: Int, val artists: Int,
    val topArtists: List<Pair<String, Int>>, val topSongs: List<Pair<PlayRecord, Int>>, val losslessShare: Int, val vibe: String,
    val cover: Uri?,
)

fun makeRecap(state: AppState, year: Boolean, language: String): RecapData {
    val today = LocalDate.now()
    val start = if (year) today.withDayOfYear(1) else today.withDayOfMonth(1)
    val from = start.atStartOfDay(ZoneId.systemDefault()).toInstant().toEpochMilli()
    val log = state.plays.all.filter { it.at >= from }
    val artists = log.filter { it.artist.isNotEmpty() }.groupBy { it.artist.lowercase() }.values
        .map { it.first().artist to it.size }.sortedByDescending { it.second }
    val songs = log.groupBy { it.path }.values.map { it.last() to it.size }.sortedByDescending { it.second }
    val hours = log.groupBy {
        when (Instant.ofEpochMilli(it.at).atZone(ZoneId.systemDefault()).hour) { in 5..11 -> "morning"; in 12..16 -> "afternoon"; in 17..21 -> "evening"; else -> "night" }
    }
    val vibe = hours.maxByOrNull { it.value.size }?.key ?: "evening"
    val top = artists.firstOrNull()?.first
    val cover = top?.let { name ->
        state.library.songs.firstOrNull { it.artist.equals(name, true) }?.artworkUri
            ?: log.lastOrNull { it.artist.equals(name, true) }?.let { state.songByPath(it.path)?.artworkUri }
    }
    val label = if (year) start.year.toString()
    else start.format(DateTimeFormatter.ofPattern("MMMM yyyy", Locale(language)))
    return RecapData(year, label, log.sumOf { it.seconds.toLong() } / 60, log.size, artists.size, artists.take(5), songs.take(5),
        if (log.isEmpty()) 0 else log.count { it.lossless } * 100 / log.size, vibe, cover)
}

@Composable
fun RecapScreen(state: AppState) {
    var year by rememberSaveable { mutableStateOf(false) }
    val language = LocalLang.current
    val version = state.plays.version
    val data = remember(year, version, language) { makeRecap(state, year, language) }
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    Column(Modifier.fillMaxSize()) {
        TopBar(tr("fyRecap"), state, back = true)
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(horizontal = 20.dp), horizontalAlignment = Alignment.CenterHorizontally) {
            ChoiceChips(listOf(tr("fyThisMonth"), tr("fyThisYear")), if (year) 1 else 0) { year = it == 1 }
            Spacer(Modifier.height(12.dp))
            if (data.plays == 0) {
                Hint(tr("fyRecapEmpty"))
                return@Column
            }
            RecapCard(data, Modifier.widthIn(max = 420.dp).fillMaxWidth())
            Spacer(Modifier.height(16.dp))
            Button(
                onClick = {
                    val texts = recapTexts(language, data)
                    scope.launch { sharePicture(context, "recap.png", withContext(Dispatchers.IO) { drawRecap(context, data, texts) }) }
                },
                colors = ButtonDefaults.buttonColors(containerColor = GxLime, contentColor = GxOnLime),
            ) {
                Icon(Icons.Filled.Share, contentDescription = null)
                Spacer(Modifier.width(8.dp))
                Text(tr("fySharePicture"), fontWeight = FontWeight.SemiBold)
            }
            Spacer(Modifier.height(24.dp).navigationBarsPadding())
        }
    }
}

@Composable
private fun RecapCard(data: RecapData, modifier: Modifier) {
    Column(
        modifier.clip(RoundedCornerShape(20.dp))
            .background(Brush.verticalGradient(listOf(Color(0xFF2A2440), Color(0xFF17151F))))
            .padding(24.dp),
    ) {
        Text("GRAXIFY RECAP", color = Color(0xFFAFA2EC), fontSize = 11.sp, fontWeight = FontWeight.Bold)
        Text(data.label, color = Color(0xFFF2F2F4), fontSize = 24.sp, fontWeight = FontWeight.Bold)
        Row(Modifier.padding(top = 18.dp), verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.size(88.dp).clip(CircleShape)) { Cover(data.cover, Modifier.fillMaxSize(), 0.dp) }
            Column(Modifier.padding(start = 16.dp)) {
                Text(tr("fyTopArtist"), color = Color(0xFFA29EB6), fontSize = 11.sp, fontWeight = FontWeight.Bold)
                Text(data.topArtists.firstOrNull()?.first ?: "", color = Color(0xFFF2F2F4), fontSize = 20.sp, fontWeight = FontWeight.Bold,
                    maxLines = 2, overflow = TextOverflow.Ellipsis)
            }
        }
        Row(Modifier.padding(top = 18.dp).fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
            Stat(String.format(Locale.getDefault(), "%,d", data.minutes), tr("fyMinutes"))
            Stat(data.plays.toString(), tr("fyPlays"))
            Stat(data.artists.toString(), tr("fyArtists"))
            Stat(data.losslessShare.toString() + "%", "lossless")
        }
        Text(tr("fyTopSongs"), color = Color(0xFFA29EB6), fontSize = 11.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(top = 18.dp, bottom = 4.dp))
        data.topSongs.forEachIndexed { i, (song, count) ->
            Row(Modifier.padding(vertical = 3.dp), verticalAlignment = Alignment.CenterVertically) {
                Text("${i + 1}", color = if (i == 0) Color(0xFFAFA2EC) else Color(0xFF85838E), fontSize = 14.sp, fontWeight = FontWeight.Bold, modifier = Modifier.width(22.dp))
                Column(Modifier.weight(1f)) {
                    Text(song.title, color = Color(0xFFEEEDF4), fontSize = 14.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    Text(song.artist, color = Color(0xFF8F8B9E), fontSize = 12.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
                Text(trf("soPlays", count), color = Color(0xFF8F8B9E), fontSize = 12.sp)
            }
        }
        Text(trf("fyVibe", tr("fyVibe_" + data.vibe)), color = Color(0xFFD4CCF5), fontSize = 13.sp, fontWeight = FontWeight.SemiBold,
            modifier = Modifier.padding(top = 16.dp))
    }
}

@Composable
private fun Stat(value: String, label: String) {
    Column {
        Text(value, color = Color(0xFFF2F2F4), fontSize = 18.sp, fontWeight = FontWeight.Bold)
        Text(label, color = Color(0xFFA29EB6), fontSize = 11.sp)
    }
}

@Composable
private fun RecapBanner(state: AppState, log: List<PlayRecord>) {
    val language = LocalLang.current
    val data = remember(log.size, language) { makeRecap(state, false, language) }
    if (data.plays == 0) return
    Row(
        Modifier.padding(start = 16.dp, end = 16.dp, top = 22.dp).fillMaxWidth().clip(RoundedCornerShape(14.dp))
            .background(Brush.horizontalGradient(listOf(Color(0xFF2A2440), Color(0xFF1C1A26))))
            .clickable { state.open(Screen.Recap) }.padding(16.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(Modifier.size(64.dp).clip(CircleShape)) { Cover(data.cover, Modifier.fillMaxSize(), 0.dp) }
        Column(Modifier.weight(1f).padding(start = 14.dp)) {
            Text(trf("fyRecapBanner", data.label), color = Color(0xFFF2F2F4), fontSize = 16.sp, fontWeight = FontWeight.Bold)
            Text(trf("fyRecapLine", data.minutes, data.topArtists.firstOrNull()?.first ?: ""), color = Color(0xFFA29EB6), fontSize = 12.5.sp,
                maxLines = 2, overflow = TextOverflow.Ellipsis)
        }
    }
}

// ───── Quality badge and sharing a song ─────

@Composable
fun QualityLine(state: AppState, song: Song?) {
    val context = LocalContext.current
    val quality by produceState<Quality?>(null, song?.path) {
        value = if (song == null) null else withContext(Dispatchers.IO) { Quality.probe(context, song) }
    }
    val q = quality ?: return
    Row(Modifier.padding(top = 8.dp), verticalAlignment = Alignment.CenterVertically) {
        if (q.hiRes || q.lossless) {
            Text(
                if (q.hiRes) "HI-RES" else "LOSSLESS",
                color = if (q.hiRes) GxOnLime else GxLimeText,
                fontSize = 10.sp,
                fontWeight = FontWeight.Bold,
                modifier = Modifier.clip(RoundedCornerShape(5.dp)).background(if (q.hiRes) GxLime else GxLimeDark).padding(horizontal = 7.dp, vertical = 3.dp),
            )
            Spacer(Modifier.width(8.dp))
        }
        Text(q.text, color = GxMuted, fontSize = 12.sp)
    }
}

fun shareSong(state: AppState, song: Song?, title: String, artist: String, cover: Uri?) {
    val context = state.context
    val quality = song?.let { Quality.known(it) }
    val line = state.t("fyListening")
    CoroutineScope(Dispatchers.Main).launch {
        val picture = withContext(Dispatchers.IO) { drawSong(context, title, artist, cover, quality, line) }
        sharePicture(context, "now-playing.png", picture)
    }
}

private fun loadBitmap(context: Context, uri: Uri?, size: Int): Bitmap? {
    if (uri == null) return null
    return try {
        val stream = if (uri.scheme == "http" || uri.scheme == "https") URL(uri.toString()).openStream() else context.contentResolver.openInputStream(uri)
        stream?.use { BitmapFactory.decodeStream(it) }?.let { Bitmap.createScaledBitmap(it, size, size, true) }
    } catch (e: Exception) { null }
}

private fun paint(color: Int, size: Float, bold: Boolean = false) = TextPaint(Paint.ANTI_ALIAS_FLAG).apply {
    this.color = color
    textSize = size
    typeface = Typeface.create(Typeface.DEFAULT, if (bold) Typeface.BOLD else Typeface.NORMAL)
}

private fun Canvas.text(text: String, x: Float, y: Float, paint: TextPaint, width: Float, center: Boolean = false) {
    val fitted = TextUtils.ellipsize(text, paint, width, TextUtils.TruncateAt.END).toString()
    val left = if (center) x - paint.measureText(fitted) / 2 else x
    drawText(fitted, left, y, paint)
}

private fun Canvas.picture(bitmap: Bitmap?, rect: RectF, radius: Float) {
    val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    if (bitmap == null) {
        paint.color = 0xFF2A2638.toInt()
        drawRoundRect(rect, radius, radius, paint)
        return
    }
    val scaled = Bitmap.createScaledBitmap(bitmap, rect.width().toInt(), rect.height().toInt(), true)
    paint.shader = BitmapShader(scaled, Shader.TileMode.CLAMP, Shader.TileMode.CLAMP).apply {
        setLocalMatrix(android.graphics.Matrix().apply { setTranslate(rect.left, rect.top) })
    }
    drawRoundRect(rect, radius, radius, paint)
}

private fun background(canvas: Canvas, w: Int, h: Int) {
    val paint = Paint()
    paint.shader = LinearGradient(0f, 0f, w * 0.4f, h.toFloat(), 0xFF2A2440.toInt(), 0xFF0F0E17.toInt(), Shader.TileMode.CLAMP)
    canvas.drawRect(0f, 0f, w.toFloat(), h.toFloat(), paint)
}

private fun drawSong(context: Context, title: String, artist: String, cover: Uri?, quality: Quality?, line: String): Bitmap {
    val size = 1080
    val bitmap = Bitmap.createBitmap(size, size, Bitmap.Config.ARGB_8888)
    val canvas = Canvas(bitmap)
    background(canvas, size, size)
    canvas.picture(loadBitmap(context, cover, 600), RectF(240f, 120f, 840f, 720f), 36f)
    canvas.text(title, 540f, 820f, paint(0xFFF2F2F4.toInt(), 58f, true), 940f, center = true)
    canvas.text(artist, 540f, 885f, paint(0xFFD4CCF5.toInt(), 40f), 940f, center = true)
    val bottom = listOfNotNull(line, quality?.let { (if (it.hiRes) "Hi-Res · " else if (it.lossless) "Lossless · " else "") + it.text }).joinToString("   ·   ")
    canvas.text(bottom, 540f, 1000f, paint(0xFFAFA2EC.toInt(), 30f, true), 980f, center = true)
    return bitmap
}

class RecapTexts(val minutes: String, val plays: String, val artists: String, val topArtist: String, val topSongs: String, val vibe: String)

private fun recapTexts(language: String, data: RecapData) = RecapTexts(
    Texts.get(language, "fyMinutes"), Texts.get(language, "fyPlays"), Texts.get(language, "fyArtists"), Texts.get(language, "fyTopArtist"),
    Texts.get(language, "fyTopSongs"), String.format(Texts.get(language, "fyVibe"), Texts.get(language, "fyVibe_" + data.vibe)),
)

private fun drawRecap(context: Context, data: RecapData, texts: RecapTexts): Bitmap {
    val w = 1080
    val h = 1920
    val bitmap = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888)
    val canvas = Canvas(bitmap)
    background(canvas, w, h)
    val left = 96f
    val width = w - 2 * left
    canvas.text("GRAXIFY RECAP", left, 190f, paint(0xFFAFA2EC.toInt(), 36f, true), width)
    canvas.text(data.label, left, 280f, paint(0xFFF2F2F4.toInt(), 84f, true), width)
    val avatar = loadBitmap(context, data.cover, 360)
    canvas.picture(avatar, RectF(left, 360f, left + 360f, 720f), 180f)
    canvas.text(texts.topArtist, left + 410f, 500f, paint(0xFFA29EB6.toInt(), 32f, true), width - 410f)
    canvas.text(data.topArtists.firstOrNull()?.first ?: "", left + 410f, 580f, paint(0xFFF2F2F4.toInt(), 62f, true), width - 410f)
    val stats = listOf(String.format(Locale.getDefault(), "%,d", data.minutes) to texts.minutes, data.plays.toString() to texts.plays,
        data.artists.toString() to texts.artists, "${data.losslessShare}%" to "lossless")
    stats.forEachIndexed { i, (value, label) ->
        val x = left + i * (width / 4)
        canvas.text(value, x, 880f, paint(0xFFF2F2F4.toInt(), 60f, true), width / 4 - 10)
        canvas.text(label, x, 930f, paint(0xFFA29EB6.toInt(), 30f), width / 4 - 10)
    }
    canvas.text(texts.topSongs, left, 1070f, paint(0xFFA29EB6.toInt(), 32f, true), width)
    data.topSongs.forEachIndexed { i, (song, _) ->
        val y = 1160f + i * 120f
        canvas.text("${i + 1}", left, y, paint(if (i == 0) 0xFFAFA2EC.toInt() else 0xFF85838E.toInt(), 48f, true), 60f)
        canvas.text(song.title, left + 80f, y, paint(0xFFEEEDF4.toInt(), 46f, true), width - 80f)
        canvas.text(song.artist, left + 80f, y + 48f, paint(0xFF8F8B9E.toInt(), 34f), width - 80f)
    }
    canvas.text(texts.vibe, left, 1800f, paint(0xFFD4CCF5.toInt(), 40f, true), width)
    return bitmap
}

/** Opens the share sheet with a picture (WhatsApp, Instagram, saving it, …). */
fun sharePicture(context: Context, name: String, bitmap: Bitmap) {
    try {
        val folder = File(context.cacheDir, "share").apply { mkdirs() }
        val file = File(folder, name)
        file.outputStream().use { bitmap.compress(Bitmap.CompressFormat.PNG, 100, it) }
        val uri = FileProvider.getUriForFile(context, context.packageName + ".share", file)
        val send = Intent(Intent.ACTION_SEND).setType("image/png").putExtra(Intent.EXTRA_STREAM, uri)
            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        context.startActivity(Intent.createChooser(send, null).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
    } catch (e: Exception) {
        android.widget.Toast.makeText(context, e.message ?: e.toString(), android.widget.Toast.LENGTH_SHORT).show()
    }
}

// ───── The bar at the bottom ─────

@Composable
fun BottomNav(state: AppState) {
    val top = state.stack.lastOrNull { it != Screen.Player }
    val selected = if (top == Screen.Search) 1 else when (state.section) { 0 -> 0; 2 -> 3; else -> 2 }
    val items = listOf(Icons.Filled.Home to tr("fyHome"), Icons.Filled.Search to tr("search"), Icons.Filled.LibraryMusic to tr("fyLibrary"),
        Icons.Filled.People to tr("accPage"))
    Row(Modifier.fillMaxWidth().background(GxBg).navigationBarsPadding().height(60.dp), verticalAlignment = Alignment.CenterVertically) {
        items.forEachIndexed { i, (icon, label) ->
            val on = i == selected
            Column(
                Modifier.weight(1f).fillMaxSize().clickable {
                    if (i == 1) {
                        state.open(Screen.Search)
                    } else {
                        state.section = when (i) { 0 -> 0; 3 -> 2; else -> 1 }
                        state.stack.retainAll { it == Screen.Home }
                        if (i == 3) state.account.closeView()
                    }
                },
                horizontalAlignment = Alignment.CenterHorizontally,
                verticalArrangement = Arrangement.Center,
            ) {
                Icon(icon, contentDescription = null, tint = if (on) GxText else GxMuted, modifier = Modifier.size(24.dp))
                Text(label, color = if (on) GxText else GxMuted, fontSize = 11.sp, fontWeight = if (on) FontWeight.SemiBold else FontWeight.Normal,
                    textAlign = TextAlign.Center, maxLines = 1)
            }
        }
    }
}

object ForYouTexts {
    val en = mapOf(
        "fyHome" to "Home", "fyLibrary" to "Library",
        "fyMorning" to "Good morning", "fyAfternoon" to "Good afternoon", "fyEvening" to "Good evening", "fyNight" to "Good night",
        "fyRecent" to "Recently played", "fyMixes" to "Made for you", "fyMixName" to "Daily Mix %d", "fyMixWith" to "%s and more",
        "fyTopArtists" to "Your top artists lately", "fyRediscover" to "Albums to rediscover",
        "fyWelcome" to "Welcome to Graxify", "fyWelcomeText" to "Play music from this phone, or start with YouTube Music. Home fills up as you listen.",
        "fyOpenOnline" to "Open YouTube Music",
        "fyRecap" to "Recap", "fyThisMonth" to "This month", "fyThisYear" to "This year",
        "fyRecapEmpty" to "Nothing here yet. Play some music, and your Recap fills up by itself.",
        "fyRecapBanner" to "Your %s so far", "fyRecapLine" to "%d min listened · top artist: %s",
        "fyTopArtist" to "TOP ARTIST", "fyTopSongs" to "TOP SONGS", "fyMinutes" to "minutes", "fyPlays" to "plays", "fyArtists" to "artists",
        "fyVibe" to "Your vibe: %s", "fyVibe_night" to "Night owl", "fyVibe_morning" to "Early riser",
        "fyVibe_afternoon" to "Afternoon groover", "fyVibe_evening" to "Evening unwinder",
        "fySharePicture" to "Share picture", "fyShare" to "Share", "fyListening" to "Listening on Graxify",
        "soFriends" to "Friends listening", "soNow" to "now", "soMinutes" to "%d min ago", "soHours" to "%d h ago",
        "soFinding" to "Finding \"%s\"…", "soNotFound" to "\"%s\" could not be found.",
        "soShareActivity" to "Show mutuals what I listen to",
        "soShareActivityInfo" to "Mutuals see the song you play now, and your top artists of the month on your profile.",
        "soTopMonth" to "TOP ARTISTS THIS MONTH", "soMonthMinutes" to "%s minutes listened this month", "soPlays" to "%d plays",
        "soMake" to "Make collaborative", "soInvite" to "Invite", "soInviteNone" to "Only mutuals can be invited: follow each other first.",
        "soInvited" to "@%s can now add songs to \"%s\"", "soMade" to "\"%s\" is now collaborative: invite your mutuals",
        "soWith" to "Made together · %s", "soBy" to "by @%s", "soLeave" to "Leave playlist", "soSignIn" to "Sign in to make playlists with friends.",
        "so-not-mutual" to "Only mutuals can be invited.", "so-not-owner" to "Only who made it can do that.",
        "so-no-collab" to "That playlist is gone.", "so-too-many" to "That is the most there can be.",
    )
    val id = mapOf(
        "fyHome" to "Beranda", "fyLibrary" to "Pustaka",
        "fyMorning" to "Selamat pagi", "fyAfternoon" to "Selamat siang", "fyEvening" to "Selamat sore", "fyNight" to "Selamat malam",
        "fyRecent" to "Baru diputar", "fyMixes" to "Dibuat untukmu", "fyMixName" to "Mix Harian %d", "fyMixWith" to "%s dan lainnya",
        "fyTopArtists" to "Artis teratasmu belakangan ini", "fyRediscover" to "Album untuk didengar lagi",
        "fyWelcome" to "Selamat datang di Graxify", "fyWelcomeText" to "Putar musik dari HP ini, atau mulai dari YouTube Music. Beranda terisi sendiri seiring kamu mendengarkan.",
        "fyOpenOnline" to "Buka YouTube Music",
        "fyRecap" to "Recap", "fyThisMonth" to "Bulan ini", "fyThisYear" to "Tahun ini",
        "fyRecapEmpty" to "Belum ada isinya. Putar musik, nanti Recap-mu terisi sendiri.",
        "fyRecapBanner" to "%s-mu sejauh ini", "fyRecapLine" to "%d menit didengar · artis teratas: %s",
        "fyTopArtist" to "ARTIS TERATAS", "fyTopSongs" to "LAGU TERATAS", "fyMinutes" to "menit", "fyPlays" to "putaran", "fyArtists" to "artis",
        "fyVibe" to "Vibe-mu: %s", "fyVibe_night" to "Burung hantu malam", "fyVibe_morning" to "Si pagi ceria",
        "fyVibe_afternoon" to "Penikmat siang", "fyVibe_evening" to "Teman senja",
        "fySharePicture" to "Bagikan gambar", "fyShare" to "Bagikan", "fyListening" to "Lagi dengerin di Graxify",
        "soFriends" to "Teman lagi dengerin", "soNow" to "sekarang", "soMinutes" to "%d mnt lalu", "soHours" to "%d jam lalu",
        "soFinding" to "Mencari \"%s\"…", "soNotFound" to "\"%s\" tidak ditemukan.",
        "soShareActivity" to "Tampilkan yang kudengar ke mutual",
        "soShareActivityInfo" to "Mutual bisa lihat lagu yang sedang kamu putar, dan artis teratasmu bulan ini di profilmu.",
        "soTopMonth" to "ARTIS TERATAS BULAN INI", "soMonthMinutes" to "%s menit didengar bulan ini", "soPlays" to "%d putaran",
        "soMake" to "Jadikan kolaborasi", "soInvite" to "Undang", "soInviteNone" to "Hanya mutual yang bisa diundang: saling ikuti dulu.",
        "soInvited" to "@%s sekarang bisa menambah lagu ke \"%s\"", "soMade" to "\"%s\" sekarang kolaborasi: undang mutualmu",
        "soWith" to "Dibuat bareng · %s", "soBy" to "oleh @%s", "soLeave" to "Keluar dari playlist", "soSignIn" to "Masuk dulu untuk bikin playlist bareng teman.",
        "so-not-mutual" to "Hanya mutual yang bisa diundang.", "so-not-owner" to "Hanya pembuatnya yang bisa.",
        "so-no-collab" to "Playlist itu sudah tidak ada.", "so-too-many" to "Sudah mencapai batas.",
    )
}
