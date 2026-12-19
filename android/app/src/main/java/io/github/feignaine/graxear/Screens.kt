package io.github.feignaine.graxear

import android.Manifest
import android.app.Activity
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.provider.DocumentsContract
import android.provider.Settings
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.slideOutVertically
import androidx.compose.foundation.background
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
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyGridScope
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.KeyboardArrowRight
import androidx.compose.material.icons.automirrored.filled.QueueMusic
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.History
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Cloud
import androidx.compose.material.icons.filled.Radio
import androidx.compose.material.icons.filled.Star
import androidx.compose.material.icons.filled.StarBorder
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.DownloadDone
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material.icons.filled.Equalizer
import androidx.compose.material.icons.filled.Favorite
import androidx.compose.material.icons.filled.FavoriteBorder
import androidx.compose.material.icons.filled.KeyboardArrowDown
import androidx.compose.material.icons.filled.LibraryMusic
import androidx.compose.material.icons.filled.Link
import androidx.compose.material.icons.filled.Sync
import androidx.compose.material.icons.filled.UploadFile
import androidx.compose.material.icons.filled.Lyrics
import androidx.compose.material.icons.filled.MusicNote
import androidx.compose.material.icons.filled.Pause
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Repeat
import androidx.compose.material.icons.filled.RepeatOne
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material.icons.filled.Share
import androidx.compose.material.icons.filled.People
import androidx.compose.material.icons.filled.GroupAdd
import androidx.compose.material.icons.filled.PersonAdd
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material.icons.filled.Shuffle
import androidx.compose.material.icons.filled.SkipNext
import androidx.compose.material.icons.filled.SkipPrevious
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Tab
import androidx.compose.material3.ScrollableTabRow
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.snapshotFlow
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.platform.LocalSoftwareKeyboardController
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.ContextCompat
import androidx.lifecycle.compose.LifecycleResumeEffect
import androidx.media3.common.MediaItem
import androidx.media3.common.MediaMetadata
import androidx.media3.common.Player
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlin.math.roundToInt

const val ProjectUrl = "https://github.com/Feignaine/Graxify"

@Composable
fun GraxifyApp(state: AppState) {
    CompositionLocalProvider(LocalLang provides state.store.language) {
        val context = LocalContext.current
        val audioPermission =
            if (Build.VERSION.SDK_INT >= 33) Manifest.permission.READ_MEDIA_AUDIO else Manifest.permission.READ_EXTERNAL_STORAGE
        fun granted() = ContextCompat.checkSelfPermission(context, audioPermission) == PackageManager.PERMISSION_GRANTED
        var hasPermission by remember { mutableStateOf(granted()) }
        var asked by rememberSaveable { mutableStateOf(false) }
        val launcher = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) {
            hasPermission = granted()
            asked = true
        }
        val request = {
            launcher.launch(
                if (Build.VERSION.SDK_INT >= 33) arrayOf(audioPermission, Manifest.permission.POST_NOTIFICATIONS)
                else arrayOf(audioPermission)
            )
        }
        // Coming back from the system settings page picks up a permission granted there.
        LifecycleResumeEffect(Unit) {
            hasPermission = granted()
            // The server could not be reached earlier (no connection, for example): try again.
            if (state.serverError != null) state.refreshServer(quiet = true)
            onPauseOrDispose { }
        }
        val onlineOnly = state.store.onlineOnly
        LaunchedEffect(Unit) { if (!hasPermission && !asked && !onlineOnly) request() }
        LaunchedEffect(hasPermission, onlineOnly) {
            if ((hasPermission && !state.scannedLocal) || (onlineOnly && !state.loaded)) state.reload()
        }

        if (!hasPermission && !onlineOnly) {
            PermissionScreen(asked, onAllow = request, onOnline = { state.store.changeOnlineOnly(true) }, onSettings = {
                context.startActivity(
                    Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.fromParts("package", context.packageName, null))
                        .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
                )
            })
        } else {
            // The player slides over the page it was opened from.
            val playerOpen = state.stack.last() == Screen.Player
            val page = state.stack.last { it != Screen.Player }
            BackHandler(enabled = state.stack.size > 1) { state.back() }
            // Back on the home page only hides the app, like other music players, so the lists
            // keep where they were scrolled to when it comes back.
            BackHandler(enabled = state.stack.size == 1) { (context as? Activity)?.moveTaskToBack(true) }
            // Every page keeps its scroll position while another page is open on top of it.
            val pages = rememberSaveableStateHolder()
            val kept = remember { mutableSetOf<String>() }
            kept += page.toString()
            val stillOpen = state.stack.map { it.toString() }.toSet()
            LaunchedEffect(stillOpen) {
                // A page that was closed starts at the top again the next time it is opened.
                kept.filter { it !in stillOpen }.forEach { pages.removeState(it); kept -= it }
            }
            Box(Modifier.fillMaxSize()) {
                Scaffold(
                    // Hidden from screen readers while the player covers it.
                    modifier = if (playerOpen) Modifier.clearAndSetSemantics { } else Modifier,
                    containerColor = GxBg,
                    bottomBar = {
                        Column {
                            if (state.player.current != null) MiniPlayer(state, insets = false)
                            BottomNav(state)
                        }
                    },
                ) { padding ->
                    Box(Modifier.fillMaxSize().padding(padding)) {
                        pages.SaveableStateProvider(page.toString()) { when (page) {
                            Screen.Home, Screen.Player -> HomeScreen(state)
                            Screen.Search -> SearchScreen(state)
                            Screen.Queue -> QueueScreen(state)
                            Screen.Lyrics -> LyricsScreen(state)
                            Screen.Settings -> SettingsScreen(state)
                            Screen.Appearance -> AppearanceScreen(state)
                            Screen.Equalizer -> EqualizerScreen(state)
                            Screen.Favorites -> FavoritesScreen(state)
                            Screen.Downloads -> DownloadsScreen(state)
                            is Screen.AlbumPage -> AlbumScreen(state, page.albumId)
                            is Screen.ArtistPage -> ArtistScreen(state, page.name)
                            is Screen.PlaylistPage -> PlaylistScreen(state, page.id)
                            Screen.Recap -> RecapScreen(state)
                        } }
                    }
                }
                // Closing slides the player down; opening another page from it just fades over.
                val closing = state.stack.none { it == Screen.Player }
                AnimatedVisibility(
                    visible = playerOpen,
                    enter = slideInVertically { it },
                    exit = if (closing) slideOutVertically { it } else fadeOut(),
                ) { PlayerScreen(state) }
            }
            PlaylistDialogs(state)
        }
    }
}

@Composable
fun PermissionScreen(asked: Boolean, onAllow: () -> Unit, onOnline: () -> Unit, onSettings: () -> Unit) {
    Box(Modifier.fillMaxSize().background(GxBg)) {
        Centered {
            Icon(Icons.Filled.LibraryMusic, contentDescription = null, tint = GxLime, modifier = Modifier.size(72.dp))
            Spacer(Modifier.height(20.dp))
            Text("Graxify", color = GxText, fontSize = 26.sp, fontWeight = FontWeight.Bold)
            Spacer(Modifier.height(16.dp))
            Text(tr("permissionTitle"), color = GxText, fontSize = 18.sp, fontWeight = FontWeight.SemiBold, textAlign = TextAlign.Center)
            Text(tr("permissionMessage"), color = GxMuted, fontSize = 14.sp, textAlign = TextAlign.Center, modifier = Modifier.padding(top = 8.dp))
            Spacer(Modifier.height(24.dp))
            Button(onClick = onAllow, colors = ButtonDefaults.buttonColors(containerColor = GxLime, contentColor = GxOnLime)) {
                Text(tr("permissionButton"), fontWeight = FontWeight.SemiBold)
            }
            if (asked) TextButton(onClick = onSettings) { Text(tr("permissionSettings"), color = GxLimeText) }
            TextButton(onClick = onOnline) { Text(tr("onlineOnly"), color = GxMuted) }
        }
    }
}

// ───── Home: albums, artists, songs, playlists ─────

@Composable
fun HomeScreen(state: AppState) {
    val scope = rememberCoroutineScope()
    val tabStates = rememberSaveableStateHolder()
    if (state.homeTab == 7) {
        state.homeTab = 0
        state.section = 2
    }
    if (state.section == 0) return tabStates.SaveableStateProvider("forYou") { ForYouScreen(state) }
    if (state.section == 2) return Column(Modifier.fillMaxSize()) {
        TopBar(tr("accPage"), state, back = false) {
            IconButton(onClick = { state.open(Screen.Settings) }) { Icon(Icons.Filled.Settings, contentDescription = tr("settings")) }
        }
        tabStates.SaveableStateProvider("friends") { FriendsTab(state) }
    }
    Column(Modifier.fillMaxSize()) {
        TopBar(tr("fyLibrary"), state, back = false) {
            IconButton(onClick = { state.open(Screen.Search) }) { Icon(Icons.Filled.Search, contentDescription = tr("search")) }
            IconButton(onClick = { state.open(Screen.Settings) }) { Icon(Icons.Filled.Settings, contentDescription = tr("settings")) }
        }
        val tabs = listOf(tr("tabAlbums"), tr("tabArtists"), tr("tabSongs"), tr("tabPlaylists"), tr("tabOnline"), tr("tabRadio"), tr("tabJam"))
        ScrollableTabRow(selectedTabIndex = state.homeTab, containerColor = GxBg, contentColor = GxLime, edgePadding = 8.dp) {
            tabs.forEachIndexed { i, label ->
                Tab(
                    selected = state.homeTab == i,
                    onClick = { state.homeTab = i },
                    text = { Text(label, maxLines = 1, overflow = TextOverflow.Ellipsis) },
                    selectedContentColor = GxLime,
                    unselectedContentColor = GxMuted,
                )
            }
        }
        val library = state.library
        val collectionTab = state.homeTab < 3
        // Each tab keeps its own scroll position when switching tabs.
        tabStates.SaveableStateProvider("tab" + state.homeTab) { when {
            state.homeTab == 4 -> YouTubeTab(state)
            state.homeTab == 5 -> RadioTab(state)
            state.homeTab == 6 -> JamTab(state)
            library.songs.isEmpty() && collectionTab && (state.loading || !state.loaded || state.serverBusy) -> Centered {
                CircularProgressIndicator(color = GxLime)
                Text(tr("loading"), color = GxMuted, modifier = Modifier.padding(top = 16.dp))
            }
            library.songs.isEmpty() && collectionTab -> Centered {
                Icon(Icons.Filled.MusicNote, contentDescription = null, tint = GxMuted, modifier = Modifier.size(56.dp))
                Text(tr("emptyTitle"), color = GxText, fontSize = 18.sp, fontWeight = FontWeight.SemiBold, modifier = Modifier.padding(top = 12.dp))
                Text(
                    tr(if (state.scannedLocal) "emptyMessage" else "emptyOnline"),
                    color = GxMuted,
                    textAlign = TextAlign.Center,
                    modifier = Modifier.padding(top = 6.dp),
                )
                Row(Modifier.padding(top = 20.dp), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    if (state.scannedLocal) {
                        Button(
                            onClick = { scope.launch { state.reload() } },
                            colors = ButtonDefaults.buttonColors(containerColor = GxLime, contentColor = GxOnLime),
                        ) { Text(tr("rescan")) }
                    }
                    OutlinedButton(onClick = { state.open(Screen.Settings) }) { Text(tr("connectServer"), color = GxText) }
                }
                Row {
                    TextButton(onClick = { state.homeTab = 4 }) { Text(tr("tryOnline"), color = GxLimeText) }
                    TextButton(onClick = { state.homeTab = 5 }) { Text(tr("tryRadio"), color = GxLimeText) }
                }
            }
            else -> when (state.homeTab) {
                0 -> AlbumGrid(state, library.albums)
                1 -> ArtistList(state)
                2 -> SongList(state, library.songsByTitle)
                else -> PlaylistList(state)
            }
        } }
    }
}

@Composable
fun AlbumGrid(state: AppState, albums: List<Album>, header: (LazyGridScope.() -> Unit)? = null) {
    LazyVerticalGrid(
        columns = GridCells.Adaptive(150.dp),
        modifier = Modifier.fillMaxSize(),
        contentPadding = PaddingValues(14.dp),
        horizontalArrangement = Arrangement.spacedBy(14.dp),
        verticalArrangement = Arrangement.spacedBy(18.dp),
    ) {
        header?.invoke(this)
        items(albums, key = { it.id }) { album ->
            Column(Modifier.clip(RoundedCornerShape(10.dp)).clickable { state.open(Screen.AlbumPage(album.id)) }) {
                Cover(album.artworkUri, Modifier.fillMaxWidth().aspectRatio(1f), 10.dp)
                Text(
                    albumLabel(album.title),
                    color = GxText,
                    fontSize = 14.sp,
                    fontWeight = FontWeight.SemiBold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.padding(top = 8.dp),
                )
                Text(artistLabel(album.artist), color = GxMuted, fontSize = 12.5.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
        }
    }
}

@Composable
fun ArtistList(state: AppState) {
    LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(vertical = 6.dp)) {
        items(state.library.artists, key = { it.name }) { artist ->
            Row(
                Modifier.fillMaxWidth().clickable { state.open(Screen.ArtistPage(artist.name)) }.padding(horizontal = 16.dp, vertical = 8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Cover(artist.albums.firstOrNull()?.artworkUri, Modifier.size(52.dp), 26.dp)
                Column(Modifier.weight(1f).padding(start = 14.dp)) {
                    Text(artistLabel(artist.name), color = GxText, fontSize = 15.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    Text(
                        trf("albumCount", artist.albums.size) + " · " + trf("songCount", artist.songCount),
                        color = GxMuted,
                        fontSize = 12.5.sp,
                    )
                }
            }
        }
    }
}

@Composable
fun SongList(state: AppState, songs: List<Song>) {
    LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(vertical = 4.dp)) {
        itemsIndexed(songs, key = { _, song -> song.id }) { index, song ->
            SongRow(state, song, onClick = { state.player.play(songs, index) })
        }
    }
}

@Composable
fun PlaylistList(state: AppState) {
    val library = state.library
    LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(vertical = 6.dp)) {
        item {
            PlaylistRow(Icons.Filled.Add, tr("newPlaylist"), null) { state.newPlaylistRequest = emptyList() }
        }
        val status = state.importStatus
        if (status != null) {
            item { PlaylistRow(Icons.Filled.Sync, tr("importRunning"), status) {} }
        } else {
            item { PlaylistRow(Icons.Filled.Link, tr("importLink"), tr("importLinkHint")) { state.importLinkRequest = true } }
            item {
                val picker = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri -> if (uri != null) state.importFile(uri) }
                PlaylistRow(Icons.Filled.UploadFile, tr("importFile"), tr("importFileHint")) {
                    picker.launch(arrayOf("text/*", "application/csv", "application/vnd.ms-excel", "application/octet-stream"))
                }
            }
            item {
                val picker = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { uris -> state.importHistory(uris) }
                PlaylistRow(Icons.Filled.History, tr("importHistory"), tr("importHistoryHint")) {
                    picker.launch(arrayOf("application/json", "text/*", "application/zip", "application/csv", "application/octet-stream"))
                }
            }
        }
        item {
            val count = state.store.favorites.count { state.songByPath(it) != null }
            PlaylistRow(Icons.Filled.Favorite, tr("favorites"), trf("songCount", count)) { state.open(Screen.Favorites) }
        }
        item {
            val count = state.savedPaths.count { state.songByPath(it) != null }
            val busy = state.saving.size
            PlaylistRow(Icons.Filled.DownloadDone, tr("downloads"), trf("songCount", count) + if (busy > 0) " · " + tr("downloading") else "") {
                state.open(Screen.Downloads)
            }
        }
        items(state.store.playlists, key = { it.id }) { playlist ->
            val count = playlist.paths.count { state.songByPath(it) != null }
            PlaylistRow(if (playlist.collab) Icons.Filled.People else Icons.AutoMirrored.Filled.QueueMusic, playlist.name, trf("songCount", count)) {
                state.open(Screen.PlaylistPage(playlist.id))
            }
        }
        if (state.store.playlists.isEmpty()) item { Hint(tr("noPlaylists")) }
    }
}

@Composable
private fun PlaylistRow(icon: androidx.compose.ui.graphics.vector.ImageVector, title: String, detail: String?, onClick: () -> Unit) {
    Row(
        Modifier.fillMaxWidth().clickable(onClick = onClick).padding(horizontal = 16.dp, vertical = 8.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(Modifier.size(52.dp).clip(RoundedCornerShape(8.dp)).background(GxCard), contentAlignment = Alignment.Center) {
            Icon(icon, contentDescription = null, tint = GxLime)
        }
        Column(Modifier.weight(1f).padding(start = 14.dp)) {
            Text(title, color = GxText, fontSize = 15.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
            if (detail != null) Text(detail, color = GxMuted, fontSize = 12.5.sp)
        }
    }
}

// ───── Album, artist, playlist, favorites ─────

@Composable
fun AlbumScreen(state: AppState, albumId: Long) {
    val album = state.library.albumById[albumId]
    Column(Modifier.fillMaxSize()) {
        TopBar(album?.let { albumLabel(it.title) } ?: "", state, back = true)
        if (album == null) {
            Hint(tr("noResults"))
        } else {
            val details = listOfNotNull(
                album.year.takeIf { it > 0 }?.toString(),
                trf("songCount", album.songs.size),
                formatTime(album.durationMs),
            ).joinToString(" · ")
            LazyColumn(Modifier.fillMaxSize()) {
                item {
                    CollectionHeader(
                        cover = album.artworkUri,
                        title = albumLabel(album.title),
                        subtitle = artistLabel(album.artist),
                        detail = details,
                        onSubtitle = { state.open(Screen.ArtistPage(album.artist)) },
                        onPlay = { state.player.play(album.songs) },
                        onShuffle = { state.player.play(album.songs, shuffled = true) },
                        more = { DownloadAllButton(state, album.songs) },
                    )
                }
                itemsIndexed(album.songs, key = { _, song -> song.id }) { index, song ->
                    SongRow(state, song, onClick = { state.player.play(album.songs, index) }, trackNumber = true)
                }
            }
        }
    }
}

@Composable
fun ArtistScreen(state: AppState, name: String) {
    val artist = state.library.artist(name)
    Column(Modifier.fillMaxSize()) {
        TopBar(artistLabel(name), state, back = true)
        if (artist == null) {
            Hint(tr("noResults"))
        } else {
            AlbumGrid(state, artist.albums) {
                item(span = { GridItemSpan(maxLineSpan) }) {
                    CollectionHeader(
                        cover = null,
                        title = artistLabel(artist.name),
                        subtitle = null,
                        detail = trf("albumCount", artist.albums.size) + " · " + trf("songCount", artist.songCount),
                        onSubtitle = null,
                        onPlay = { state.player.play(artist.songs) },
                        onShuffle = { state.player.play(artist.songs, shuffled = true) },
                    )
                }
            }
        }
    }
}

@Composable
fun PlaylistScreen(state: AppState, id: String) {
    val playlist = state.store.playlist(id)
    var renaming by remember { mutableStateOf(false) }
    var deleting by remember { mutableStateOf(false) }
    var inviting by remember { mutableStateOf(false) }
    val social = state.social
    Column(Modifier.fillMaxSize()) {
        TopBar(playlist?.name ?: "", state, back = true) {
            if (playlist != null) {
                if (playlist.collab) Box {
                    IconButton(onClick = {
                        if (!state.account.friendsLoaded) state.account.loadFriends()
                        inviting = true
                    }) { Icon(Icons.Filled.PersonAdd, contentDescription = tr("soInvite")) }
                    DropdownMenu(expanded = inviting, onDismissRequest = { inviting = false }) {
                        val members = social.views[playlist.id]?.optJSONArray("members")
                        val inside = (0 until (members?.length() ?: 0)).map { members!!.optJSONObject(it)?.optString("handle") }.toSet()
                        val mutuals = state.account.following.filter { it.mutual && it.handle !in inside }
                        if (mutuals.isEmpty()) DropdownMenuItem(text = { Text(tr("soInviteNone"), color = GxMuted) }, onClick = { inviting = false })
                        mutuals.forEach { person ->
                            DropdownMenuItem(text = { Text(person.name + "  @" + person.handle) }, onClick = {
                                inviting = false
                                social.invite(playlist, person.handle)
                            })
                        }
                    }
                } else if (state.account.signedIn) {
                    IconButton(onClick = { social.makeCollaborative(playlist) { id -> state.back(); state.open(Screen.PlaylistPage(id)) } }) {
                        Icon(Icons.Filled.GroupAdd, contentDescription = tr("soMake"))
                    }
                }
                if (social.owns(playlist)) IconButton(onClick = { renaming = true }) { Icon(Icons.Filled.Edit, contentDescription = tr("rename")) }
                IconButton(onClick = { deleting = true }) { Icon(Icons.Filled.Delete, contentDescription = tr(if (social.owns(playlist)) "delete" else "soLeave")) }
            }
        }
        if (playlist == null) {
            Hint(tr("noResults"))
            return@Column
        }
        social.views[playlist.id]?.let { view ->
            val members = view.optJSONArray("members")
            val names = (0 until (members?.length() ?: 0)).mapNotNull { members!!.optJSONObject(it) }.map {
                if (it.optString("handle") == state.account.handle) tr("prYou") else it.optString("name").ifEmpty { "@" + it.optString("handle") }
            }
            Text(trf("soWith", names.joinToString(", ")) + "  ·  " + trf("soBy", view.optString("owner")), color = GxMuted, fontSize = 12.5.sp,
                maxLines = 2, overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(horizontal = 16.dp))
        }
        val songs = playlist.paths.mapNotNull { state.songByPath(it) }
        SongCollection(
            state,
            songs,
            title = playlist.name,
            empty = tr("emptyPlaylist"),
            extra = { song -> listOf(tr("removeFromPlaylist") to { state.store.removeFromPlaylist(playlist.id, song.path) }) },
        )
        if (renaming) {
            TextInputDialog(tr("rename"), playlist.name, tr("save"), onDismiss = { renaming = false }) { name ->
                state.store.renamePlaylist(playlist.id, name)
                if (playlist.collab) social.rename(playlist, name)
                renaming = false
            }
        }
        if (deleting) {
            AlertDialog(
                onDismissRequest = { deleting = false },
                title = { Text(tr("deletePlaylistTitle")) },
                text = { Text(trf("deletePlaylistMessage", playlist.name)) },
                confirmButton = {
                    TextButton(onClick = {
                        deleting = false
                        state.back()
                        if (playlist.collab) social.remove(playlist) else state.store.deletePlaylist(playlist.id)
                    }) { Text(tr(if (social.owns(playlist)) "delete" else "soLeave"), color = GxDanger) }
                },
                dismissButton = { TextButton(onClick = { deleting = false }) { Text(tr("cancel")) } },
            )
        }
    }
}

@Composable
fun DownloadsScreen(state: AppState) {
    var removing by remember { mutableStateOf(false) }
    var bytes by remember { mutableLongStateOf(0L) }
    val songs = state.savedSongs()
    LaunchedEffect(state.savedPaths) { bytes = state.savedBytes() }
    Column(Modifier.fillMaxSize()) {
        TopBar(tr("downloads"), state, back = true) {
            if (state.savedPaths.isNotEmpty() || state.saving.isNotEmpty()) {
                IconButton(onClick = { removing = true }) { Icon(Icons.Filled.Delete, contentDescription = tr("removeAllDownloads")) }
            }
        }
        SongCollection(state, songs, title = tr("downloads"), empty = tr("noDownloads"), extra = { emptyList() }, top = {
            val size = android.text.format.Formatter.formatShortFileSize(LocalContext.current, bytes)
            Text(
                tr("downloadsHint") + if (songs.isNotEmpty()) " ($size)" else "",
                color = GxMuted,
                fontSize = 13.sp,
                textAlign = TextAlign.Center,
                modifier = Modifier.fillMaxWidth().padding(horizontal = 24.dp, vertical = 4.dp),
            )
        })
    }
    if (removing) {
        val size = android.text.format.Formatter.formatShortFileSize(LocalContext.current, bytes)
        AlertDialog(
            onDismissRequest = { removing = false },
            title = { Text(tr("removeAllDownloads")) },
            text = { Text(trf("removeAllDownloadsMessage", state.savedPaths.size, size)) },
            confirmButton = {
                TextButton(onClick = {
                    removing = false
                    state.unsaveAll()
                    state.toast(state.t("downloadsRemoved"))
                }) { Text(tr("delete"), color = GxDanger) }
            },
            dismissButton = { TextButton(onClick = { removing = false }) { Text(tr("cancel")) } },
        )
    }
}

@Composable
fun FavoritesScreen(state: AppState) {
    Column(Modifier.fillMaxSize()) {
        TopBar(tr("favorites"), state, back = true)
        val songs = state.favoriteSongs()
        SongCollection(state, songs, title = tr("favorites"), empty = tr("noFavorites"), extra = { emptyList() })
    }
}

@Composable
private fun SongCollection(
    state: AppState,
    songs: List<Song>,
    title: String,
    empty: String,
    extra: @Composable (Song) -> List<Pair<String, () -> Unit>>,
    top: (@Composable () -> Unit)? = null,
) {
    LazyColumn(Modifier.fillMaxSize()) {
        item {
            CollectionHeader(
                cover = songs.firstOrNull()?.artworkUri,
                title = title,
                subtitle = null,
                detail = trf("songCount", songs.size) + " · " + formatTime(songs.sumOf { it.durationMs }),
                onSubtitle = null,
                onPlay = { state.player.play(songs) },
                onShuffle = { state.player.play(songs, shuffled = true) },
                more = { DownloadAllButton(state, songs) },
            )
        }
        if (top != null) item { top() }
        if (songs.isEmpty()) item { Hint(empty) }
        itemsIndexed(songs, key = { index, song -> "$index:${song.id}" }) { index, song ->
            SongRow(state, song, onClick = { state.player.play(songs, index) }, extra = extra(song))
        }
    }
}

@Composable
fun PlaylistDialogs(state: AppState) {
    val pending = state.playlistRequest
    if (pending != null) {
        AlertDialog(
            onDismissRequest = { state.playlistRequest = null },
            title = { Text(tr("addToPlaylist")) },
            text = {
                LazyColumn(Modifier.heightIn(max = 360.dp)) {
                    item {
                        Row(
                            Modifier.fillMaxWidth().clickable {
                                state.playlistRequest = null
                                state.newPlaylistRequest = pending
                            }.padding(vertical = 12.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Icon(Icons.Filled.Add, contentDescription = null, tint = GxLime)
                            Text(tr("newPlaylist"), color = GxLimeText, modifier = Modifier.padding(start = 12.dp))
                        }
                    }
                    items(state.store.playlists, key = { it.id }) { playlist ->
                        Text(
                            playlist.name,
                            color = GxText,
                            fontSize = 16.sp,
                            modifier = Modifier.fillMaxWidth().clickable {
                                state.keep(pending)
                                state.store.addToPlaylist(playlist.id, pending.map { it.path })
                                state.playlistRequest = null
                                state.toast(String.format(state.t("addedToPlaylist"), playlist.name))
                            }.padding(vertical = 12.dp),
                        )
                    }
                }
            },
            confirmButton = {},
            dismissButton = { TextButton(onClick = { state.playlistRequest = null }) { Text(tr("cancel")) } },
        )
    }
    if (state.importLinkRequest) {
        TextInputDialog(tr("importLinkTitle"), "", tr("importConfirm"), onDismiss = { state.importLinkRequest = false },
            label = tr("importLinkLabel")) { link ->
            state.importLinkRequest = false
            state.importLink(link)
        }
    }
    val forNew = state.newPlaylistRequest
    if (forNew != null) {
        TextInputDialog(tr("newPlaylist"), tr("newPlaylist"), tr("create"), onDismiss = { state.newPlaylistRequest = null }) { name ->
            state.keep(forNew)
            state.store.createPlaylist(name, forNew.map { it.path })
            state.newPlaylistRequest = null
            if (forNew.isNotEmpty()) state.toast(String.format(state.t("addedToPlaylist"), name))
        }
    }
}

// ───── Search ─────

@Composable
fun SearchScreen(state: AppState) {
    var query by rememberSaveable { mutableStateOf("") }
    val focus = remember { FocusRequester() }
    val library = state.library
    Column(Modifier.fillMaxSize()) {
        TopBar(tr("search"), state, back = true)
        OutlinedTextField(
            value = query,
            onValueChange = { query = it },
            singleLine = true,
            placeholder = { Text(tr("searchHint")) },
            leadingIcon = { Icon(Icons.Filled.Search, contentDescription = null) },
            trailingIcon = {
                if (query.isNotEmpty()) IconButton(onClick = { query = "" }) { Icon(Icons.Filled.Close, contentDescription = null) }
            },
            modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp).focusRequester(focus),
        )
        LaunchedEffect(Unit) {
            delay(100)
            try {
                focus.requestFocus()
            } catch (e: IllegalStateException) {
            }
        }
        val q = query.trim()
        if (q.isEmpty()) return@Column
        val albums = remember(q, library) { library.albums.filter { it.title.contains(q, true) || it.artist.contains(q, true) }.take(20) }
        val artists = remember(q, library) { library.artists.filter { it.name.contains(q, true) }.take(10) }
        val songs = remember(q, library) {
            library.songsByTitle.filter { it.title.contains(q, true) || it.artist.contains(q, true) || it.album.contains(q, true) }.take(200)
        }
        if (albums.isEmpty() && artists.isEmpty() && songs.isEmpty()) {
            Hint(tr("noResults"))
            return@Column
        }
        LazyColumn(Modifier.fillMaxSize().padding(top = 8.dp)) {
            if (artists.isNotEmpty()) item { SectionHeading(tr("tabArtists").uppercase()) }
            items(artists, key = { "artist:" + it.name }) { artist ->
                Row(
                    Modifier.fillMaxWidth().clickable { state.open(Screen.ArtistPage(artist.name)) }.padding(horizontal = 16.dp, vertical = 6.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Cover(artist.albums.firstOrNull()?.artworkUri, Modifier.size(46.dp), 23.dp)
                    Text(artistLabel(artist.name), color = GxText, fontSize = 15.sp, modifier = Modifier.padding(start = 12.dp))
                }
            }
            if (albums.isNotEmpty()) item { SectionHeading(tr("tabAlbums").uppercase()) }
            items(albums, key = { "album:" + it.id }) { album ->
                Row(
                    Modifier.fillMaxWidth().clickable { state.open(Screen.AlbumPage(album.id)) }.padding(horizontal = 16.dp, vertical = 6.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Cover(album.artworkUri, Modifier.size(46.dp), 6.dp)
                    Column(Modifier.padding(start = 12.dp)) {
                        Text(albumLabel(album.title), color = GxText, fontSize = 15.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        Text(artistLabel(album.artist), color = GxMuted, fontSize = 12.5.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    }
                }
            }
            if (songs.isNotEmpty()) item { SectionHeading(tr("tabSongs").uppercase()) }
            itemsIndexed(songs, key = { _, song -> "song:" + song.id }) { index, song ->
                SongRow(state, song, onClick = { state.player.play(songs, index) })
            }
        }
    }
}

// ───── Player ─────

@Composable
fun MiniPlayer(state: AppState, insets: Boolean = true) {
    val player = state.player
    val item = player.current ?: return
    var progress by remember { mutableFloatStateOf(0f) }
    LaunchedEffect(item) {
        while (true) {
            val duration = player.duration
            progress = if (duration > 0) (player.position.toFloat() / duration).coerceIn(0f, 1f) else 0f
            delay(500)
        }
    }
    // From the lyrics or the queue, the player is the page below: go back to it instead of opening it again.
    val openPlayer = { if (state.stack.getOrNull(state.stack.size - 2) == Screen.Player) state.back() else state.open(Screen.Player) }
    val store = state.store
    val look = if (store.miniFloating) {
        Modifier.background(GxBg).then(if (insets) Modifier.navigationBarsPadding() else Modifier).padding(start = 10.dp, end = 10.dp, bottom = 8.dp)
            .clip(RoundedCornerShape(16.dp)).background(if (store.miniTinted) GxLimeDark else GxCard)
    } else {
        Modifier.background(if (store.miniTinted) GxLimeDark else GxPanel).then(if (insets) Modifier.navigationBarsPadding() else Modifier)
    }
    Column(Modifier.fillMaxWidth().then(look).onSwipe(up = { openPlayer() })) {
        if (!store.miniFloating) MiniBar(store.barStyle, progress, player.isPlaying)
        Row(
            Modifier.fillMaxWidth().clickable { openPlayer() }.padding(start = 12.dp, end = 4.dp, top = 8.dp, bottom = 8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            val meta = player.metadata
            Cover(meta.artworkUri ?: item.mediaMetadata.artworkUri, Modifier.size(46.dp), 6.dp)
            Column(Modifier.weight(1f).padding(start = 12.dp)) {
                Text(titleOf(meta, item), color = GxText, fontSize = 14.5.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text(
                    meta.artist?.toString() ?: item.mediaMetadata.artist?.toString() ?: tr("unknownArtist"),
                    color = GxMuted,
                    fontSize = 12.5.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
            IconButton(onClick = { player.togglePlay() }) {
                Icon(if (player.isPlaying) Icons.Filled.Pause else Icons.Filled.PlayArrow, contentDescription = tr("play"), tint = GxText)
            }
            if (!player.isRadio) IconButton(onClick = { player.next() }) {
                Icon(Icons.Filled.SkipNext, contentDescription = tr("next"), tint = GxText)
            }
        }
        // On a floating card the bar sits inside, clear of the round corners.
        if (store.miniFloating) {
            MiniBar(store.barStyle, progress, player.isPlaying, Modifier.padding(start = 14.dp, end = 14.dp, bottom = 8.dp), GxFaint)
        }
    }
}

@Composable
fun PlayerScreen(state: AppState) {
    val player = state.player
    val item = player.current
    val song = state.songOf(item)
    var position by remember { mutableLongStateOf(0L) }
    var duration by remember { mutableLongStateOf(0L) }
    var dragging by remember { mutableStateOf<Float?>(null) }
    LaunchedEffect(Unit) {
        while (true) {
            position = player.position
            duration = player.duration
            delay(250)
        }
    }
    Column(
        Modifier.fillMaxSize()
            .swipeToClose(onDown = { if (state.stack.last() == Screen.Player) state.back() }, onUp = { state.open(Screen.Lyrics) })
            .background(GxBg).verticalScroll(rememberScrollState()).padding(horizontal = 24.dp).navigationBarsPadding(),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Row(Modifier.fillMaxWidth().padding(top = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            IconButton(onClick = { state.back() }) { Icon(Icons.Filled.KeyboardArrowDown, contentDescription = tr("back"), tint = GxText) }
            Column(Modifier.weight(1f), horizontalAlignment = Alignment.CenterHorizontally) {
                Text(tr("nowPlaying"), color = GxMuted, fontSize = 13.sp, textAlign = TextAlign.Center)
                if (state.jam.active) {
                    Text(
                        "◎ " + tr("jamIn") + " · " + (state.jam.code ?: ""),
                        color = GxLimeText,
                        fontSize = 12.sp,
                        fontWeight = FontWeight.SemiBold,
                        modifier = Modifier.padding(top = 2.dp).clickable {
                            state.homeTab = 6
                            state.section = 1
                            state.stack.retainAll { it == Screen.Home }
                        },
                    )
                }
            }
            SleepTimerButton(state)
            IconButton(onClick = { state.open(Screen.Queue) }) {
                Icon(Icons.AutoMirrored.Filled.QueueMusic, contentDescription = tr("queue"), tint = GxText)
            }
        }
        Spacer(Modifier.height(16.dp))
        val meta = player.metadata
        Cover(meta.artworkUri ?: item?.mediaMetadata?.artworkUri, Modifier.fillMaxWidth().widthIn(max = 420.dp).aspectRatio(1f), 16.dp)
        Spacer(Modifier.height(24.dp))
        Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text(
                    if (item == null) tr("nothingPlaying") else titleOf(meta, item),
                    color = GxText,
                    fontSize = 21.sp,
                    fontWeight = FontWeight.Bold,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                )
                val album = song?.let { state.library.albumOf(it) }
                Text(
                    song?.let { artistLabel(it.artist) } ?: meta.artist?.toString() ?: item?.mediaMetadata?.artist?.toString() ?: "",
                    color = GxLimeText,
                    fontSize = 15.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.padding(top = 4.dp).clickable(enabled = album != null) {
                        if (album != null) state.open(Screen.ArtistPage(album.artist))
                    },
                )
                if (song?.remote == true || player.isRadio) {
                    Text(
                        if (player.isRadio) "📻 " + tr("radio") else "☁ " + (state.store.server?.host ?: ""),
                        color = GxMuted,
                        fontSize = 12.sp,
                        modifier = Modifier.padding(top = 2.dp),
                    )
                }
                if (song?.online == true) {
                    Row(Modifier.padding(top = 2.dp), verticalAlignment = Alignment.CenterVertically) {
                        Text(if (song.audius) "▶ Audius" else if (song.jamendo) "▶ Jamendo" else "▶ YouTube Music", color = GxMuted, fontSize = 12.sp)
                        Text(
                            "  ·  " + tr("songRadio"),
                            color = GxLimeText,
                            fontSize = 12.sp,
                            modifier = Modifier.clickable { state.startYouTubeRadio(song) },
                        )
                    }
                }
                QualityLine(state, song)
                if (song != null && !song.online) {
                    Text(
                        albumLabel(song.album),
                        color = GxMuted,
                        fontSize = 13.sp,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                        modifier = Modifier.padding(top = 2.dp).clickable { state.open(Screen.AlbumPage(song.albumId)) },
                    )
                    song.fileName?.let { name ->
                        Text(
                            name,
                            color = GxMuted,
                            fontSize = 12.sp,
                            maxLines = 2,
                            overflow = TextOverflow.Ellipsis,
                            modifier = Modifier.padding(top = 2.dp),
                        )
                    }
                }
            }
            if (item != null) IconButton(onClick = {
                shareSong(state, song, titleOf(meta, item), song?.artist ?: meta.artist?.toString() ?: "", meta.artworkUri ?: item.mediaMetadata.artworkUri)
            }) { Icon(Icons.Filled.Share, contentDescription = tr("fyShare"), tint = GxText) }
            if (song != null) {
                val favorite = state.store.isFavorite(song)
                IconButton(onClick = { state.toggleFavorite(song) }) {
                    Icon(
                        if (favorite) Icons.Filled.Favorite else Icons.Filled.FavoriteBorder,
                        contentDescription = tr(if (favorite) "removeFavorite" else "addFavorite"),
                        tint = if (favorite) GxLime else GxText,
                    )
                }
            }
        }
        Spacer(Modifier.height(12.dp))
        val fraction = if (duration > 0) (position.toFloat() / duration).coerceIn(0f, 1f) else 0f
        if (player.isRadio) {
            Row(Modifier.fillMaxWidth().padding(vertical = 14.dp), horizontalArrangement = Arrangement.Center) {
                Text(
                    "● " + tr("live"),
                    color = GxOnLime,
                    fontSize = 12.sp,
                    fontWeight = FontWeight.Bold,
                    modifier = Modifier.clip(RoundedCornerShape(6.dp)).background(GxLime).padding(horizontal = 10.dp, vertical = 4.dp),
                )
            }
        } else SeekBar(
            state.store.barStyle,
            fraction,
            player.isPlaying,
            onDrag = { dragging = it },
            onSeek = {
                player.seekTo((it * duration).toLong())
                position = (it * duration).toLong()
            },
        )
        if (!player.isRadio) Row(Modifier.fillMaxWidth()) {
            Text(formatTime(((dragging ?: fraction) * duration).toLong()), color = GxMuted, fontSize = 12.sp)
            Spacer(Modifier.weight(1f))
            Text(formatTime(duration), color = GxMuted, fontSize = 12.sp)
        }
        Spacer(Modifier.height(12.dp))
        // A radio station is one endless stream: only play/pause makes sense.
        val radio = player.isRadio
        val inJam = state.jam.active
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceEvenly, verticalAlignment = Alignment.CenterVertically) {
            if (!radio && !inJam) IconButton(onClick = { player.toggleShuffle() }) {
                Icon(Icons.Filled.Shuffle, contentDescription = tr("shuffle"), tint = if (player.shuffle) GxLime else GxMuted)
            }
            if (!radio) IconButton(onClick = { player.previous() }, modifier = Modifier.size(56.dp)) {
                Icon(Icons.Filled.SkipPrevious, contentDescription = tr("previous"), tint = GxText, modifier = Modifier.size(36.dp))
            }
            Box(
                Modifier.size(72.dp).clip(CircleShape).background(GxLime).clickable { player.togglePlay() },
                contentAlignment = Alignment.Center,
            ) {
                Icon(
                    if (player.isPlaying) Icons.Filled.Pause else Icons.Filled.PlayArrow,
                    contentDescription = tr("play"),
                    tint = GxOnLime,
                    modifier = Modifier.size(40.dp),
                )
            }
            if (!radio) IconButton(onClick = { player.next() }, modifier = Modifier.size(56.dp)) {
                Icon(Icons.Filled.SkipNext, contentDescription = tr("next"), tint = GxText, modifier = Modifier.size(36.dp))
            }
            if (!radio && !inJam) IconButton(onClick = { player.cycleRepeat() }) {
                Icon(
                    if (player.repeatMode == Player.REPEAT_MODE_ONE) Icons.Filled.RepeatOne else Icons.Filled.Repeat,
                    contentDescription = null,
                    tint = if (player.repeatMode == Player.REPEAT_MODE_OFF) GxMuted else GxLime,
                )
            }
        }
        Spacer(Modifier.height(12.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            TextButton(onClick = { state.open(Screen.Lyrics) }) {
                Icon(Icons.Filled.Lyrics, contentDescription = null, tint = GxMuted)
                Spacer(Modifier.width(8.dp))
                Text(tr("lyrics"), color = GxMuted)
            }
            TextButton(onClick = { state.open(Screen.Equalizer) }) {
                Icon(Icons.Filled.Equalizer, contentDescription = null, tint = if (state.store.eqEnabled) GxLime else GxMuted)
                Spacer(Modifier.width(8.dp))
                Text(tr("equalizer"), color = if (state.store.eqEnabled) GxLimeText else GxMuted)
            }
        }
        OutputLabel(state)
        Spacer(Modifier.height(16.dp))
    }
}

@Composable
fun QueueScreen(state: AppState) {
    val player = state.player
    val list = rememberLazyListState(initialFirstVisibleItemIndex = (player.queueIndex - 1).coerceAtLeast(0))
    Column(Modifier.fillMaxSize().swipeToClose(onDown = { state.back() })) {
        TopBar(tr("queue"), state, back = true, modifier = Modifier.onSwipe(down = { state.back() }))
        if (state.jam.active) {
            LazyColumn(Modifier.fillMaxSize()) { jamQueue(state) }
            return@Column
        }
        if (player.queue.isEmpty()) {
            Hint(tr("nothingPlaying"))
            return@Column
        }
        LazyColumn(Modifier.fillMaxSize(), state = list) {
            itemsIndexed(player.queue) { index, item ->
                val current = index == player.queueIndex
                Row(
                    Modifier.fillMaxWidth()
                        .background(if (current) GxLimeDark else GxBg)
                        .clickable { player.skipTo(index) }
                        .padding(start = 16.dp, top = 6.dp, bottom = 6.dp, end = 4.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Cover(item.mediaMetadata.artworkUri, Modifier.size(44.dp), 6.dp)
                    Column(Modifier.weight(1f).padding(start = 12.dp)) {
                        Text(
                            item.mediaMetadata.title?.toString() ?: "",
                            color = if (current) GxLime else GxText,
                            fontSize = 15.sp,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                        Text(item.mediaMetadata.artist?.toString() ?: tr("unknownArtist"), color = GxMuted, fontSize = 12.5.sp, maxLines = 1)
                    }
                    if (!current) {
                        IconButton(onClick = { player.removeAt(index) }) { Icon(Icons.Filled.Close, contentDescription = null, tint = GxMuted) }
                    }
                }
            }
        }
    }
}

// ───── Settings and equalizer ─────

@Composable
fun SettingsScreen(state: AppState) {
    val store = state.store
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    Column(Modifier.fillMaxSize()) {
        TopBar(tr("settings"), state, back = true)
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(bottom = 24.dp)) {
            SectionHeading(tr("general"))
            SettingRow(tr("language"), below = {
                ChoiceChips(listOf("English", "Bahasa Indonesia"), if (store.language == "id") 1 else 0) {
                    store.changeLanguage(if (it == 1) "id" else "en")
                }
            })

            SettingRow(tr("appearance"), tr("appearanceHint"), onClick = { state.open(Screen.Appearance) }, trailing = {
                Icon(Icons.AutoMirrored.Filled.KeyboardArrowRight, contentDescription = null, tint = GxMuted)
            })

            SectionHeading(tr("playback"))
            SettingRow(tr("equalizer"), tr("equalizerHint"), onClick = { state.open(Screen.Equalizer) }, trailing = {
                Icon(Icons.AutoMirrored.Filled.KeyboardArrowRight, contentDescription = null, tint = GxMuted)
            })
            SettingRow(tr("skipSilence"), tr("skipSilenceHint"), trailing = {
                Switch(
                    checked = store.skipSilence,
                    onCheckedChange = { store.changeSkipSilence(it) },
                    colors = SwitchDefaults.colors(checkedTrackColor = GxLime, checkedThumbColor = GxOnLime),
                )
            })

            SettingRow(tr("autoplay"), tr("autoplayHint"), onClick = { store.changeAutoplay(!store.autoplay) }, trailing = {
                Switch(
                    checked = store.autoplay,
                    onCheckedChange = { store.changeAutoplay(it) },
                    colors = SwitchDefaults.colors(checkedTrackColor = GxLime, checkedThumbColor = GxOnLime),
                )
            })

            SettingRow(tr("playInCalls"), tr("playInCallsHint"), onClick = { store.changePlayInCalls(!store.playInCalls) }, trailing = {
                Switch(
                    checked = store.playInCalls,
                    onCheckedChange = { store.changePlayInCalls(it) },
                    colors = SwitchDefaults.colors(checkedTrackColor = GxLime, checkedThumbColor = GxOnLime),
                )
            })

            SectionHeading(tr("lyricsHeading"))
            SettingRow(tr("lyricsOnline"), tr("lyricsOnlineHint"), onClick = { store.changeLyricsOnline(!store.lyricsOnline) }, trailing = {
                Switch(
                    checked = store.lyricsOnline,
                    onCheckedChange = { store.changeLyricsOnline(it) },
                    colors = SwitchDefaults.colors(checkedTrackColor = GxLime, checkedThumbColor = GxOnLime),
                )
            })
            val folderPicker = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocumentTree()) { uri ->
                if (uri != null) state.chooseLyricsFolder(uri)
            }
            // "…/tree/primary%3AMusic" is shown as "Music".
            val folder = store.lyricsFolder.takeIf { it.isNotEmpty() }?.let { Uri.parse(it).lastPathSegment?.substringAfter(':')?.ifEmpty { "/" } }
            SettingRow(tr("lyricsFolder"), (folder?.let { "$it\n" } ?: "") + tr("lyricsFolderHint"), trailing = {
                OutlinedButton(onClick = { folderPicker.launch(
                    DocumentsContract.buildDocumentUri("com.android.externalstorage.documents", "primary:Music")
                ) }) { Text(tr("chooseFolder"), color = GxText) }
            })

            OnlineSettings(state)

            SectionHeading(tr("library"))
            if (!state.scannedLocal) {
                SettingRow(tr("usePhoneMusic"), tr("usePhoneMusicHint"), onClick = { store.changeOnlineOnly(false) }, trailing = {
                    Icon(Icons.AutoMirrored.Filled.KeyboardArrowRight, contentDescription = null, tint = GxMuted)
                })
            }
            SettingRow(trf("librarySummary", state.library.songs.count { !it.remote }), tr("rescanHint"), trailing = {
                if (state.loading) {
                    CircularProgressIndicator(color = GxLime, modifier = Modifier.size(24.dp), strokeWidth = 2.dp)
                } else {
                    OutlinedButton(onClick = { scope.launch { state.reload() } }) { Text(tr("rescan"), color = GxText) }
                }
            })
            val durations = listOf(0, 30, 60)
            SettingRow(tr("hideShort"), tr("hideShortHint"), below = {
                ChoiceChips(listOf(tr("off"), "30 s", "60 s"), durations.indexOf(store.minDurationSec).coerceAtLeast(0)) {
                    store.setMinDuration(durations[it])
                    state.rebuild()
                }
            })

            SectionHeading(tr("about"))
            SettingRow("Graxify " + BuildConfig.VERSION_NAME, tr("aboutHint"), trailing = {
                OutlinedButton(onClick = {
                    context.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(ProjectUrl)).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
                }) { Text("GitHub", color = GxText) }
            })
            SettingRow(tr("discordNote"))
        }
    }
}

@Composable
fun EqualizerScreen(state: AppState) {
    val store = state.store
    val info = store.eqInfo
    Column(Modifier.fillMaxSize()) {
        TopBar(tr("equalizer"), state, back = true) {
            if (info != null) TextButton(onClick = { store.resetEq(info.bandsHz.size) }) { Text(tr("eqReset"), color = GxText) }
        }
        if (info == null) {
            Hint(tr("eqUnavailable"))
            return@Column
        }
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(bottom = 24.dp)) {
            SettingRow(tr("eqEnable"), trailing = {
                Switch(
                    checked = store.eqEnabled,
                    onCheckedChange = { store.changeEqEnabled(it) },
                    colors = SwitchDefaults.colors(checkedTrackColor = GxLime, checkedThumbColor = GxOnLime),
                )
            })
            if (info.presets.isNotEmpty()) {
                SectionHeading(tr("eqPresets"))
                LazyRow(contentPadding = PaddingValues(horizontal = 16.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    item {
                        PresetChip(tr("eqCustom"), store.eqPreset < 0) { store.resetEq(info.bandsHz.size) }
                    }
                    itemsIndexed(info.presets) { index, name ->
                        PresetChip(name, store.eqPreset == index) { store.chooseEqPreset(index) }
                    }
                }
            }
            SectionHeading(tr("eqBands"))
            info.bandsHz.forEachIndexed { band, hz ->
                val level = store.eqLevels.getOrElse(band) { 0 }
                Row(Modifier.fillMaxWidth().padding(horizontal = 20.dp), verticalAlignment = Alignment.CenterVertically) {
                    Text(bandLabel(hz), color = GxMuted, fontSize = 12.sp, modifier = Modifier.width(64.dp))
                    Slider(
                        value = level.toFloat().coerceIn(info.min.toFloat(), info.max.toFloat()),
                        onValueChange = { store.setEqLevel(band, ((it / 50f).roundToInt() * 50), info.bandsHz.size) },
                        valueRange = info.min.toFloat()..info.max.toFloat(),
                        enabled = store.eqEnabled,
                        colors = SliderDefaults.colors(thumbColor = GxLime, activeTrackColor = GxLime, inactiveTrackColor = GxCard),
                        modifier = Modifier.weight(1f),
                    )
                    Text(
                        "%+.1f dB".format(level / 100f),
                        color = if (level == 0) GxMuted else GxLimeText,
                        fontSize = 12.sp,
                        textAlign = TextAlign.End,
                        modifier = Modifier.width(64.dp),
                    )
                }
            }
        }
    }
}

@Composable
private fun PresetChip(label: String, selected: Boolean, onClick: () -> Unit) {
    FilterChip(
        selected = selected,
        onClick = onClick,
        label = { Text(label) },
        colors = FilterChipDefaults.filterChipColors(selectedContainerColor = GxLimeDark, selectedLabelColor = GxLimeText, labelColor = GxText),
    )
}

private fun bandLabel(hz: Int): String = when {
    hz >= 1000 && hz % 1000 == 0 -> "${hz / 1000} kHz"
    hz >= 1000 -> "%.1f kHz".format(hz / 1000f)
    else -> "$hz Hz"
}


/** The title to show: a radio station's current song, or the station when it sends none. */
fun titleOf(meta: MediaMetadata, item: MediaItem): String =
    (meta.title ?: item.mediaMetadata.title ?: meta.displayTitle ?: item.mediaMetadata.displayTitle ?: meta.station ?: "").toString()

// ───── Online: music server and internet radio ─────

@Composable
fun OnlineSettings(state: AppState) {
    val store = state.store
    var dialog by remember { mutableStateOf(false) }
    SectionHeading(tr("online"))
    val server = store.server
    if (server == null) {
        SettingRow(tr("musicServer"), tr("musicServerHint"), trailing = {
            Button(onClick = { dialog = true }, colors = ButtonDefaults.buttonColors(containerColor = GxLime, contentColor = GxOnLime)) {
                Text(tr("connect"))
            }
        })
    } else {
        val status = when {
            state.serverBusy -> tr("serverLoading")
            state.serverError != null -> tr("serverOffline") + ": " + state.serverError
            else -> trf("serverSongs", state.serverSongCount)
        }
        SettingRow(server.user + " @ " + server.host, status, trailing = {
            if (state.serverBusy) CircularProgressIndicator(color = GxLime, modifier = Modifier.size(24.dp), strokeWidth = 2.dp)
        }, below = {
            Row(Modifier.padding(top = 8.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedButton(onClick = { state.refreshServer(quiet = false) }, enabled = !state.serverBusy) { Text(tr("refresh"), color = GxText) }
                OutlinedButton(onClick = { state.disconnectServer() }) { Text(tr("disconnect"), color = GxText) }
            }
        })
        val rates = listOf(0, 320, 192, 128)
        SettingRow(tr("mobileQuality"), tr("mobileQualityHint"), below = {
            ChoiceChips(listOf(tr("original"), "320", "192", "128"), rates.indexOf(store.mobileBitRate).coerceAtLeast(0)) {
                store.changeMobileBitRate(rates[it])
            }
        })
    }
    SettingRow(tr("radio"), tr("radioHint"), onClick = { state.homeTab = 5; state.section = 1; state.back() }, trailing = {
        Icon(Icons.AutoMirrored.Filled.KeyboardArrowRight, contentDescription = null, tint = GxMuted)
    })
    if (dialog) ServerDialog(state, onDismiss = { dialog = false })
}

@Composable
private fun ServerDialog(state: AppState, onDismiss: () -> Unit) {
    val scope = rememberCoroutineScope()
    var address by remember { mutableStateOf(state.store.server?.url ?: "") }
    var user by remember { mutableStateOf(state.store.server?.user ?: "") }
    var password by remember { mutableStateOf("") }
    var error by remember { mutableStateOf<String?>(null) }
    var busy by remember { mutableStateOf(false) }
    AlertDialog(
        onDismissRequest = { if (!busy) onDismiss() },
        title = { Text(tr("musicServer")) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(tr("serverDialogHint"), fontSize = 13.sp)
                OutlinedTextField(
                    value = address,
                    onValueChange = { address = it },
                    singleLine = true,
                    label = { Text(tr("serverAddress")) },
                    placeholder = { Text("http://192.168.1.10:4533") },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri, imeAction = ImeAction.Next),
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = user,
                    onValueChange = { user = it },
                    singleLine = true,
                    label = { Text(tr("username")) },
                    keyboardOptions = KeyboardOptions(imeAction = ImeAction.Next),
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = password,
                    onValueChange = { password = it },
                    singleLine = true,
                    label = { Text(tr("password")) },
                    visualTransformation = PasswordVisualTransformation(),
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password, imeAction = ImeAction.Done),
                    modifier = Modifier.fillMaxWidth(),
                )
                if (busy) LinearProgressIndicator(color = GxLime, trackColor = GxCard, modifier = Modifier.fillMaxWidth())
                error?.let { Text(it, color = GxDanger, fontSize = 13.sp) }
            }
        },
        confirmButton = {
            TextButton(
                enabled = !busy && address.isNotBlank() && user.isNotBlank() && password.isNotEmpty(),
                onClick = {
                    busy = true
                    error = null
                    scope.launch {
                        val problem = state.connectServer(address, user, password)
                        busy = false
                        if (problem == null) onDismiss() else error = problem
                    }
                },
            ) { Text(tr("connect")) }
        },
        dismissButton = { TextButton(enabled = !busy, onClick = onDismiss) { Text(tr("cancel")) } },
    )
}

@Composable
fun RadioTab(state: AppState) {
    val store = state.store
    val keyboard = LocalSoftwareKeyboardController.current
    LaunchedEffect(state.radioMode) { state.loadStations() }
    // Searching waits until typing pauses.
    LaunchedEffect(state.radioQuery) {
        delay(450)
        state.loadStations()
    }
    LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(bottom = 8.dp)) {
        item {
            OutlinedTextField(
                value = state.radioQuery,
                onValueChange = { state.radioQuery = it },
                singleLine = true,
                placeholder = { Text(tr("radioSearch")) },
                keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
                keyboardActions = KeyboardActions(onSearch = { keyboard?.hide() }),
                leadingIcon = { Icon(Icons.Filled.Search, contentDescription = null) },
                trailingIcon = {
                    if (state.radioQuery.isNotEmpty()) {
                        IconButton(onClick = { state.radioQuery = "" }) { Icon(Icons.Filled.Close, contentDescription = null) }
                    }
                },
                modifier = Modifier.fillMaxWidth().padding(start = 16.dp, end = 16.dp, top = 12.dp),
            )
            Row(Modifier.padding(horizontal = 16.dp)) {
                // Indonesia always; the phone's own country too when it is somewhere else.
                val modes = if (state.countryCode == "ID") listOf(0, 1, 2) else listOf(0, 3, 1, 2)
                val names = modes.map { mode ->
                    when (mode) {
                        0 -> "Indonesia"
                        1 -> tr("radioTop")
                        2 -> tr("radioSaved")
                        else -> java.util.Locale("", state.countryCode)
                            .getDisplayCountry(java.util.Locale(if (store.language == "id") "in" else "en")).ifEmpty { state.countryCode }
                    }
                }
                ChoiceChips(names, modes.indexOf(state.radioMode)) { state.radioMode = modes[it] }
            }
        }
        when {
            state.radioLoading -> item {
                Box(Modifier.fillMaxWidth().padding(32.dp), contentAlignment = Alignment.Center) { CircularProgressIndicator(color = GxLime) }
            }
            state.radioError != null -> item {
                Column(Modifier.fillMaxWidth(), horizontalAlignment = Alignment.CenterHorizontally) {
                    Hint(tr("radioError") + "\n" + state.radioError)
                    OutlinedButton(onClick = { state.loadStations() }) { Text(tr("retry"), color = GxText) }
                }
            }
            state.stations.isEmpty() -> item { Hint(tr(if (state.radioMode == 2) "radioNoSaved" else "noResults")) }
            else -> items(state.stations, key = { it.id }) { station ->
                val playing = state.player.current?.mediaId == RadioPrefix + station.id
                val saved = store.isSaved(station)
                Row(
                    Modifier.fillMaxWidth().clickable { state.playStation(station) }.padding(start = 16.dp, top = 6.dp, bottom = 6.dp, end = 4.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Box(Modifier.size(46.dp).clip(RoundedCornerShape(8.dp)).background(GxCard), contentAlignment = Alignment.Center) {
                        Icon(Icons.Filled.Radio, contentDescription = null, tint = GxFaint)
                        if (station.favicon.startsWith("http")) {
                            coil.compose.AsyncImage(
                                model = station.favicon,
                                contentDescription = null,
                                modifier = Modifier.fillMaxSize(),
                            )
                        }
                    }
                    Column(Modifier.weight(1f).padding(start = 12.dp)) {
                        Text(station.name, color = if (playing) GxLime else GxText, fontSize = 15.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        Text(station.detail, color = GxMuted, fontSize = 12.5.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    }
                    IconButton(onClick = {
                        store.toggleStation(station)
                        state.toast(state.t(if (saved) "stationRemoved" else "stationSaved"))
                        if (state.radioMode == 2) state.loadStations()
                    }) {
                        Icon(
                            if (saved) Icons.Filled.Star else Icons.Filled.StarBorder,
                            contentDescription = tr(if (saved) "unsaveStation" else "saveStation"),
                            tint = if (saved) GxLime else GxMuted,
                        )
                    }
                }
            }
        }
        item { Hint(tr("radioCredit")) }
    }
}

// ───── Online: YouTube Music ─────

@Composable
fun YouTubeTab(state: AppState) {
    val keyboard = LocalSoftwareKeyboardController.current
    // Searching waits until typing pauses.
    LaunchedEffect(state.ytQuery) {
        if (state.ytQuery.isNotBlank()) delay(600)
        state.searchYouTube()
    }
    val list = rememberLazyListState()
    // More results when the end of the list comes into view.
    LaunchedEffect(list) {
        snapshotFlow { list.layoutInfo.let { (it.visibleItemsInfo.lastOrNull()?.index ?: 0) >= it.totalItemsCount - 4 } }
            .collect { nearEnd -> if (nearEnd && state.ytSongs.isNotEmpty()) state.moreYouTube() }
    }
    LazyColumn(Modifier.fillMaxSize(), state = list, contentPadding = PaddingValues(bottom = 8.dp)) {
        item {
            OutlinedTextField(
                value = state.ytQuery,
                onValueChange = { state.ytQuery = it },
                singleLine = true,
                placeholder = { Text(tr("ytSearch")) },
                keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
                keyboardActions = KeyboardActions(onSearch = {
                    keyboard?.hide()
                    state.searchYouTube()
                }),
                leadingIcon = { Icon(Icons.Filled.Search, contentDescription = null) },
                trailingIcon = {
                    if (state.ytQuery.isNotEmpty()) {
                        IconButton(onClick = { state.ytQuery = "" }) { Icon(Icons.Filled.Close, contentDescription = tr("clearSearch")) }
                    }
                },
                modifier = Modifier.fillMaxWidth().padding(start = 16.dp, end = 16.dp, top = 12.dp, bottom = 4.dp),
            )
        }
        item {
            // Where to search: YouTube Music, or Audius (free, full songs uploaded by the artists themselves).
            Row(Modifier.padding(horizontal = 16.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                listOf("youtube" to "YouTube Music", "audius" to "Audius", "jamendo" to "Jamendo").forEach { (key, name) ->
                    FilterChip(
                        selected = state.onlineSource == key,
                        onClick = { state.changeOnlineSource(key) },
                        label = { Text(name) },
                        colors = FilterChipDefaults.filterChipColors(selectedContainerColor = GxLimeDark, selectedLabelColor = GxLimeText, labelColor = GxText),
                    )
                }
            }
        }
        when {
            state.ytQuery.isBlank() -> {
                val recent = state.recentYouTube
                if (recent.isEmpty()) {
                    item { Hint(tr("ytIntro")) }
                } else {
                    item { SectionHeading(tr("ytRecent")) }
                    itemsIndexed(recent, key = { _, song -> "recent:" + song.path }) { index, song ->
                        SongRow(state, song, onClick = { state.playYouTube(recent, index) })
                    }
                }
            }
            state.ytLoading -> item {
                Box(Modifier.fillMaxWidth().padding(32.dp), contentAlignment = Alignment.Center) { CircularProgressIndicator(color = GxLime) }
            }
            state.ytError != null -> item {
                Column(Modifier.fillMaxWidth(), horizontalAlignment = Alignment.CenterHorizontally) {
                    Hint(tr("ytError") + "\n" + state.ytError)
                    OutlinedButton(onClick = { state.searchYouTube(force = true) }) { Text(tr("retry"), color = GxText) }
                }
            }
            state.ytSongs.isEmpty() -> item { Hint(tr("noResults")) }
            else -> {
                val songs = state.ytSongs
                itemsIndexed(songs, key = { _, song -> "result:" + song.path }) { index, song ->
                    SongRow(state, song, onClick = { state.playYouTube(songs, index) })
                }
                if (state.ytMoreLoading) item {
                    Box(Modifier.fillMaxWidth().padding(16.dp), contentAlignment = Alignment.Center) {
                        CircularProgressIndicator(color = GxLime, modifier = Modifier.size(28.dp))
                    }
                }
            }
        }
        item { Hint(tr(when (state.onlineSource) { "audius" -> "audiusCredit"; "jamendo" -> "jamendoCredit"; else -> "ytCredit" })) }
    }
}
