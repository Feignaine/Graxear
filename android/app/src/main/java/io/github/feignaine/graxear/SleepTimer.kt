package io.github.feignaine.graxear

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Bedtime
import androidx.compose.material.icons.outlined.Bedtime
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.delay

/** Minutes the sleep timer offers. */
private val SleepMinutes = listOf(5, 15, 30, 45, 60, 90, 120)

fun sleepLeftText(ms: Long): String {
    val seconds = (ms + 999) / 1000
    return if (seconds >= 3600) "%d:%02d:%02d".format(seconds / 3600, seconds / 60 % 60, seconds % 60)
    else "%d:%02d".format(seconds / 60, seconds % 60)
}

/** The moon button on the player: pauses the music after a while, or at the end of the song, fading out. */
@Composable
fun SleepTimerButton(state: AppState) {
    val store = state.store
    var open by remember { mutableStateOf(false) }
    var now by remember { mutableLongStateOf(System.currentTimeMillis()) }
    LaunchedEffect(store.sleepAt) {
        while (true) {
            store.refreshSleepAt()
            now = System.currentTimeMillis()
            delay(if (store.sleepAt > 0) 1000 else 3000)
        }
    }
    val at = store.sleepAt
    val active = at == -1L || at > now
    Row(verticalAlignment = Alignment.CenterVertically) {
        if (at > now) Text(sleepLeftText(at - now), color = GxLimeText, fontSize = 12.sp)
        IconButton(onClick = { open = true }) {
            Icon(
                if (active) Icons.Filled.Bedtime else Icons.Outlined.Bedtime,
                contentDescription = tr("sleepTimer"),
                tint = if (active) GxLimeText else GxText,
            )
        }
    }
    if (open) {
        AlertDialog(
            onDismissRequest = { open = false },
            title = { Text(tr("sleepTimer")) },
            text = {
                Column {
                    if (active) {
                        Text(
                            if (at == -1L) tr("sleepEndOfSongOn") else trf("sleepLeft", sleepLeftText(at - now)),
                            color = GxLimeText,
                            modifier = Modifier.padding(bottom = 8.dp),
                        )
                    }
                    SleepMinutes.forEach { minutes ->
                        SleepChoice(trf("sleepMinutes", minutes)) {
                            store.changeSleepAt(System.currentTimeMillis() + minutes * 60_000L)
                            state.toast(state.t("sleepSet").format(minutes))
                            open = false
                        }
                    }
                    SleepChoice(tr("sleepEndOfSong")) {
                        store.changeSleepAt(-1L)
                        state.toast(state.t("sleepEndOfSongOn"))
                        open = false
                    }
                }
            },
            confirmButton = {
                if (active) TextButton(onClick = {
                    store.changeSleepAt(0L)
                    state.toast(state.t("sleepOff"))
                    open = false
                }) { Text(tr("sleepTurnOff"), color = GxLimeText) }
            },
            dismissButton = { TextButton(onClick = { open = false }) { Text(tr("cancel"), color = GxMuted) } },
        )
    }
}

@Composable
private fun SleepChoice(text: String, onClick: () -> Unit) {
    Text(
        text,
        color = GxText,
        fontSize = 16.sp,
        modifier = Modifier.fillMaxWidth().clickable(onClick = onClick).padding(vertical = 10.dp),
    )
}
