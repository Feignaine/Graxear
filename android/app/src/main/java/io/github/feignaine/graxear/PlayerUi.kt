package io.github.feignaine.graxear

import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animate
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.gestures.detectVerticalDragGestures
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.composed
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.nestedscroll.NestedScrollConnection
import androidx.compose.ui.input.nestedscroll.NestedScrollSource
import androidx.compose.ui.input.nestedscroll.nestedScroll
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.ProgressBarRangeInfo
import androidx.compose.ui.semantics.progressBarRangeInfo
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.setProgress
import androidx.compose.ui.unit.Velocity
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlin.math.PI
import kotlin.math.sin

// ───── Swiping ─────

/**
 * Swipe down to close a page, and optionally swipe up for [onUp]. Works together with the page's own scrolling: in a
 * list, only a swipe that starts where it cannot scroll any further counts. A page with [onUp] hardly scrolls (it is the
 * player on a small screen), so there the rest of the same swipe counts too.
 */
fun Modifier.swipeToClose(onDown: () -> Unit, onUp: (() -> Unit)? = null): Modifier = composed {
    val scope = rememberCoroutineScope()
    val density = LocalDensity.current
    val down by rememberUpdatedState(onDown)
    val up by rememberUpdatedState(onUp)
    var offset by remember { mutableFloatStateOf(0f) }
    val connection = remember(density) {
        object : NestedScrollConnection {
            private var scrolledContent = false
            private var settling: Job? = null

            override fun onPreScroll(available: Offset, source: NestedScrollSource): Offset {
                if (source != NestedScrollSource.UserInput || offset == 0f || available.y * offset >= 0f) return Offset.Zero
                // Going back the other way first undoes the pull.
                val next = offset + available.y
                val taken = if (next * offset < 0f) -offset else available.y
                offset += taken
                return Offset(0f, taken)
            }

            override fun onPostScroll(consumed: Offset, available: Offset, source: NestedScrollSource): Offset {
                if (source != NestedScrollSource.UserInput) return Offset.Zero
                if (consumed.y != 0f) scrolledContent = true
                if (available.y == 0f) return Offset.Zero
                if (up == null && (scrolledContent || available.y < 0f)) return Offset.Zero
                settling?.cancel()
                offset += available.y
                return Offset(0f, available.y)
            }

            override suspend fun onPreFling(available: Velocity): Velocity {
                scrolledContent = false
                if (offset == 0f) return Velocity.Zero
                with(density) {
                    val fast = 700.dp.toPx()
                    if (offset > 120.dp.toPx() || (offset > 24.dp.toPx() && available.y > fast)) {
                        down()
                        return available
                    }
                    if (offset < -70.dp.toPx() || (offset < -24.dp.toPx() && available.y < -fast)) up?.invoke()
                }
                settling = scope.launch { animate(offset, 0f) { value, _ -> offset = value } }
                return available
            }
        }
    }
    nestedScroll(connection).graphicsLayer {
        // The page follows the finger down; upwards it only gives a little.
        translationY = if (offset > 0f) offset else offset * 0.25f
    }
}

/** For parts that do not scroll: the mini player (up opens the player) and page titles (down closes the page). */
fun Modifier.onSwipe(up: () -> Unit = {}, down: () -> Unit = {}): Modifier = composed {
    val currentUp by rememberUpdatedState(up)
    val currentDown by rememberUpdatedState(down)
    pointerInput(Unit) {
        var moved = 0f
        detectVerticalDragGestures(
            onDragStart = { moved = 0f },
            onDragEnd = { if (moved < -24.dp.toPx()) currentUp() else if (moved > 40.dp.toPx()) currentDown() },
        ) { change, amount ->
            change.consume()
            moved += amount
        }
    }
}

// ───── Playing bar ─────

val BarStyles = listOf("classic", "thin", "thick", "wave")

private fun DrawScope.drawBar(style: String, fraction: Float, color: Color, track: Color, phase: Float, thumb: Boolean) {
    val middle = size.height / 2
    val stroke = when (style) {
        "thick" -> size.height.coerceAtMost(14.dp.toPx())
        "thin" -> 2.dp.toPx()
        "wave" -> 3.dp.toPx()
        else -> size.height.coerceAtMost(4.dp.toPx())
    }
    val end = size.width * fraction
    if (style == "thick") {
        val corner = CornerRadius(stroke / 2)
        drawRoundRect(track, Offset(0f, middle - stroke / 2), Size(size.width, stroke), corner)
        if (end > 0f) drawRoundRect(color, Offset(0f, middle - stroke / 2), Size(end.coerceAtLeast(stroke).coerceAtMost(size.width), stroke), corner)
        return
    }
    val edge = stroke / 2
    drawLine(track, Offset(end.coerceIn(edge, size.width - edge), middle), Offset(size.width - edge, middle), stroke, StrokeCap.Round)
    if (style == "wave") {
        val length = 26.dp.toPx()
        val height = ((size.height - stroke) / 2).coerceAtMost(4.5f.dp.toPx())
        val path = Path()
        var x = edge
        while (x <= end) {
            // The wave flattens at both ends so it meets the line.
            val fade = (minOf(x, end - x) / (length / 2)).coerceIn(0f, 1f)
            val y = middle + sin(2 * PI.toFloat() * (x / length - phase)) * height * fade
            if (x == edge) path.moveTo(x, y) else path.lineTo(x, y)
            x += 2f
        }
        drawPath(path, color, style = Stroke(stroke, cap = StrokeCap.Round))
    } else if (end > edge) {
        drawLine(color, Offset(edge, middle), Offset(end.coerceAtMost(size.width - edge), middle), stroke, StrokeCap.Round)
    }
    if (thumb) {
        if (style == "wave") {
            val w = 4.dp.toPx()
            val h = 20.dp.toPx()
            drawRoundRect(color, Offset((end - w / 2).coerceIn(0f, size.width - w), middle - h / 2), Size(w, h), CornerRadius(w / 2))
        } else drawCircle(color, 5.dp.toPx(), Offset(end.coerceIn(5.dp.toPx(), size.width - 5.dp.toPx()), middle))
    }
}

@Composable
private fun wavePhase(moving: Boolean): Float {
    if (!moving) return 0f
    val transition = rememberInfiniteTransition(label = "wave")
    val phase by transition.animateFloat(0f, 1f, infiniteRepeatable(tween(1800, easing = LinearEasing), RepeatMode.Restart), label = "phase")
    return phase
}

/** The bar in the player: drag or tap to move through the song. [onSeek] gets the chosen place, from 0 to 1. */
@Composable
fun SeekBar(style: String, fraction: Float, moving: Boolean, track: Color = GxCard, onDrag: (Float?) -> Unit, onSeek: (Float) -> Unit) {
    val color = LocalBarColor.current
    var dragging by remember { mutableStateOf<Float?>(null) }
    val drag by rememberUpdatedState(onDrag)
    val seek by rememberUpdatedState(onSeek)
    fun move(value: Float?) {
        dragging = value
        drag(value)
    }
    fun finish() {
        dragging?.let { seek(it) }
        move(null)
    }
    val shown = dragging ?: fraction
    if (style == "classic") {
        Slider(
            value = shown,
            onValueChange = { move(it) },
            onValueChangeFinished = { finish() },
            colors = SliderDefaults.colors(thumbColor = color, activeTrackColor = color, inactiveTrackColor = track),
        )
        return
    }
    val phase = wavePhase(style == "wave" && moving)
    Canvas(
        Modifier.fillMaxWidth().height(44.dp)
            .semantics {
                progressBarRangeInfo = ProgressBarRangeInfo(shown, 0f..1f)
                setProgress { seek(it.coerceIn(0f, 1f)); true }
            }
            .pointerInput(Unit) { detectTapGestures { seek((it.x / size.width).coerceIn(0f, 1f)) } }
            .pointerInput(Unit) {
                detectHorizontalDragGestures(
                    onDragStart = { move((it.x / size.width).coerceIn(0f, 1f)) },
                    onDragEnd = { finish() },
                    onDragCancel = { move(null) },
                ) { change, _ ->
                    change.consume()
                    move((change.position.x / size.width).coerceIn(0f, 1f))
                }
            }
    ) { drawBar(style, shown, color, track, phase, thumb = true) }
}

/** The small progress line of the mini player, in the same style. */
@Composable
fun MiniBar(style: String, fraction: Float, moving: Boolean, modifier: Modifier = Modifier, track: Color = GxCard) {
    val color = LocalBarColor.current
    val phase = wavePhase(style == "wave" && moving)
    val height = when (style) {
        "thick" -> 5.dp
        "wave" -> 9.dp
        else -> 2.dp
    }
    Canvas(modifier.fillMaxWidth().height(height)) { drawBar(style, fraction, color, track, phase, thumb = false) }
}
