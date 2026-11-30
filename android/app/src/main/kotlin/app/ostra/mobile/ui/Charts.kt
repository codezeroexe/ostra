package app.ostra.mobile.ui

import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.widthIn
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.drawText
import androidx.compose.ui.text.rememberTextMeasurer
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import app.ostra.core.Insights
import kotlin.math.abs
import kotlin.math.atan2
import kotlin.math.min
import kotlin.math.sign

/** One series of the trend chart. */
class Series(val values: List<Long>, val color: Color)

/**
 * The iPhone's Swift Charts trend: monotone area and line per series, the chosen month dotted,
 * month names under it, no y axis. Touch or drag picks a month.
 */
@Composable
fun TrendChart(
    labels: List<String>,
    series: List<Series>,
    chosen: Int,
    onPick: (Int) -> Unit,
    description: String,
    modifier: Modifier = Modifier,
    height: Dp = 190.dp,
) {
    val measurer = rememberTextMeasurer()
    val colors = Theme.colors
    val labelStyle = TextStyle(fontFamily = Inter, fontSize = 11.sp, color = colors.muted, textAlign = TextAlign.Center)
    val count = labels.size
    Canvas(
        modifier
            .fillMaxWidth()
            .height(height)
            .semantics { contentDescription = description }
            .pointerInput(count) {
                fun pick(x: Float) {
                    if (count == 0) return
                    onPick(((x / size.width) * count).toInt().coerceIn(0, count - 1))
                }
                awaitEachGesture {
                    val down = awaitFirstDown(requireUnconsumed = false)
                    pick(down.position.x)
                    do {
                        val event = awaitPointerEvent()
                        event.changes.firstOrNull()?.let { if (it.pressed) pick(it.position.x) }
                    } while (event.changes.any { it.pressed })
                }
            },
    ) {
        if (count == 0) return@Canvas
        val labelHeight = 22.dp.toPx()
        val top = 10.dp.toPx()
        val plotHeight = size.height - labelHeight - top
        val band = size.width / count
        val max = series.flatMap { it.values }.maxOrNull()?.takeIf { it > 0 } ?: 1L
        val ceiling = max * 1.1f
        fun x(i: Int) = band * (i + 0.5f)
        fun y(v: Long) = top + plotHeight * (1f - v / ceiling)
        val baseline = top + plotHeight

        // Faint grid at each month, as the default x axis draws.
        for (i in 0 until count) {
            drawLine(colors.separator.copy(alpha = 0.5f), Offset(x(i), top), Offset(x(i), baseline), 1f)
        }
        drawLine(colors.separator, Offset(0f, baseline), Offset(size.width, baseline), 1f)

        for (s in series) {
            val points = s.values.mapIndexed { i, v -> Offset(x(i), y(v)) }
            val line = monotone(points)
            val area = monotone(points).apply {
                lineTo(points.last().x, baseline)
                lineTo(points.first().x, baseline)
                close()
            }
            drawPath(area, s.color.copy(alpha = 0.25f))
            drawPath(line, s.color, style = Stroke(width = 4.dp.toPx(), cap = StrokeCap.Round, join = StrokeJoin.Round))
            if (chosen in points.indices) drawCircle(s.color, 6.5.dp.toPx(), points[chosen])
        }

        labels.forEachIndexed { i, label ->
            val layout = measurer.measure(label, labelStyle)
            drawText(layout, topLeft = Offset(x(i) - layout.size.width / 2f, baseline + 5.dp.toPx()))
        }
    }
}

/** A monotone cubic through the points (Fritsch–Carlson), as `.interpolationMethod(.monotone)`. */
private fun monotone(p: List<Offset>): Path {
    val path = Path()
    if (p.isEmpty()) return path
    path.moveTo(p[0].x, p[0].y)
    if (p.size == 1) return path
    val n = p.size
    val slopes = (0 until n - 1).map { (p[it + 1].y - p[it].y) / (p[it + 1].x - p[it].x) }
    val tangents = FloatArray(n)
    tangents[0] = slopes[0]
    tangents[n - 1] = slopes[n - 2]
    for (i in 1 until n - 1) {
        val a = slopes[i - 1]
        val b = slopes[i]
        tangents[i] = if (a * b <= 0f) 0f else {
            val h0 = p[i].x - p[i - 1].x
            val h1 = p[i + 1].x - p[i].x
            val mid = (a * h1 + b * h0) / (h0 + h1)
            (sign(a) + sign(b)) * minOf(abs(a), abs(b), 0.5f * abs(mid))
        }
    }
    for (i in 0 until n - 1) {
        val dx = (p[i + 1].x - p[i].x) / 3f
        path.cubicTo(
            p[i].x + dx, p[i].y + tangents[i] * dx,
            p[i + 1].x - dx, p[i + 1].y - tangents[i + 1] * dx,
            p[i + 1].x, p[i + 1].y,
        )
    }
    return path
}

/**
 * The iPhone's donut (SectorMark, inner radius 66%). A touch picks the slice under the finger
 * and the others fade; the middle shows `middle`.
 */
@Composable
fun Donut(
    slices: List<Insights.Slice>,
    colorOf: (Insights.Slice) -> Color,
    tapped: String?,
    onTap: (Insights.Slice) -> Unit,
    modifier: Modifier = Modifier,
    middle: @Composable () -> Unit,
) {
    val total = slices.sumOf { it.paise }.coerceAtLeast(1)
    val alphas = slices.map { slice ->
        val target = if (tapped == null || tapped == slice.name) 1f else 0.35f
        animateFloatAsState(target, Motion.spring(), label = "slice").value
    }
    Box(modifier.fillMaxWidth().height(240.dp), contentAlignment = Alignment.Center) {
        Canvas(
            Modifier
                .fillMaxWidth()
                .height(240.dp)
                .pointerInput(slices) {
                    fun pick(at: Offset) {
                        val c = Offset(size.width / 2f, size.height / 2f)
                        // Degrees clockwise from the top, as the chart counts.
                        val degrees = (Math.toDegrees(atan2((at.y - c.y).toDouble(), (at.x - c.x).toDouble())) + 90 + 360) % 360
                        Insights.sliceAt(slices, degrees / 360 * total)?.let(onTap)
                    }
                    awaitEachGesture {
                        val down = awaitFirstDown(requireUnconsumed = false)
                        pick(down.position)
                        do {
                            val event = awaitPointerEvent()
                            event.changes.firstOrNull()?.let { if (it.pressed) pick(it.position) }
                        } while (event.changes.any { it.pressed })
                    }
                },
        ) {
            val outer = min(size.width, size.height) / 2f - 8.dp.toPx()
            val inner = outer * 0.66f
            val width = outer - inner
            val mid = (outer + inner) / 2f
            val gap = Math.toDegrees((1.5.dp.toPx() / mid).toDouble()).toFloat()
            val box = Size(mid * 2, mid * 2)
            val topLeft = Offset(center.x - mid, center.y - mid)
            var start = -90f
            slices.forEachIndexed { i, slice ->
                val sweep = slice.paise.toFloat() / total * 360f
                val drawn = (sweep - 2 * gap).coerceAtLeast(0.5f)
                drawArc(colorOf(slice).copy(alpha = alphas[i]), start + gap, drawn, useCenter = false,
                    topLeft = topLeft, size = box, style = Stroke(width = width, cap = StrokeCap.Butt))
                start += sweep
            }
        }
        Column(Modifier.widthIn(max = 140.dp), horizontalAlignment = Alignment.CenterHorizontally) { middle() }
    }
}

