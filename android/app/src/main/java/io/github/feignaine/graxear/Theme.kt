package io.github.feignaine.graxear

import android.app.Activity
import android.content.Context
import android.graphics.drawable.ColorDrawable
import android.net.Uri
import android.os.Build
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.dynamicDarkColorScheme
import androidx.compose.material3.dynamicLightColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.ReadOnlyComposable
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalView
import androidx.core.graphics.drawable.toBitmap
import androidx.core.view.WindowCompat
import coil.imageLoader
import coil.request.ImageRequest
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlin.math.PI
import kotlin.math.atan2
import kotlin.math.cbrt
import kotlin.math.cos
import kotlin.math.hypot
import kotlin.math.pow
import kotlin.math.sin

/** A colour without its brightness (OKLCH): [hue] in degrees, [chroma] from 0 (grey) to about 0.2 (vivid). */
data class Tint(val hue: Float, val chroma: Float)

data class Palette(
    val dark: Boolean,
    val bg: Color,
    val panel: Color,
    val card: Color,
    val cardHigh: Color,
    val accent: Color,
    val accentSoft: Color,
    val accentText: Color,
    val onAccent: Color,
    val text: Color,
    val muted: Color,
    val faint: Color,
    val outline: Color,
    val outlineSoft: Color,
)

/** Graxify's own colours (the same as the Windows version). */
private val GraxifyDark = Palette(
    dark = true,
    bg = Color(0xFF111315),
    panel = Color(0xFF171A1D),
    card = Color(0xFF202428),
    cardHigh = Color(0xFF2A2F33),
    accent = Color(0xFFACB2ED),
    accentSoft = Color(0xFF28293D),
    accentText = Color(0xFFCCD1F9),
    onAccent = Color(0xFF17182D),
    text = Color(0xFFE8EAEC),
    muted = Color(0xFF8A9399),
    faint = Color(0xFF4A5258),
    outline = Color(0xFF343A40),
    outlineSoft = Color(0xFF2B3034),
)

val GraxifyTint = Tint(280f, 0.085f)

val LocalPalette = staticCompositionLocalOf { GraxifyDark }
/** The colour of the playing bar (it can differ from the theme) and what is readable on it. */
val LocalBarColor = staticCompositionLocalOf { GraxifyDark.accent }

val GxBg: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.bg
val GxPanel: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.panel
val GxCard: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.card
val GxLime: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.accent
val GxLimeDark: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.accentSoft
val GxLimeText: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.accentText
val GxText: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.text
val GxMuted: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.muted
val GxOnLime: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.onAccent
val GxFaint: Color @Composable @ReadOnlyComposable get() = LocalPalette.current.faint
val GxDanger: Color @Composable @ReadOnlyComposable get() = if (LocalPalette.current.dark) Color(0xFFFF8A80) else Color(0xFFB3261E)

// ───── OKLCH: colours with even brightness, whatever the hue ─────

/** [lightness] 0 to 1. A colour the screen cannot show is made less vivid until it can. */
fun oklch(lightness: Float, chroma: Float, hue: Float): Color {
    var c = chroma.toDouble()
    val h = hue * PI / 180
    while (true) {
        val rgb = linearRgb(lightness.toDouble(), c * cos(h), c * sin(h))
        if (c <= 0.0 || rgb.all { it in -0.0005..1.0005 }) {
            fun encode(v: Double): Float {
                val x = v.coerceIn(0.0, 1.0)
                return (if (x <= 0.0031308) 12.92 * x else 1.055 * x.pow(1 / 2.4) - 0.055).toFloat()
            }
            return Color(encode(rgb[0]), encode(rgb[1]), encode(rgb[2]))
        }
        c = (c - 0.004).coerceAtLeast(0.0)
    }
}

private fun linearRgb(lightness: Double, a: Double, b: Double): DoubleArray {
    val l = (lightness + 0.3963377774 * a + 0.2158037573 * b).pow(3)
    val m = (lightness - 0.1055613458 * a - 0.0638541728 * b).pow(3)
    val s = (lightness - 0.0894841775 * a - 1.2914855480 * b).pow(3)
    return doubleArrayOf(
        4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s,
        -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s,
        -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s,
    )
}

/** OKLab lightness, a and b of an ARGB colour. */
private fun oklab(argb: Int): DoubleArray {
    fun decode(v: Int): Double = (v and 0xFF) / 255.0
    fun linear(v: Double) = if (v <= 0.04045) v / 12.92 else ((v + 0.055) / 1.055).pow(2.4)
    val r = linear(decode(argb shr 16))
    val g = linear(decode(argb shr 8))
    val b = linear(decode(argb))
    val l = cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b)
    val m = cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b)
    val s = cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b)
    return doubleArrayOf(
        0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s,
        1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
        0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s,
    )
}

fun accentOf(tint: Tint, dark: Boolean): Color =
    if (dark) oklch(0.87f, tint.chroma.coerceAtMost(0.19f), tint.hue) else oklch(0.50f, tint.chroma.coerceAtMost(0.17f), tint.hue)

fun paletteOf(tint: Tint, dark: Boolean): Palette {
    // Backgrounds carry only a hint of the colour; a grey tint gives plain grey backgrounds.
    val hint = (tint.chroma / 0.12f).coerceAtMost(1f)
    fun neutral(lightness: Float, chroma: Float) = oklch(lightness, chroma * hint, tint.hue)
    fun colored(lightness: Float, chroma: Float) = oklch(lightness, minOf(chroma, tint.chroma), tint.hue)
    return if (dark) Palette(
        true, neutral(.185f, .010f), neutral(.215f, .013f), neutral(.258f, .016f), neutral(.30f, .018f),
        accentOf(tint, true), colored(.32f, .050f), colored(.91f, .100f), colored(.23f, .050f),
        neutral(.94f, .006f), neutral(.67f, .016f), neutral(.43f, .018f), neutral(.35f, .016f), neutral(.31f, .014f),
    ) else Palette(
        false, neutral(.980f, .006f), neutral(.955f, .012f), neutral(.930f, .016f), neutral(.90f, .020f),
        accentOf(tint, false), colored(.885f, .060f), colored(.42f, .120f), Color.White,
        neutral(.22f, .014f), neutral(.49f, .020f), neutral(.70f, .020f), neutral(.80f, .018f), neutral(.86f, .016f),
    )
}

val wallpaperColorsAvailable: Boolean get() = Build.VERSION.SDK_INT >= 31

private fun wallpaperPalette(context: Context, dark: Boolean): Palette {
    if (Build.VERSION.SDK_INT < 31) return if (dark) GraxifyDark else paletteOf(GraxifyTint, false)
    val s = if (dark) dynamicDarkColorScheme(context) else dynamicLightColorScheme(context)
    return Palette(
        dark, s.surface, s.surfaceContainer, s.surfaceContainerHigh, s.surfaceContainerHighest, s.primary, s.secondaryContainer,
        s.onSecondaryContainer, s.onPrimary, s.onSurface, s.onSurfaceVariant, s.outline, s.outline, s.outlineVariant,
    )
}

/** The most striking colour of a cover picture; grey covers give a grey tint. Null when the picture cannot be loaded. */
suspend fun coverTint(context: Context, uri: Uri): Tint? = withContext(Dispatchers.Default) {
    val request = ImageRequest.Builder(context).data(uri).size(64).allowHardware(false).build()
    val bitmap = context.imageLoader.execute(request).drawable?.toBitmap(48, 48) ?: return@withContext null
    val pixels = IntArray(48 * 48).also { bitmap.getPixels(it, 0, 48, 0, 0, 48, 48) }
    // Vividness-weighted histogram of hues; neighbouring hues count together.
    val weight = DoubleArray(24)
    val sumA = DoubleArray(24)
    val sumB = DoubleArray(24)
    for (pixel in pixels) {
        val (lightness, a, b) = oklab(pixel)
        val chroma = hypot(a, b)
        if (lightness < 0.15 || chroma < 0.03) continue
        val bin = (((atan2(b, a) / (2 * PI) + 1) % 1) * 24).toInt().coerceIn(0, 23)
        weight[bin] += chroma
        sumA[bin] += a * chroma
        sumB[bin] += b * chroma
    }
    if (weight.sum() < pixels.size * 0.003) return@withContext Tint(0f, 0f)
    fun around(values: DoubleArray, i: Int) = values[(i + 23) % 24] + values[i] + values[(i + 1) % 24]
    val best = (0 until 24).maxByOrNull { around(weight, it) } ?: 0
    val a = around(sumA, best) / around(weight, best)
    val b = around(sumB, best) / around(weight, best)
    Tint(((atan2(b, a) * 180 / PI + 360) % 360).toFloat(), hypot(a, b).toFloat().coerceIn(0.09f, 0.19f))
}

@Composable
fun GraxifyTheme(state: AppState, content: @Composable () -> Unit) {
    val store = state.store
    val context = LocalContext.current
    val configuration = LocalConfiguration.current
    val dark = when (store.themeMode) {
        "light" -> false
        "system" -> isSystemInDarkTheme()
        else -> true
    }

    val artwork = state.player.current?.let { state.player.metadata.artworkUri ?: it.mediaMetadata.artworkUri }
    val followsCover = store.themeColor == "cover" || store.barColor == "cover"
    var cover by remember { mutableStateOf<Tint?>(null) }
    LaunchedEffect(artwork, followsCover) {
        if (followsCover) cover = artwork?.let { coverTint(context, it) }
    }

    val palette = remember(dark, store.themeMode, store.themeColor, store.themeTint, cover, configuration) {
        val base = when (store.themeColor) {
            "wallpaper" -> wallpaperPalette(context, dark)
            "cover" -> cover?.let { paletteOf(it, dark) }
            "custom" -> paletteOf(store.themeTint, dark)
            else -> null
        } ?: if (dark) GraxifyDark else paletteOf(GraxifyTint, false)
        if (store.themeMode == "black") base.copy(bg = Color.Black, panel = lerpBlack(base.panel), card = lerpBlack(base.card)) else base
    }
    val bar = when (store.barColor) {
        "cover" -> cover?.let { accentOf(it, dark) }
        "custom" -> accentOf(store.barTint, dark)
        else -> null
    } ?: palette.accent

    val view = LocalView.current
    val activity = context as? Activity
    if (activity != null) SideEffect {
        val window = activity.window
        window.statusBarColor = palette.bg.toArgb()
        window.navigationBarColor = palette.panel.toArgb()
        window.setBackgroundDrawable(ColorDrawable(palette.bg.toArgb()))
        val bars = WindowCompat.getInsetsController(window, view)
        bars.isAppearanceLightStatusBars = !dark
        bars.isAppearanceLightNavigationBars = !dark
    }

    val scheme = if (dark) darkColorScheme() else lightColorScheme()
    CompositionLocalProvider(LocalPalette provides palette, LocalBarColor provides bar) {
        MaterialTheme(
            colorScheme = scheme.copy(
                primary = palette.accent,
                onPrimary = palette.onAccent,
                secondary = palette.accent,
                onSecondary = palette.onAccent,
                background = palette.bg,
                onBackground = palette.text,
                surface = palette.panel,
                onSurface = palette.text,
                surfaceVariant = palette.card,
                onSurfaceVariant = palette.muted,
                surfaceContainer = palette.card,
                surfaceContainerHigh = palette.card,
                surfaceContainerHighest = palette.cardHigh,
                secondaryContainer = palette.accentSoft,
                onSecondaryContainer = palette.accentText,
                outline = palette.outline,
                outlineVariant = palette.outlineSoft,
            ),
            content = content,
        )
    }
}

private fun lerpBlack(color: Color) = androidx.compose.ui.graphics.lerp(color, Color.Black, 0.35f)
