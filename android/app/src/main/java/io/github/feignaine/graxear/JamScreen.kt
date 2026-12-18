package io.github.feignaine.graxear

import android.content.Intent
import android.net.Uri
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyListScope
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.PlaylistAdd
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Groups
import androidx.compose.material.icons.filled.PersonRemove
import androidx.compose.material.icons.filled.QueuePlayNext
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.Share
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalSoftwareKeyboardController
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.withContext

/** The Jam tab: start or join a Jam, then the shared queue, the people in it and the controls. */
@Composable
fun JamTab(state: AppState) {
    val jam = state.jam
    if (jam.active) JamRoom(state) else JamStart(state)
}

@Composable
private fun JamStart(state: AppState) {
    val jam = state.jam
    val store = state.store
    val keyboard = LocalSoftwareKeyboardController.current
    var codeText by rememberSaveable { mutableStateOf("") }
    LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(horizontal = 20.dp, vertical = 16.dp)) {
        item {
            Icon(Icons.Filled.Groups, contentDescription = null, tint = GxLime, modifier = Modifier.size(44.dp))
            Text(tr("jamEyebrow"), color = GxLimeText, fontSize = 11.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(top = 12.dp))
            Text("Jam", color = GxText, fontSize = 28.sp, fontWeight = FontWeight.Bold)
            Text(tr("jamIntro"), color = GxMuted, fontSize = 14.sp, modifier = Modifier.padding(top = 6.dp))
            Spacer(Modifier.height(20.dp))
            OutlinedTextField(
                value = store.jamName,
                onValueChange = { store.changeJamName(it.take(40)) },
                singleLine = true,
                label = { Text(tr("jamYourName")) },
                keyboardOptions = KeyboardOptions(capitalization = KeyboardCapitalization.Words, imeAction = ImeAction.Done),
                modifier = Modifier.fillMaxWidth(),
            )
            Spacer(Modifier.height(12.dp))
            Button(
                onClick = {
                    keyboard?.hide()
                    jam.start()
                },
                enabled = !jam.starting,
                colors = ButtonDefaults.buttonColors(containerColor = GxLime, contentColor = GxOnLime),
                modifier = Modifier.fillMaxWidth().height(48.dp),
            ) {
                if (jam.starting) {
                    CircularProgressIndicator(color = GxOnLime, strokeWidth = 2.dp, modifier = Modifier.size(18.dp))
                    Spacer(Modifier.width(10.dp))
                    Text(tr("jamStarting"))
                } else Text(tr("jamStart"), fontWeight = FontWeight.SemiBold)
            }
            Text(tr("jamOr"), color = GxMuted, fontSize = 13.sp, modifier = Modifier.padding(top = 22.dp, bottom = 6.dp))
            Row(verticalAlignment = Alignment.CenterVertically) {
                OutlinedTextField(
                    value = codeText,
                    onValueChange = { codeText = it.take(200) },
                    singleLine = true,
                    label = { Text(tr("jamCodeHint")) },
                    keyboardOptions = KeyboardOptions(capitalization = KeyboardCapitalization.Characters, imeAction = ImeAction.Go),
                    keyboardActions = KeyboardActions(onGo = {
                        keyboard?.hide()
                        jam.join(codeText)
                    }),
                    modifier = Modifier.weight(1f),
                )
                Spacer(Modifier.width(10.dp))
                OutlinedButton(
                    onClick = {
                        keyboard?.hide()
                        jam.join(codeText)
                    },
                    enabled = codeText.isNotBlank(),
                    modifier = Modifier.height(52.dp).padding(top = 6.dp),
                ) { Text(tr("jamJoin"), color = GxText) }
            }
            Text(tr("jamCredit"), color = GxMuted, fontSize = 12.sp, modifier = Modifier.padding(top = 24.dp))
        }
    }
}

@Composable
private fun JamRoom(state: AppState) {
    val jam = state.jam
    val snapshot = jam.snapshot
    val context = LocalContext.current
    val keyboard = LocalSoftwareKeyboardController.current
    var query by rememberSaveable { mutableStateOf("") }
    var results by remember { mutableStateOf<List<Song>>(emptyList()) }
    var searching by remember { mutableStateOf(false) }
    var confirmEnd by remember { mutableStateOf(false) }
    // Searching waits until typing pauses.
    LaunchedEffect(query) {
        val text = query.trim()
        if (text.isEmpty()) {
            results = emptyList()
            searching = false
            return@LaunchedEffect
        }
        delay(500)
        searching = true
        results = try {
            withContext(Dispatchers.IO) { YouTube.search(text).songs }.also { state.seen(it) }
        } catch (e: kotlinx.coroutines.CancellationException) {
            throw e
        } catch (e: Exception) {
            emptyList()
        }
        searching = false
    }

    LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(bottom = 16.dp)) {
        item {
            Column(
                Modifier.fillMaxWidth().padding(start = 16.dp, end = 16.dp, top = 12.dp)
                    .clip(RoundedCornerShape(16.dp)).background(GxCard).padding(16.dp),
            ) {
                if (jam.status != "connected") {
                    Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(bottom = 10.dp)) {
                        CircularProgressIndicator(color = GxLime, strokeWidth = 2.dp, modifier = Modifier.size(14.dp))
                        Spacer(Modifier.width(8.dp))
                        Text(tr(if (jam.status == "reconnecting") "jamReconnecting" else "jamConnecting"), color = GxMuted, fontSize = 12.5.sp)
                    }
                }
                Text(tr("jamCode"), color = GxMuted, fontSize = 11.sp, fontWeight = FontWeight.Bold)
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text(
                        jam.code ?: "",
                        color = GxLime,
                        fontSize = 34.sp,
                        fontWeight = FontWeight.Bold,
                        letterSpacing = 4.sp,
                        modifier = Modifier.weight(1f),
                    )
                    Button(
                        onClick = {
                            val text = String.format(state.t("jamShareText"), jam.code ?: "", jam.inviteLink)
                            val send = Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT, text)
                            context.startActivity(Intent.createChooser(send, state.t("jamShare")).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
                        },
                        colors = ButtonDefaults.buttonColors(containerColor = GxLime, contentColor = GxOnLime),
                    ) {
                        Icon(Icons.Filled.Share, contentDescription = null, modifier = Modifier.size(18.dp))
                        Spacer(Modifier.width(8.dp))
                        Text(tr("jamShare"))
                    }
                }
                Text(tr("jamCredit"), color = GxMuted, fontSize = 12.sp, modifier = Modifier.padding(top = 4.dp))
            }
        }

        // People
        val members = snapshot?.members ?: emptyList()
        item { SectionHeading(trf("jamMembers", members.size).uppercase()) }
        items(members, key = { "member:" + it.member }) { member ->
            Row(
                Modifier.fillMaxWidth().padding(start = 20.dp, end = 8.dp).height(44.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Box(
                    Modifier.size(30.dp).clip(RoundedCornerShape(15.dp)).background(if (member.host) GxLime else GxLimeDark),
                    contentAlignment = Alignment.Center,
                ) {
                    Text(member.name.take(1).uppercase(), color = if (member.host) GxOnLime else GxLimeText, fontWeight = FontWeight.Bold)
                }
                Text(member.name, color = GxText, fontSize = 15.sp, maxLines = 1, overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.padding(start = 12.dp).weight(1f, fill = false))
                val tags = listOfNotNull(
                    if (member.host) tr("jamHostTag") else null,
                    if (member.member == state.store.jamMember) tr("jamYouTag") else null,
                )
                if (tags.isNotEmpty()) Text("  " + tags.joinToString(" · "), color = GxMuted, fontSize = 12.sp)
                Spacer(Modifier.weight(1f))
                if (jam.isHost && !member.host && member.member != state.store.jamMember) {
                    IconButton(onClick = { jam.kick(member) }) {
                        Icon(Icons.Filled.PersonRemove, contentDescription = tr("jamKick"), tint = GxMuted)
                    }
                }
            }
        }
        item {
            if (jam.isHost) {
                SettingRow(tr("jamGuestsControl"), trailing = {
                    Switch(
                        checked = snapshot?.guestsControl != false,
                        onCheckedChange = { jam.setGuestsControl(it) },
                        colors = SwitchDefaults.colors(checkedTrackColor = GxLime, checkedThumbColor = GxOnLime),
                    )
                })
            }
            Row(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 6.dp), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                OutlinedButton(onClick = { jam.leave() }) { Text(tr("jamLeave"), color = GxText) }
                if (jam.isHost) TextButton(onClick = { confirmEnd = true }) { Text(tr("jamEnd"), color = GxMuted) }
            }
        }

        // Adding songs
        item {
            OutlinedTextField(
                value = query,
                onValueChange = { query = it },
                singleLine = true,
                placeholder = { Text(tr("jamSearchHint")) },
                keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
                keyboardActions = KeyboardActions(onSearch = { keyboard?.hide() }),
                leadingIcon = { Icon(Icons.Filled.Search, contentDescription = null) },
                trailingIcon = {
                    if (query.isNotEmpty()) IconButton(onClick = { query = "" }) { Icon(Icons.Filled.Close, contentDescription = tr("clearSearch")) }
                },
                modifier = Modifier.fillMaxWidth().padding(start = 16.dp, end = 16.dp, top = 14.dp, bottom = 4.dp),
            )
        }
        if (query.isNotBlank()) {
            if (searching && results.isEmpty()) item {
                Box(Modifier.fillMaxWidth().padding(20.dp), contentAlignment = Alignment.Center) { CircularProgressIndicator(color = GxLime) }
            }
            items(results.take(20), key = { "result:" + it.path }) { song ->
                JamSongRow(
                    cover = song.artworkUri,
                    title = song.title,
                    detail = artistLabel(song.artist),
                    highlighted = false,
                    onClick = { jam.addSongs(listOf(song), next = false) },
                ) {
                    IconButton(onClick = { jam.addSongs(listOf(song), next = true) }) {
                        Icon(Icons.Filled.QueuePlayNext, contentDescription = tr("jamAddNext"), tint = GxMuted)
                    }
                    IconButton(onClick = { jam.addSongs(listOf(song), next = false) }) {
                        Icon(Icons.AutoMirrored.Filled.PlaylistAdd, contentDescription = tr("jamAddEnd"), tint = GxLime)
                    }
                }
            }
        }

        jamQueue(state)
    }

    if (confirmEnd) {
        AlertDialog(
            onDismissRequest = { confirmEnd = false },
            title = { Text(tr("jamEndConfirm")) },
            text = { Text(tr("jamEndMessage")) },
            confirmButton = {
                TextButton(onClick = {
                    confirmEnd = false
                    jam.end()
                }) { Text(tr("jamEnd")) }
            },
            dismissButton = { TextButton(onClick = { confirmEnd = false }) { Text(tr("cancel")) } },
        )
    }
}

/** The shared queue, also shown on the queue page while in a Jam. */
fun LazyListScope.jamQueue(state: AppState) {
    val jam = state.jam
    val snapshot = jam.snapshot ?: return
    item { SectionHeadingComposable("jamQueue") }
    if (snapshot.queue.isEmpty()) {
        item { Hint(tr("jamEmpty")) }
        return
    }
    items(snapshot.queue, key = { "queue:" + it.key }) { song ->
        val current = song.key == snapshot.current?.key
        val ownSong = song.by == state.store.jamMember
        JamSongRow(
            cover = song.cover.takeIf { it.isNotEmpty() }?.let(Uri::parse),
            title = song.title,
            detail = (if (current) tr("jamNowPlaying") + " · " else "") + listOf(song.artist, trf("jamAddedBy", song.byName))
                .filter { it.isNotBlank() }.joinToString(" · "),
            highlighted = current,
            onClick = { if (!current) jam.jump(song) },
        ) {
            if (!current && (jam.canControl || ownSong)) {
                IconButton(onClick = { jam.remove(song) }) { Icon(Icons.Filled.Close, contentDescription = tr("jamRemove"), tint = GxMuted) }
            }
        }
    }
}

@Composable
private fun SectionHeadingComposable(key: String) = SectionHeading(tr(key).uppercase())

@Composable
private fun JamSongRow(
    cover: Uri?,
    title: String,
    detail: String,
    highlighted: Boolean,
    onClick: () -> Unit,
    actions: @Composable () -> Unit,
) {
    Row(
        Modifier.fillMaxWidth().background(if (highlighted) GxLimeDark else GxBg).clickable(onClick = onClick)
            .padding(start = 16.dp, top = 6.dp, bottom = 6.dp, end = 4.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Cover(cover, Modifier.size(44.dp), 6.dp)
        Column(Modifier.weight(1f).padding(start = 12.dp)) {
            Text(title, color = if (highlighted) GxLime else GxText, fontSize = 15.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Text(detail, color = GxMuted, fontSize = 12.5.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
        actions()
    }
}
