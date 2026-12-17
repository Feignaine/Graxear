package io.github.feignaine.graxear

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlin.math.abs

private val Swatches = listOf(
    Tint(25f, .17f), Tint(55f, .16f), Tint(90f, .16f), Tint(128f, .17f), Tint(155f, .15f), Tint(195f, .13f),
    Tint(250f, .15f), Tint(280f, .16f), Tint(310f, .17f), Tint(350f, .17f), Tint(0f, 0f),
)

/** Settings → Appearance: theme, colours and the playing bar. Every change shows at once. */
@Composable
fun AppearanceScreen(state: AppState) {
    val store = state.store
    Column(Modifier.fillMaxSize()) {
        TopBar(tr("appearance"), state, back = true)
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(bottom = 24.dp)) {
            SectionHeading(tr("themeHeading"))
            val modes = listOf("system", "light", "dark", "black")
            SettingRow(tr("theme"), below = {
                ChoiceChips(listOf(tr("themeSystem"), tr("themeLight"), tr("themeDark"), tr("themeBlack")), modes.indexOf(store.themeMode)) {
                    store.changeThemeMode(modes[it])
                }
            })
            // Colours from the wallpaper ("Monet", Material You) need Android 12.
            val colors = listOfNotNull("graxear", "wallpaper".takeIf { wallpaperColorsAvailable }, "cover", "custom")
            val names = mapOf("graxear" to "Graxear", "wallpaper" to "Monet", "cover" to tr("colorCover"), "custom" to tr("colorCustom"))
            val hint = when (store.themeColor) {
                "wallpaper" -> tr("colorWallpaperHint")
                "cover" -> tr("colorCoverHint")
                else -> if (wallpaperColorsAvailable) null else tr("colorNoWallpaper")
            }
            SettingRow(tr("themeColor"), hint, below = {
                ChoiceChips(colors.map { names.getValue(it) }, colors.indexOf(store.themeColor)) { store.changeThemeColor(colors[it]) }
                if (store.themeColor == "custom") TintPicker(store.themeTint) { store.changeThemeTint(it) }
            })

            SectionHeading(tr("barHeading"))
            SettingRow(tr("barStyle"), below = {
                ChoiceChips(listOf(tr("barClassic"), tr("barThin"), tr("barThick"), tr("barWave")), BarStyles.indexOf(store.barStyle)) {
                    store.changeBarStyle(BarStyles[it])
                }
                var preview by remember { mutableFloatStateOf(0.4f) }
                Box(Modifier.padding(top = 8.dp)) { SeekBar(store.barStyle, preview, moving = true, track = GxFaint, onDrag = {}, onSeek = { preview = it }) }
            })
            val bars = listOf("theme", "cover", "custom")
            SettingRow(tr("barColor"), below = {
                ChoiceChips(listOf(tr("barColorTheme"), tr("colorCover"), tr("colorCustom")), bars.indexOf(store.barColor)) { store.changeBarColor(bars[it]) }
                if (store.barColor == "custom") TintPicker(store.barTint) { store.changeBarTint(it) }
            })
            SettingRow(tr("miniPlayer"), below = {
                ChoiceChips(listOf(tr("miniFull"), tr("miniFloating")), if (store.miniFloating) 1 else 0) { store.changeMiniFloating(it == 1) }
            })
            SettingRow(tr("miniTinted"), tr("miniTintedHint"), onClick = { store.changeMiniTinted(!store.miniTinted) }, trailing = {
                Switch(
                    checked = store.miniTinted,
                    onCheckedChange = { store.changeMiniTinted(it) },
                    colors = SwitchDefaults.colors(checkedTrackColor = GxLime, checkedThumbColor = GxOnLime),
                )
            })
        }
    }
}

/** Ready-made colours, plus sliders for any other one. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun TintPicker(tint: Tint, onChange: (Tint) -> Unit) {
    val dark = LocalPalette.current.dark
    val label = tr("color")
    FlowRow(
        Modifier.fillMaxWidth().padding(top = 12.dp),
        horizontalArrangement = Arrangement.spacedBy(10.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Swatches.forEachIndexed { index, swatch ->
            val chosen = abs(swatch.hue - tint.hue) < 0.5f && abs(swatch.chroma - tint.chroma) < 0.002f
            Box(
                Modifier.size(36.dp).clip(CircleShape)
                    .then(if (chosen) Modifier.border(2.dp, GxText, CircleShape) else Modifier)
                    .padding(if (chosen) 5.dp else 2.dp).clip(CircleShape).background(accentOf(swatch, dark))
                    .clickable { onChange(swatch) }
                    .semantics { contentDescription = label + " " + (index + 1) },
            )
        }
    }
    TintSlider(tr("colorHue"), tint.hue, 360f) { onChange(Tint(it, tint.chroma.coerceAtLeast(0.04f))) }
    TintSlider(tr("colorVivid"), tint.chroma, 0.19f) { onChange(Tint(tint.hue, it)) }
}

@Composable
private fun TintSlider(label: String, value: Float, max: Float, onChange: (Float) -> Unit) {
    Row(Modifier.padding(top = 4.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(label, color = GxMuted, fontSize = 12.sp, modifier = Modifier.width(76.dp))
        Slider(
            value = value.coerceIn(0f, max),
            onValueChange = onChange,
            valueRange = 0f..max,
            colors = SliderDefaults.colors(thumbColor = GxLime, activeTrackColor = GxLime, inactiveTrackColor = GxFaint),
            modifier = Modifier.weight(1f),
        )
    }
}
