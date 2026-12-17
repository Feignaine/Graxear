package io.github.feignaine.graxear

import android.content.Context
import android.media.AudioAttributes
import android.media.AudioDeviceInfo
import android.media.AudioManager
import android.os.Build
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Bluetooth
import androidx.compose.material.icons.filled.Headphones
import androidx.compose.material.icons.filled.HeadsetMic
import androidx.compose.material.icons.filled.Speaker
import androidx.compose.material.icons.filled.Tv
import androidx.compose.material.icons.filled.Usb
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.delay

/** [kind] is a text key such as "outWired"; [name] is the device's own name, when it has one. */
data class AudioOutput(val kind: String, val name: String?) {
    /** The name the user gives a device is stored under this. */
    val key: String get() = kind + "|" + (name ?: "")
}

/**
 * Where music comes out right now. Bluetooth and USB devices tell their name. Anything on the 3.5 mm jack does not:
 * the phone only knows whether it has a microphone, so IEMs and headphones look the same.
 */
fun currentOutput(context: Context): AudioOutput? {
    val audio = context.getSystemService(AudioManager::class.java)
    val connected = audio.getDevices(AudioManager.GET_DEVICES_OUTPUTS).toList()
    val routed = if (Build.VERSION.SDK_INT >= 33) {
        audio.getAudioDevicesForAttributes(
            AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA).setContentType(AudioAttributes.CONTENT_TYPE_MUSIC).build()
        ).firstOrNull()
    } else null
    val device = routed ?: connected.filter { rank(it.type) < 100 }.minByOrNull { rank(it.type) } ?: return null
    val name = device.productName?.toString()?.trim()?.takeIf {
        it.isNotEmpty() && it != Build.MODEL && it != Build.DEVICE && it != Build.PRODUCT
    }
    return when (device.type) {
        AudioDeviceInfo.TYPE_BLUETOOTH_A2DP, AudioDeviceInfo.TYPE_BLUETOOTH_SCO,
        AudioDeviceInfo.TYPE_BLE_HEADSET, AudioDeviceInfo.TYPE_BLE_SPEAKER, AudioDeviceInfo.TYPE_BLE_BROADCAST -> AudioOutput("outBluetooth", name)
        AudioDeviceInfo.TYPE_HEARING_AID -> AudioOutput("outHearingAid", name)
        AudioDeviceInfo.TYPE_USB_HEADSET -> AudioOutput("outUsbHeadset", name?.let { cleanUsb(it) })
        AudioDeviceInfo.TYPE_USB_DEVICE, AudioDeviceInfo.TYPE_USB_ACCESSORY -> AudioOutput("outUsb", name?.let { cleanUsb(it) })
        AudioDeviceInfo.TYPE_WIRED_HEADSET -> AudioOutput("outWiredMic", null)
        AudioDeviceInfo.TYPE_WIRED_HEADPHONES -> AudioOutput("outWired", null)
        AudioDeviceInfo.TYPE_LINE_ANALOG, AudioDeviceInfo.TYPE_LINE_DIGITAL, AudioDeviceInfo.TYPE_AUX_LINE -> AudioOutput("outLine", null)
        AudioDeviceInfo.TYPE_HDMI, AudioDeviceInfo.TYPE_HDMI_ARC, AudioDeviceInfo.TYPE_HDMI_EARC -> AudioOutput("outHdmi", name)
        else -> AudioOutput("outSpeaker", null)
    }
}

/** Android calls USB devices "USB-Audio - Moondrop Dawn". */
private fun cleanUsb(name: String): String = name.removePrefix("USB-Audio - ").trim()

/** The order in which Android prefers devices for music, for versions that do not say which one is used. */
private fun rank(type: Int): Int = when (type) {
    AudioDeviceInfo.TYPE_BLUETOOTH_A2DP, AudioDeviceInfo.TYPE_BLE_HEADSET, AudioDeviceInfo.TYPE_BLE_SPEAKER, AudioDeviceInfo.TYPE_HEARING_AID -> 0
    AudioDeviceInfo.TYPE_WIRED_HEADPHONES, AudioDeviceInfo.TYPE_WIRED_HEADSET -> 1
    AudioDeviceInfo.TYPE_USB_HEADSET, AudioDeviceInfo.TYPE_USB_DEVICE, AudioDeviceInfo.TYPE_USB_ACCESSORY -> 2
    AudioDeviceInfo.TYPE_LINE_ANALOG, AudioDeviceInfo.TYPE_LINE_DIGITAL, AudioDeviceInfo.TYPE_AUX_LINE -> 3
    AudioDeviceInfo.TYPE_HDMI, AudioDeviceInfo.TYPE_HDMI_ARC -> 4
    AudioDeviceInfo.TYPE_BUILTIN_SPEAKER -> 10
    else -> 100
}

/** "🎧 Moondrop Aria" under the song. Tapping it lets the user name the device. */
@Composable
fun OutputLabel(state: AppState) {
    val context = LocalContext.current
    var output by remember { mutableStateOf<AudioOutput?>(null) }
    var naming by remember { mutableStateOf(false) }
    LaunchedEffect(Unit) {
        while (true) {
            output = try {
                currentOutput(context)
            } catch (e: Exception) {
                null
            }
            delay(1000)
        }
    }
    val device = output ?: return
    val icon = when (device.kind) {
        "outBluetooth" -> Icons.Filled.Bluetooth
        "outWiredMic", "outUsbHeadset", "outHearingAid" -> Icons.Filled.HeadsetMic
        "outWired" -> Icons.Filled.Headphones
        "outUsb" -> Icons.Filled.Usb
        "outHdmi" -> Icons.Filled.Tv
        else -> Icons.Filled.Speaker
    }
    val given = state.store.deviceNames[device.key]
    Row(
        Modifier.clip(RoundedCornerShape(8.dp)).clickable { naming = true }.padding(horizontal = 10.dp, vertical = 8.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(icon, contentDescription = tr("outputDevice"), tint = GxLimeText, modifier = Modifier.size(16.dp))
        Spacer(Modifier.width(8.dp))
        Text(
            given ?: if (device.name == null) tr(device.kind) else device.name + " · " + tr(device.kind),
            color = GxMuted,
            fontSize = 12.5.sp,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
        )
    }
    if (naming) {
        TextInputDialog(tr("outputName"), given ?: device.name ?: "", tr("save"), onDismiss = { naming = false }, label = tr(device.kind), allowEmpty = true) {
            state.store.nameDevice(device.key, it)
            naming = false
        }
    }
}
