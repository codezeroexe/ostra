package app.ostra.mobile.ui

import android.provider.Settings
import android.view.HapticFeedbackConstants
import android.view.View
import android.os.Build
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.SpringSpec
import androidx.compose.animation.core.spring
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.size
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.LocalTextStyle
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.Immutable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.scale
import androidx.compose.ui.graphics.drawscope.translate
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.Font
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import app.ostra.core.Day
import app.ostra.mobile.R
import app.ostra.mobile.data.Reminders
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/** The desktop app's colours, the same values as the iPhone's Theme. */
@Immutable
data class OstraColors(
    val page: Color, val card: Color, val fg: Color, val muted: Color, val tint: Color,
    val pos: Color, val neg: Color, val warn: Color,
    val c1: Color, val c2: Color, val c3: Color, val c4: Color, val c7: Color,
    /** Hairlines between rows, and the empty part of bars and segmented controls. */
    val separator: Color, val fill: Color, val segment: Color,
) {
    val chart: List<Color> get() = listOf(c1, c2, c3, c4, c7)
}

val LightColors = OstraColors(
    page = Color(0xFFEFEFF1), card = Color(0xFFFFFFFF), fg = Color(0xFF131315), muted = Color(0xFF68686A),
    tint = Color(0xFF2A47E0), pos = Color(0xFF00703F), neg = Color(0xFFB8140A), warn = Color(0xFFA14A00),
    c1 = Color(0xFF5B7CFA), c2 = Color(0xFF8B5CF6), c3 = Color(0xFFF59E0B), c4 = Color(0xFF0EA5E9), c7 = Color(0xFF94A3B8),
    separator = Color(0x4A3C3C43), fill = Color(0x1F767680), segment = Color(0xFFFFFFFF),
)

val DarkColors = OstraColors(
    page = Color(0xFF0B0B0D), card = Color(0xFF131315), fg = Color(0xFFF2F2F4), muted = Color(0xFF8C8C92),
    tint = Color(0xFF4663F0), pos = Color(0xFF3FB97F), neg = Color(0xFFF0605D), warn = Color(0xFFF0A25E),
    c1 = Color(0xFF7B93FF), c2 = Color(0xFFA78BFA), c3 = Color(0xFFFBBF24), c4 = Color(0xFF38BDF8), c7 = Color(0xFF6B7280),
    separator = Color(0x99545458), fill = Color(0x3D767680), segment = Color(0xFF636366),
)

val LocalColors = staticCompositionLocalOf { LightColors }

object Theme {
    val colors: OstraColors @Composable get() = LocalColors.current
}

/** Geist Mono, for numbers and codes only. */
val GeistMono = FontFamily(
    Font(R.font.geistmono_medium, FontWeight.Medium),
    Font(R.font.geistmono_semibold, FontWeight.SemiBold),
)

fun num(size: Int, semibold: Boolean = false) = TextStyle(
    fontFamily = GeistMono,
    fontWeight = if (semibold) FontWeight.SemiBold else FontWeight.Medium,
    fontSize = size.sp,
    fontFeatureSettings = "tnum",
)

/** The iPhone's default text sizes. */
object Type {
    val body = TextStyle(fontSize = 17.sp, lineHeight = 22.sp)
    val headline = body.copy(fontWeight = FontWeight.SemiBold)
    val callout = TextStyle(fontSize = 16.sp, lineHeight = 21.sp)
    val subheadline = TextStyle(fontSize = 15.sp, lineHeight = 20.sp)
    val footnote = TextStyle(fontSize = 13.sp, lineHeight = 18.sp)
    val caption = TextStyle(fontSize = 12.sp, lineHeight = 16.sp)
    val tab = TextStyle(fontSize = 10.sp, fontWeight = FontWeight.Medium)
    val title = TextStyle(fontSize = 24.sp, lineHeight = 30.sp, fontWeight = FontWeight.SemiBold)
    val largeTitle = TextStyle(fontSize = 34.sp, lineHeight = 41.sp, fontWeight = FontWeight.Bold)
}

@Composable
fun OstraTheme(content: @Composable () -> Unit) {
    val colors = if (isSystemInDarkTheme()) DarkColors else LightColors
    val base = if (isSystemInDarkTheme()) darkColorScheme() else lightColorScheme()
    val scheme = base.copy(
        primary = colors.tint, onPrimary = Color.White, background = colors.page, onBackground = colors.fg,
        surface = colors.card, onSurface = colors.fg, onSurfaceVariant = colors.muted,
        surfaceContainer = colors.card, surfaceContainerLow = colors.card, surfaceContainerHigh = colors.card,
        outline = colors.separator, outlineVariant = colors.separator, error = colors.neg,
    )
    MaterialTheme(colorScheme = scheme) {
        CompositionLocalProvider(
            LocalColors provides colors,
            LocalContentColor provides colors.fg,
            LocalTextStyle provides Type.body,
            content = content,
        )
    }
}

object Motion {
    /** The iPhone's spring(response: 0.42, dampingFraction: 0.78). */
    fun <T> spring(): SpringSpec<T> = spring(dampingRatio = 0.78f, stiffness = 224f)
}

/** The desktop app's mark, without the tile behind it. */
@Composable
fun LogoMark(size: Dp, modifier: Modifier = Modifier) {
    val tint = Theme.colors.tint
    Canvas(modifier.size(width = size * 50f / 52f, height = size).semantics { contentDescription = "Ostra" }) {
        // Same coordinates as the SVG: viewBox 7 7 50 52.
        scale(this.size.width / 50f, this.size.height / 52f, pivot = Offset.Zero) {
            translate(-7f, -7f) {
                val path = Path().apply {
                    arcTo(Rect(Offset(32f, 31.155f), 19f), 137.47f, 265.06f, true)
                    moveTo(20f, 54f)
                    lineTo(44f, 54f)
                }
                drawPath(path, tint, style = Stroke(width = 6f, cap = StrokeCap.Round))
            }
        }
    }
}

@Composable
fun Brand() {
    Row(horizontalArrangement = Arrangement.spacedBy(10.dp), verticalAlignment = Alignment.CenterVertically) {
        LogoMark(42.dp)
        Text("Ostra", style = TextStyle(fontSize = 30.sp, fontWeight = FontWeight.SemiBold, letterSpacing = (-0.5).sp))
    }
}

@Composable
fun reduceMotion(): Boolean {
    val resolver = LocalContext.current.contentResolver
    return remember { Settings.Global.getFloat(resolver, Settings.Global.ANIMATOR_DURATION_SCALE, 1f) == 0f }
}

/** Onboarding lines rise into place one after another. */
@Composable
fun Modifier.rise(index: Int): Modifier {
    val reduce = reduceMotion()
    val density = LocalDensity.current.density
    val alpha = remember { Animatable(0f) }
    val offset = remember { Animatable(if (reduce) 0f else 16f) }
    LaunchedEffect(Unit) {
        delay(index * 60L)
        launch { alpha.animateTo(1f, Motion.spring()) }
        offset.animateTo(0f, Motion.spring())
    }
    return graphicsLayer {
        this.alpha = alpha.value
        translationY = offset.value * density
    }
}

/** The iPhone's sensoryFeedback(.selection) and (.success). */
class Haptics(private val view: View) {
    fun selection() {
        view.performHapticFeedback(HapticFeedbackConstants.CLOCK_TICK)
    }

    fun success() {
        view.performHapticFeedback(if (Build.VERSION.SDK_INT >= 30) HapticFeedbackConstants.CONFIRM else HapticFeedbackConstants.VIRTUAL_KEY)
    }
}

@Composable
fun rememberHaptics(): Haptics {
    val view = LocalView.current
    return remember(view) { Haptics(view) }
}

fun shortDate(day: String): String = Day.date(day)?.let(Reminders::dayLabel) ?: day
