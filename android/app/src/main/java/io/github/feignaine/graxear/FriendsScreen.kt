package io.github.feignaine.graxear

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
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
import androidx.compose.material.icons.filled.People
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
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
import androidx.compose.ui.platform.LocalSoftwareKeyboardController
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.delay

/** The Friends tab: sign in with a code sent by email, then people you follow, mutuals and Blends. */
@Composable
fun FriendsTab(state: AppState) {
    val account = state.account
    val view = account.view
    if (!account.signedIn) SignIn(state) else if (view != null) AccountViewScreen(state, view) else FriendsList(state)
}

@Composable
private fun SignIn(state: AppState) {
    val account = state.account
    val keyboard = LocalSoftwareKeyboardController.current
    var email by rememberSaveable { mutableStateOf(account.email) }
    var code by rememberSaveable { mutableStateOf("") }
    val pending = account.pendingEmail
    LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(horizontal = 20.dp, vertical = 16.dp)) {
        item {
            Icon(Icons.Filled.People, contentDescription = null, tint = GxLime, modifier = Modifier.size(44.dp))
            Text(tr("accEyebrow"), color = GxLimeText, fontSize = 11.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(top = 12.dp))
            Text(tr("accPage"), color = GxText, fontSize = 28.sp, fontWeight = FontWeight.Bold)
            Text(tr("accIntro"), color = GxMuted, fontSize = 14.sp, modifier = Modifier.padding(top = 6.dp))
            Spacer(Modifier.height(20.dp))
            OutlinedTextField(
                value = pending ?: email,
                onValueChange = { email = it.take(254) },
                enabled = pending == null,
                singleLine = true,
                label = { Text(tr("accEmail")) },
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Email, imeAction = ImeAction.Send),
                keyboardActions = KeyboardActions(onSend = {
                    keyboard?.hide()
                    account.sendCode(email)
                }),
                modifier = Modifier.fillMaxWidth(),
            )
            Spacer(Modifier.height(12.dp))
            if (pending == null) {
                Button(
                    onClick = {
                        keyboard?.hide()
                        account.sendCode(email)
                    },
                    enabled = !account.busy && email.isNotBlank(),
                    colors = ButtonDefaults.buttonColors(containerColor = GxLime, contentColor = GxOnLime),
                    modifier = Modifier.fillMaxWidth().height(48.dp),
                ) { BusyLabel(account.busy, tr("accSendCode")) }
            } else {
                OutlinedTextField(
                    value = code,
                    onValueChange = { code = it.filter(Char::isDigit).take(6) },
                    singleLine = true,
                    label = { Text(tr("accCode")) },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.NumberPassword, imeAction = ImeAction.Done),
                    keyboardActions = KeyboardActions(onDone = {
                        keyboard?.hide()
                        account.verify(code)
                    }),
                    modifier = Modifier.fillMaxWidth(),
                )
                Spacer(Modifier.height(12.dp))
                Button(
                    onClick = {
                        keyboard?.hide()
                        account.verify(code)
                    },
                    enabled = !account.busy && code.length == 6,
                    colors = ButtonDefaults.buttonColors(containerColor = GxLime, contentColor = GxOnLime),
                    modifier = Modifier.fillMaxWidth().height(48.dp),
                ) { BusyLabel(account.busy, tr("accSignIn")) }
                Row(Modifier.padding(top = 8.dp)) {
                    TextButton(onClick = { account.sendCode(pending) }, enabled = !account.busy) { Text(tr("accResend"), color = GxLime) }
                    TextButton(onClick = {
                        code = ""
                        account.otherEmail()
                    }) { Text(tr("accOtherEmail"), color = GxMuted) }
                }
            }
            if (account.status.isNotEmpty()) {
                Text(account.status, color = if (account.statusIsProblem) GxDanger else GxMuted, fontSize = 13.sp,
                    modifier = Modifier.padding(top = 14.dp))
            }
        }
    }
}

@Composable
private fun BusyLabel(busy: Boolean, text: String) {
    if (busy) {
        CircularProgressIndicator(color = GxOnLime, strokeWidth = 2.dp, modifier = Modifier.size(18.dp))
        Spacer(Modifier.width(10.dp))
    }
    Text(text, fontWeight = FontWeight.SemiBold)
}

@Composable
private fun FriendsList(state: AppState) {
    val account = state.account
    var query by rememberSaveable { mutableStateOf("") }
    var profileName by rememberSaveable(account.name) { mutableStateOf(account.name) }
    var profileHandle by rememberSaveable(account.handle) { mutableStateOf(account.handle) }
    var confirmDelete by remember { mutableStateOf(false) }
    LaunchedEffect(Unit) {
        if (!account.friendsLoaded) account.loadFriends()
        if (account.me == null) account.loadMe()
    }
    // Searching waits until typing pauses.
    LaunchedEffect(query) {
        delay(450)
        account.search(query)
    }
    LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(horizontal = 16.dp, vertical = 12.dp)) {
        item {
            MyProfileHeader(state)
            OutlinedTextField(
                value = query,
                onValueChange = { query = it.take(40) },
                singleLine = true,
                leadingIcon = { Icon(Icons.Filled.Search, contentDescription = null) },
                label = { Text(tr("accSearchHint")) },
                modifier = Modifier.fillMaxWidth().padding(top = 8.dp),
            )
            if (account.status.isNotEmpty() && account.statusIsProblem) {
                Text(account.status, color = GxDanger, fontSize = 13.sp, modifier = Modifier.padding(top = 8.dp))
            }
        }
        val results = account.results
        if (results != null) {
            heading { tr("accResults") }
            if (results.isEmpty()) item { Faint(tr("accNobody")) }
            items(results, key = { "r" + it.handle }) { person -> PersonRow(state, person, following = null) { query = "" } }
        }
        heading { trf("accFollowing", account.following.size) }
        if (account.following.isEmpty()) item { Faint(tr("accNoneYet")) }
        items(account.following, key = { "f" + it.handle }) { person -> PersonRow(state, person, following = true) {} }
        heading { trf("accFollowers", account.followers.size) }
        items(account.followers, key = { "b" + it.handle }) { person -> PersonRow(state, person, following = false) {} }

        heading { tr("accProfile") }
        item {
            OutlinedTextField(profileName, { profileName = it.take(40) }, singleLine = true, label = { Text(tr("accName")) },
                modifier = Modifier.fillMaxWidth())
            OutlinedTextField(profileHandle, { profileHandle = it.lowercase().take(20) }, singleLine = true,
                label = { Text(tr("accHandle")) }, prefix = { Text("@") }, modifier = Modifier.fillMaxWidth().padding(top = 6.dp))
            OutlinedButton(onClick = { account.saveProfile(profileName, profileHandle) }, modifier = Modifier.padding(top = 8.dp)) {
                Text(tr("accSave"), color = GxText)
            }
            Text(account.email, color = GxText, fontSize = 13.sp, modifier = Modifier.padding(top = 12.dp))
            Faint(tr("accOnlyYou"))
            MyProfileLibrary(state)
        }
        heading { tr("accTaste") }
        item {
            Faint(tr("accTasteInfo"))
            OutlinedButton(onClick = { account.shareTaste(true) }, modifier = Modifier.padding(top = 6.dp)) {
                Text(tr("accTasteShare"), color = GxText)
            }
            Row(Modifier.padding(top = 20.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedButton(onClick = { account.signOut() }) { Text(tr("accSignOut"), color = GxText) }
                TextButton(onClick = { confirmDelete = true }) { Text(tr("accDelete"), color = GxDanger) }
            }
        }
    }
    if (confirmDelete) {
        AlertDialog(
            onDismissRequest = { confirmDelete = false },
            title = { Text(tr("accDeleteTitle")) },
            text = { Text(tr("accDeleteMessage")) },
            confirmButton = {
                TextButton(onClick = {
                    confirmDelete = false
                    account.deleteAccount()
                }) { Text(tr("accDelete"), color = GxDanger) }
            },
            dismissButton = { TextButton(onClick = { confirmDelete = false }) { Text(tr("cancel")) } },
        )
    }
}

private fun LazyListScope.heading(text: @Composable () -> String) = item {
    Text(text(), color = GxMuted, fontSize = 11.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(top = 18.dp, bottom = 6.dp))
}

@Composable
private fun Faint(text: String) = Text(text, color = GxMuted, fontSize = 13.sp, modifier = Modifier.padding(vertical = 2.dp))

@Composable
private fun PersonRow(state: AppState, person: Person, following: Boolean?, followed: () -> Unit) {
    val account = state.account
    Row(
        Modifier.fillMaxWidth().padding(vertical = 3.dp).clip(RoundedCornerShape(10.dp)).background(GxCard)
            .clickable { account.openProfile(person.handle) }.padding(horizontal = 12.dp, vertical = 10.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Avatar(person.handle, person.name, person.photo, 40.dp)
        Column(Modifier.weight(1f).padding(start = 12.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(person.name, color = GxText, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.weight(1f, fill = false))
                if (person.mutual) {
                    Text(tr("accMutual"), color = GxLimeText, fontSize = 11.sp, fontWeight = FontWeight.Bold,
                        modifier = Modifier.padding(start = 8.dp).clip(RoundedCornerShape(4.dp)).background(GxLimeDark).padding(horizontal = 6.dp, vertical = 1.dp))
                }
            }
            Text("@" + person.handle, color = GxMuted, fontSize = 12.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
        if (person.mutual) {
            Button(
                onClick = { account.blend(person.handle) },
                colors = ButtonDefaults.buttonColors(containerColor = GxLime, contentColor = GxOnLime),
                contentPadding = PaddingValues(horizontal = 14.dp),
                modifier = Modifier.height(36.dp).padding(end = 6.dp),
            ) { Text(tr("accBlend"), fontWeight = FontWeight.Bold) }
        }
        when {
            following == null -> OutlinedButton(onClick = { account.follow(person.handle, true, followed) }, modifier = Modifier.height(36.dp),
                contentPadding = PaddingValues(horizontal = 12.dp)) { Text(tr("accFollow"), color = GxText) }
            following || person.mutual -> TextButton(onClick = { account.follow(person.handle, false) }) { Text(tr("accUnfollow"), color = GxMuted) }
            else -> OutlinedButton(onClick = { account.follow(person.handle, true) }, modifier = Modifier.height(36.dp),
                contentPadding = PaddingValues(horizontal = 12.dp)) { Text(tr("accFollowBack"), color = GxText) }
        }
    }
}
