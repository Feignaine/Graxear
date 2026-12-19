package io.github.feignaine.graxear

import android.net.Uri
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.automirrored.filled.QueueMusic
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import coil.compose.AsyncImage
import org.json.JSONObject
import java.text.DateFormat
import java.util.Date

/** A round picture of someone: their photo, or the first letter of their name. */
@Composable
fun Avatar(handle: String, name: String, photo: Long?, size: Dp, modifier: Modifier = Modifier) {
    Box(modifier.size(size).clip(CircleShape).background(GxLimeDark), contentAlignment = Alignment.Center) {
        Text(name.trim().take(1).uppercase().ifEmpty { "?" }, color = GxLimeText, fontWeight = FontWeight.Bold, fontSize = (size.value * 0.42f).sp)
        val url = AccountApi.photoUrl(handle, photo)
        if (url != null) AsyncImage(model = url, contentDescription = null, contentScale = ContentScale.Crop, modifier = Modifier.fillMaxSize())
    }
}

/** "12 followers · 3 following", each opening its list. */
@Composable
fun FollowCounts(state: AppState, handle: String, followers: Int, following: Int) {
    Row(Modifier.padding(top = 4.dp), horizontalArrangement = Arrangement.spacedBy(14.dp)) {
        Text(trf("prFollowers", followers), color = GxText, fontSize = 14.sp,
            modifier = Modifier.clickable { state.account.openList(handle, "followers") }.padding(vertical = 4.dp))
        Text(trf("prFollowing", following), color = GxText, fontSize = 14.sp,
            modifier = Modifier.clickable { state.account.openList(handle, "following") }.padding(vertical = 4.dp))
    }
}

@Composable
fun SwitchLine(text: String, on: Boolean, onChange: (Boolean) -> Unit) {
    Row(Modifier.fillMaxWidth().clickable { onChange(!on) }.padding(vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(text, color = GxText, fontSize = 14.sp, modifier = Modifier.weight(1f).padding(end = 10.dp))
        Switch(checked = on, onCheckedChange = onChange,
            colors = SwitchDefaults.colors(checkedThumbColor = GxOnLime, checkedTrackColor = GxLime))
    }
}

/** The top of the Friends tab: your photo, counts and who may see them. */
@Composable
fun MyProfileHeader(state: AppState) {
    val account = state.account
    val me = account.me
    val photo = AccountApi.photoOf(me)
    val picker = rememberLauncherForActivityResult(ActivityResultContracts.PickVisualMedia()) { uri: Uri? ->
        if (uri != null) account.uploadPhoto(uri)
    }
    Row(verticalAlignment = Alignment.CenterVertically) {
        Avatar(account.handle, account.name, photo, 84.dp, Modifier.clickable {
            picker.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageOnly))
        })
        Column(Modifier.padding(start = 16.dp).weight(1f)) {
            Text(account.name, color = GxText, fontSize = 22.sp, fontWeight = FontWeight.Bold, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Text("@" + account.handle, color = GxMuted, fontSize = 13.sp)
            if (me != null) FollowCounts(state, account.handle, me.optInt("followers"), me.optInt("followingCount"))
        }
    }
    Row(Modifier.padding(top = 6.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        OutlinedButton(onClick = { picker.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageOnly)) }) {
            Text(tr("prPhoto"), color = GxText)
        }
        if (photo != null) TextButton(onClick = { account.removePhoto() }) { Text(tr("prPhotoRemove"), color = GxMuted) }
    }
    if (me != null) {
        SwitchLine(tr("prShowFollows"), me.optBoolean("showFollows", true)) { account.setShowFollows(it) }
        SwitchLine(tr("soShareActivity"), state.social.sharesActivity) { state.social.setShowActivity(it) }
        Text(tr("soShareActivityInfo"), color = GxMuted, fontSize = 12.5.sp)
        TopArtists(me.optJSONObject("stats"))
    }
}

/** Top artists of the month on a profile. */
@Composable
fun TopArtists(stats: JSONObject?) {
    val artists = stats?.optJSONArray("topArtists") ?: return
    if (artists.length() == 0) return
    Text(tr("soTopMonth"), color = GxMuted, fontSize = 11.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(top = 18.dp, bottom = 2.dp))
    val minutes = stats.optInt("minutes")
    if (minutes > 0) Text(trf("soMonthMinutes", String.format(java.util.Locale.getDefault(), "%,d", minutes)), color = GxMuted, fontSize = 12.5.sp)
    for (i in 0 until minOf(5, artists.length())) {
        val artist = artists.optJSONObject(i) ?: continue
        Row(Modifier.fillMaxWidth().padding(vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
            Text("${i + 1}", color = if (i == 0) GxLime else GxMuted, fontSize = 14.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(end = 12.dp))
            Text(artist.optString("name"), color = GxText, fontSize = 14.5.sp, fontWeight = if (i == 0) FontWeight.SemiBold else FontWeight.Normal,
                maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
            Text(trf("soPlays", artist.optInt("plays")), color = GxMuted, fontSize = 12.sp)
        }
    }
}

/** Below the profile fields: playlists shown on the profile, and the backup. */
@Composable
fun MyProfileLibrary(state: AppState) {
    val account = state.account
    Text(tr("prShownPlaylists"), color = GxMuted, fontSize = 11.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(top = 18.dp, bottom = 4.dp))
    Text(tr("prShownInfo"), color = GxMuted, fontSize = 13.sp)
    state.store.playlists.filter { !it.collab }.forEach { playlist ->
        SwitchLine(playlist.name, playlist.shown) {
            state.store.setPlaylistShown(playlist.id, it)
            account.backup(false)
        }
    }
    Text(tr("prBackup"), color = GxMuted, fontSize = 11.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(top = 18.dp, bottom = 4.dp))
    Text(tr("prBackupInfo"), color = GxMuted, fontSize = 13.sp)
    val when_ = account.me?.optLong("backedUp", 0L) ?: 0L
    Text(
        if (when_ > 0) trf("prBackedUp", DateFormat.getDateTimeInstance(DateFormat.MEDIUM, DateFormat.SHORT).format(Date(when_))) else tr("prNotBackedUp"),
        color = GxText, fontSize = 13.sp, modifier = Modifier.padding(top = 6.dp),
    )
    OutlinedButton(onClick = { account.backup(true) }, enabled = !account.restoring, modifier = Modifier.padding(top = 6.dp)) {
        Text(tr("prBackupNow"), color = GxText)
    }
}

/** Someone's profile, a follower list or a shown playlist, over the Friends tab. */
@Composable
fun AccountViewScreen(state: AppState, view: AccountView) {
    val account = state.account
    BackHandler { account.closeView() }
    Column(Modifier.fillMaxSize()) {
        Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(start = 4.dp, top = 4.dp)) {
            IconButton(onClick = { account.closeView() }) { Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = tr("prBack")) }
            Text(tr("prBack"), color = GxMuted, fontSize = 14.sp)
        }
        when (view.kind) {
            "profile" -> OtherProfile(state, view.data)
            "playlist" -> ShownPlaylist(state, view.data)
            else -> FollowList(state, view)
        }
    }
}

@Composable
private fun OtherProfile(state: AppState, data: JSONObject) {
    val account = state.account
    val handle = data.optString("handle")
    val name = data.optString("name")
    val playlists = data.optJSONArray("playlists")?.let { array -> (0 until array.length()).mapNotNull { array.optJSONObject(it) } } ?: emptyList()
    LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(horizontal = 20.dp, vertical = 8.dp)) {
        item {
            Column(Modifier.fillMaxWidth(), horizontalAlignment = Alignment.CenterHorizontally) {
                Avatar(handle, name, AccountApi.photoOf(data), 132.dp)
                Text(name, color = GxText, fontSize = 28.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(top = 14.dp))
                Text("@$handle", color = GxMuted, fontSize = 14.sp)
                if (!data.isNull("followers")) FollowCounts(state, handle, data.optInt("followers"), data.optInt("followingCount"))
                else Text(tr("prFollowersHidden"), color = GxMuted, fontSize = 13.sp, modifier = Modifier.padding(top = 6.dp))
                if (!data.optBoolean("self")) {
                    val following = data.optBoolean("following")
                    Row(Modifier.padding(top = 12.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        if (following) {
                            OutlinedButton(onClick = { account.follow(handle, false) { account.openProfile(handle) } }) { Text(tr("accUnfollow"), color = GxText) }
                        } else {
                            Button(
                                onClick = { account.follow(handle, true) { account.openProfile(handle) } },
                                colors = ButtonDefaults.buttonColors(containerColor = GxLime, contentColor = GxOnLime),
                            ) { Text(tr(if (data.optBoolean("followsYou")) "accFollowBack" else "accFollow"), fontWeight = FontWeight.SemiBold) }
                        }
                        if (data.optBoolean("mutual")) OutlinedButton(onClick = { account.blend(handle) }) { Text(tr("accBlend"), color = GxLimeText) }
                    }
                }
            }
            TopArtists(data.optJSONObject("stats"))
            Text(tr("prPlaylists"), color = GxMuted, fontSize = 11.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(top = 22.dp, bottom = 6.dp))
            if (playlists.isEmpty()) Text(tr("prNoPlaylists"), color = GxMuted, fontSize = 13.sp)
        }
        items(playlists, key = { it.optString("id") }) { playlist ->
            Row(
                Modifier.fillMaxWidth().clickable { account.openPlaylist(handle, playlist.optString("id")) }.padding(vertical = 6.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                val cover = playlist.optString("cover").takeIf { it.length == 11 }
                Box(Modifier.size(52.dp).clip(RoundedCornerShape(8.dp)).background(GxCard), contentAlignment = Alignment.Center) {
                    Icon(Icons.AutoMirrored.Filled.QueueMusic, contentDescription = null, tint = GxLime)
                    if (cover != null) AsyncImage("https://i.ytimg.com/vi/$cover/mqdefault.jpg", null, contentScale = ContentScale.Crop, modifier = Modifier.fillMaxSize())
                }
                Column(Modifier.padding(start = 14.dp)) {
                    Text(playlist.optString("name"), color = GxText, fontSize = 15.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    Text(trf("songCount", playlist.optInt("count")), color = GxMuted, fontSize = 12.5.sp)
                }
            }
        }
    }
}

@Composable
private fun ShownPlaylist(state: AppState, data: JSONObject) {
    val songs = data.optJSONArray("songs")?.let { array -> (0 until array.length()).mapNotNull { array.optJSONObject(it) } } ?: emptyList()
    LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(horizontal = 20.dp, vertical = 8.dp)) {
        item {
            Text(data.optString("name"), color = GxText, fontSize = 26.sp, fontWeight = FontWeight.Bold)
            Text(trf("prBy", data.optJSONObject("owner")?.optString("handle") ?: "") + " · " + trf("songCount", songs.size), color = GxMuted, fontSize = 13.sp)
            Button(
                onClick = { state.account.saveShownPlaylist(data) },
                colors = ButtonDefaults.buttonColors(containerColor = GxLime, contentColor = GxOnLime),
                modifier = Modifier.padding(top = 12.dp, bottom = 8.dp),
            ) { Text(tr("prSave"), fontWeight = FontWeight.SemiBold) }
        }
        itemsIndexed(songs) { i, song ->
            Row(Modifier.fillMaxWidth().padding(vertical = 6.dp), verticalAlignment = Alignment.CenterVertically) {
                Text((i + 1).toString(), color = GxMuted, fontSize = 13.sp, modifier = Modifier.width(30.dp))
                Column {
                    Text(song.optString("title"), color = GxText, fontSize = 15.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    Text(song.optString("artist"), color = GxMuted, fontSize = 12.5.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
            }
        }
    }
}

@Composable
private fun FollowList(state: AppState, view: AccountView) {
    val people = AccountApi.people(view.data.optJSONArray("users"))
    LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(horizontal = 16.dp, vertical = 8.dp)) {
        item {
            Text(trf(if (view.kind == "followers") "prFollowersOf" else "prFollowingOf", view.handle), color = GxMuted, fontSize = 11.sp,
                fontWeight = FontWeight.Bold, modifier = Modifier.padding(bottom = 6.dp))
            if (people.isEmpty()) Text(tr("accNobody"), color = GxMuted, fontSize = 13.sp)
        }
        items(people, key = { it.handle }) { person ->
            Row(
                Modifier.fillMaxWidth().padding(vertical = 3.dp).clip(RoundedCornerShape(10.dp)).background(GxCard)
                    .clickable { state.account.openProfile(person.handle) }.padding(horizontal = 12.dp, vertical = 10.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Avatar(person.handle, person.name, person.photo, 40.dp)
                Column(Modifier.weight(1f).padding(start = 12.dp)) {
                    Text(person.name, color = GxText, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    Text("@" + person.handle + if (person.self) " · " + tr("prYou") else "", color = GxMuted, fontSize = 12.sp)
                }
                if (!person.self) {
                    if (person.following) TextButton(onClick = { state.account.follow(person.handle, false) { state.account.openList(view.handle, view.kind) } }) {
                        Text(tr("accUnfollow"), color = GxMuted)
                    } else OutlinedButton(onClick = { state.account.follow(person.handle, true) { state.account.openList(view.handle, view.kind) } },
                        modifier = Modifier.height(36.dp), contentPadding = PaddingValues(horizontal = 12.dp)) { Text(tr("accFollow"), color = GxText) }
                }
            }
        }
    }
}
