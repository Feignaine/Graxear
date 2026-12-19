package io.github.feignaine.graxear

import android.net.Uri
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.Cloud
import androidx.compose.material.icons.filled.Download
import androidx.compose.material.icons.filled.DownloadDone
import androidx.compose.material.icons.filled.MoreVert
import androidx.compose.material.icons.filled.MusicNote
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Public
import androidx.compose.material.icons.filled.Shuffle
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.text.TextRange
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.TextFieldValue
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import coil.compose.AsyncImage
import kotlinx.coroutines.delay

@Composable
fun artistLabel(raw: String): String = when (raw) {
    "" -> tr("unknownArtist")
    VARIOUS -> tr("variousArtists")
    else -> raw
}

@Composable
fun albumLabel(raw: String): String = raw.ifEmpty { tr("unknownAlbum") }

fun formatTime(ms: Long): String {
    val total = (ms / 1000).coerceAtLeast(0)
    val h = total / 3600
    val m = (total % 3600) / 60
    val s = total % 60
    return if (h > 0) "%d:%02d:%02d".format(h, m, s) else "%d:%02d".format(m, s)
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun TopBar(title: String, state: AppState, back: Boolean, modifier: Modifier = Modifier, actions: @Composable RowScope.() -> Unit = {}) {
    TopAppBar(
        modifier = modifier,
        title = { Text(title, maxLines = 1, overflow = TextOverflow.Ellipsis, fontWeight = FontWeight.SemiBold) },
        navigationIcon = {
            if (back) {
                IconButton(onClick = { state.back() }) {
                    Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = tr("back"))
                }
            }
        },
        actions = actions,
        colors = TopAppBarDefaults.topAppBarColors(
            containerColor = GxBg,
            titleContentColor = GxText,
            navigationIconContentColor = GxText,
            actionIconContentColor = GxText,
        ),
    )
}

@Composable
fun Cover(uri: Uri?, modifier: Modifier, corner: Dp) {
    Box(
        modifier.clip(RoundedCornerShape(corner)).background(GxCard),
        contentAlignment = Alignment.Center,
    ) {
        Icon(Icons.Filled.MusicNote, contentDescription = null, tint = GxFaint, modifier = Modifier.fillMaxSize(0.4f))
        if (uri != null) {
            AsyncImage(model = uri, contentDescription = null, contentScale = ContentScale.Crop, modifier = Modifier.fillMaxSize())
        }
    }
}

@Composable
fun Centered(content: @Composable ColumnScope.() -> Unit) {
    Column(
        Modifier.fillMaxSize().padding(32.dp),
        verticalArrangement = Arrangement.Center,
        horizontalAlignment = Alignment.CenterHorizontally,
        content = content,
    )
}

@Composable
fun Hint(text: String) {
    Text(text, color = GxMuted, fontSize = 14.sp, textAlign = TextAlign.Center, modifier = Modifier.fillMaxWidth().padding(32.dp))
}

@Composable
fun SongRow(
    state: AppState,
    song: Song,
    onClick: () -> Unit,
    trackNumber: Boolean = false,
    extra: List<Pair<String, () -> Unit>> = emptyList(),
) {
    val playing = state.player.current?.mediaId == song.id.toString()
    Row(
        Modifier.fillMaxWidth().clickable(onClick = onClick).padding(start = 16.dp, top = 6.dp, bottom = 6.dp, end = 4.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        if (trackNumber) {
            Text(
                if (song.track > 0) song.track.toString() else "–",
                color = if (playing) GxLime else GxMuted,
                fontSize = 13.sp,
                textAlign = TextAlign.Center,
                modifier = Modifier.width(28.dp),
            )
        } else {
            Cover(song.artworkUri, Modifier.size(46.dp), 6.dp)
        }
        Column(Modifier.weight(1f).padding(start = 12.dp)) {
            Text(
                song.title,
                color = if (playing) GxLime else GxText,
                fontSize = 15.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
            Text(
                if (trackNumber || song.online) artistLabel(song.artist) else artistLabel(song.artist) + " · " + albumLabel(song.album),
                color = GxMuted,
                fontSize = 12.5.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
        if (song.online) {
            Icon(
                Icons.Filled.Public,
                contentDescription = if (song.audius) "Audius" else if (song.jamendo) "Jamendo" else "YouTube Music",
                tint = GxMuted,
                modifier = Modifier.padding(start = 8.dp).size(14.dp),
            )
        }
        val saving = state.saving[song.path]
        if (saving != null) {
            CircularProgressIndicator(
                progress = { saving },
                color = GxLime,
                strokeWidth = 2.dp,
                modifier = Modifier.padding(start = 8.dp).size(14.dp),
            )
        } else if (song.path in state.savedPaths) {
            Icon(
                Icons.Filled.DownloadDone,
                contentDescription = tr("downloaded"),
                tint = GxLime,
                modifier = Modifier.padding(start = 8.dp).size(14.dp),
            )
        }
        if (song.remote) {
            Icon(
                Icons.Filled.Cloud,
                contentDescription = tr("fromServer"),
                tint = GxMuted,
                modifier = Modifier.padding(start = 8.dp).size(14.dp),
            )
        }
        Text(formatTime(song.durationMs), color = GxMuted, fontSize = 12.sp, modifier = Modifier.padding(start = 6.dp))
        SongMenu(state, song, extra)
    }
}

@Composable
fun SongMenu(state: AppState, song: Song, extra: List<Pair<String, () -> Unit>> = emptyList()) {
    var open by remember { mutableStateOf(false) }
    Box {
        IconButton(onClick = { open = true }) {
            Icon(Icons.Filled.MoreVert, contentDescription = null, tint = GxMuted)
        }
        val favorite = state.store.isFavorite(song)
        val entries: List<Pair<String, () -> Unit>> = listOf(
            tr("playNext") to {
                state.player.playNext(listOf(song))
                if (!state.jam.active) state.toast(state.t("willPlayNext"))
            },
            tr("addToQueue") to {
                state.player.addToQueue(listOf(song))
                if (!state.jam.active) state.toast(state.t("addedToQueue"))
            },
            tr("addToPlaylist") to { state.playlistRequest = listOf(song) },
            tr(if (favorite) "removeFavorite" else "addFavorite") to {
                state.toggleFavorite(song)
                state.toast(state.t(if (favorite) "removedFromFavorites" else "addedToFavorites"))
            },
        ) + (if (song.online) listOf(
            tr("songRadio") to { state.startYouTubeRadio(song) },
        ) else listOf(
            tr("songRadio") to { state.startYouTubeRadio(song) },
            tr("goToAlbum") to { state.open(Screen.AlbumPage(song.albumId)) },
            tr("goToArtist") to {
                val album = state.library.albumOf(song)
                if (album != null) state.open(Screen.ArtistPage(album.artist))
            },
        )) + (if (!state.canSave(song)) emptyList() else listOf(
            when {
                song.path in state.saving -> tr("cancelDownload") to { state.unsave(listOf(song)) }
                song.path in state.savedPaths -> tr("removeDownload") to { state.unsave(listOf(song)) }
                else -> tr("download") to { state.save(listOf(song)) }
            },
        )) + extra
        DropdownMenu(expanded = open, onDismissRequest = { open = false }) {
            entries.forEach { (label, action) ->
                DropdownMenuItem(text = { Text(label) }, onClick = {
                    open = false
                    action()
                })
            }
        }
    }
}

/** Big cover, title, subtitle and Play / Shuffle buttons at the top of an album, artist or playlist. */
@Composable
fun CollectionHeader(
    cover: Uri?,
    title: String,
    subtitle: String?,
    detail: String,
    onSubtitle: (() -> Unit)?,
    onPlay: () -> Unit,
    onShuffle: () -> Unit,
    more: (@Composable () -> Unit)? = null,
) {
    Column(Modifier.fillMaxWidth().padding(horizontal = 20.dp, vertical = 8.dp), horizontalAlignment = Alignment.CenterHorizontally) {
        if (cover != null) {
            Cover(cover, Modifier.fillMaxWidth(0.62f).widthIn(max = 320.dp).aspectRatio(1f), 14.dp)
            Spacer(Modifier.height(16.dp))
        }
        Text(title, color = GxText, fontSize = 22.sp, fontWeight = FontWeight.Bold, textAlign = TextAlign.Center)
        if (subtitle != null) {
            Text(
                subtitle,
                color = GxLimeText,
                fontSize = 15.sp,
                textAlign = TextAlign.Center,
                modifier = Modifier.padding(top = 4.dp).then(if (onSubtitle != null) Modifier.clickable(onClick = onSubtitle) else Modifier),
            )
        }
        if (detail.isNotEmpty()) Text(detail, color = GxMuted, fontSize = 13.sp, modifier = Modifier.padding(top = 4.dp))
        Row(Modifier.padding(top = 16.dp, bottom = 8.dp), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            Button(onClick = onPlay, colors = ButtonDefaults.buttonColors(containerColor = GxLime, contentColor = GxOnLime)) {
                Icon(Icons.Filled.PlayArrow, contentDescription = null)
                Spacer(Modifier.width(6.dp))
                Text(tr("play"), fontWeight = FontWeight.SemiBold)
            }
            OutlinedButton(onClick = onShuffle) {
                Icon(Icons.Filled.Shuffle, contentDescription = null, tint = GxText)
                Spacer(Modifier.width(6.dp))
                Text(tr("shuffle"), color = GxText)
            }
            more?.invoke()
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun ChoiceChips(options: List<String>, selected: Int, onSelect: (Int) -> Unit) {
    FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.padding(top = 8.dp)) {
        options.forEachIndexed { i, label ->
            FilterChip(
                selected = i == selected,
                onClick = { onSelect(i) },
                label = { Text(label) },
                colors = FilterChipDefaults.filterChipColors(
                    selectedContainerColor = GxLimeDark,
                    selectedLabelColor = GxLimeText,
                    labelColor = GxText,
                ),
            )
        }
    }
}

@Composable
fun SectionHeading(text: String) {
    Text(text, color = GxMuted, fontSize = 11.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(start = 20.dp, top = 22.dp, bottom = 8.dp))
}

/** A settings card: title and explanation, an optional control on the right and optional content below. */
@Composable
fun SettingRow(
    title: String,
    hint: String? = null,
    onClick: (() -> Unit)? = null,
    trailing: (@Composable () -> Unit)? = null,
    below: (@Composable () -> Unit)? = null,
) {
    Row(
        Modifier
            .fillMaxWidth()
            .padding(horizontal = 16.dp, vertical = 4.dp)
            .clip(RoundedCornerShape(12.dp))
            .background(GxCard)
            .then(if (onClick != null) Modifier.clickable(onClick = onClick) else Modifier)
            .padding(horizontal = 16.dp, vertical = 12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Column(Modifier.weight(1f)) {
            Text(title, color = GxText, fontSize = 15.sp)
            if (hint != null) Text(hint, color = GxMuted, fontSize = 12.5.sp, modifier = Modifier.padding(top = 2.dp))
            below?.invoke()
        }
        if (trailing != null) {
            Spacer(Modifier.width(12.dp))
            trailing()
        }
    }
}

@Composable
fun TextInputDialog(
    title: String,
    initial: String,
    confirm: String,
    onDismiss: () -> Unit,
    label: String = tr("playlistName"),
    allowEmpty: Boolean = false,
    onConfirm: (String) -> Unit,
) {
    var text by remember { mutableStateOf(TextFieldValue(initial, TextRange(0, initial.length))) }
    val focus = remember { FocusRequester() }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(title) },
        text = {
            OutlinedTextField(
                value = text,
                onValueChange = { text = it },
                singleLine = true,
                label = { Text(label) },
                modifier = Modifier.fillMaxWidth().focusRequester(focus),
            )
        },
        confirmButton = {
            TextButton(enabled = allowEmpty || text.text.isNotBlank(), onClick = { onConfirm(text.text.trim()) }) { Text(confirm) }
        },
        dismissButton = { TextButton(onClick = onDismiss) { Text(tr("cancel")) } },
    )
    LaunchedEffect(Unit) {
        delay(150)
        try {
            focus.requestFocus()
        } catch (e: IllegalStateException) {
            // The dialog was closed before it could take focus.
        }
    }
}

/** Saves the songs of an album or playlist that can be saved (YouTube Music, music server); shows how far it got. */
@Composable
fun DownloadAllButton(state: AppState, songs: List<Song>) {
    val savable = songs.filter { state.canSave(it) }
    if (savable.isEmpty()) return
    val busy = savable.count { it.path in state.saving }
    val done = savable.count { it.path in state.savedPaths }
    when {
        busy > 0 -> IconButton(onClick = { state.unsave(savable.filter { it.path in state.saving }) }) {
            val parts = savable.sumOf { (if (it.path in state.savedPaths) 1f else state.saving[it.path] ?: 0f).toDouble() }
            CircularProgressIndicator(
                progress = { (parts / savable.size).toFloat() },
                color = GxLime,
                strokeWidth = 3.dp,
                modifier = Modifier.size(24.dp),
            )
        }
        done == savable.size -> IconButton(onClick = { state.unsave(savable) }) {
            Icon(Icons.Filled.DownloadDone, contentDescription = tr("removeDownload"), tint = GxLime)
        }
        else -> IconButton(onClick = { state.save(savable) }) {
            Icon(Icons.Filled.Download, contentDescription = tr("downloadAll"), tint = GxText)
        }
    }
}
