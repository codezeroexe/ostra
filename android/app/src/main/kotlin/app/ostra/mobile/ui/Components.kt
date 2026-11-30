package app.ostra.mobile.ui

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.slideOutVertically
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBars
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.UnfoldMore
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.LocalTextStyle
import androidx.compose.material3.ProvideTextStyle
import androidx.compose.material3.Text
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import app.ostra.core.Tone
import kotlinx.coroutines.launch

/** Space the tab bar and the Add expense bar take at the bottom of each screen. */
val LocalBarPadding = compositionLocalOf { PaddingValues(0.dp) }

/**
 * A grouped list in the desktop app's colours, pull to sync: the iPhone's `Page`
 * (List, insetGrouped, compact section spacing, refreshable).
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun Page(
    onRefresh: (suspend () -> Unit)?,
    title: String? = null,
    leading: (@Composable () -> Unit)? = null,
    content: @Composable ColumnScope.() -> Unit,
) {
    var refreshing by remember { mutableStateOf(false) }
    val scope = rememberCoroutineScope()
    val bottom = LocalBarPadding.current.calculateBottomPadding()
    val body = @Composable {
        Column(
            Modifier
                .fillMaxSize()
                .verticalScroll(rememberScrollState())
                .windowInsetsPadding(WindowInsets.statusBars)
                .padding(horizontal = 16.dp)
                .padding(bottom = bottom + 16.dp),
        ) {
            if (leading != null) Box(Modifier.padding(top = 6.dp, start = 4.dp)) { leading() }
            if (title != null) LargeTitle(title)
            content()
        }
    }
    Box(Modifier.fillMaxSize().background(Theme.colors.page)) {
        if (onRefresh == null) {
            body()
        } else {
            PullToRefreshBox(
                isRefreshing = refreshing,
                onRefresh = {
                    scope.launch {
                        refreshing = true
                        onRefresh()
                        refreshing = false
                    }
                },
            ) { body() }
        }
    }
}

@Composable
fun LargeTitle(text: String) {
    Text(text, style = Type.largeTitle, modifier = Modifier.padding(start = 4.dp, top = 8.dp, bottom = 4.dp))
}

/** One inset grouped section: a header, the rows on a rounded card, a footer. */
@Composable
fun Section(
    header: String? = null,
    footer: String? = null,
    plain: Boolean = false,
    headerTrailing: String? = null,
    content: @Composable ColumnScope.() -> Unit,
) {
    Column(Modifier.fillMaxWidth().padding(top = 20.dp)) {
        if (header != null) {
            Row(Modifier.fillMaxWidth().padding(start = 16.dp, end = 16.dp, bottom = 7.dp), verticalAlignment = Alignment.CenterVertically) {
                Text(header, style = Type.footnote, color = Theme.colors.muted, modifier = Modifier.weight(1f))
                if (headerTrailing != null) Text(headerTrailing, style = num(12), color = Theme.colors.muted)
            }
        }
        val card = if (plain) Modifier else Modifier.clip(RoundedCornerShape(24.dp)).background(Theme.colors.card)
        Column(Modifier.fillMaxWidth().then(card), content = content)
        if (footer != null) {
            Text(footer, style = Type.footnote, color = Theme.colors.muted, modifier = Modifier.padding(start = 16.dp, end = 16.dp, top = 7.dp))
        }
    }
}

@Composable
fun ListRow(
    modifier: Modifier = Modifier,
    onClick: (() -> Unit)? = null,
    content: @Composable RowScope.() -> Unit,
) {
    Row(
        modifier
            .fillMaxWidth()
            .heightIn(min = 44.dp)
            .then(if (onClick != null) Modifier.clickable(role = Role.Button, onClick = onClick) else Modifier)
            .padding(horizontal = 16.dp, vertical = 11.dp),
        verticalAlignment = Alignment.CenterVertically,
        content = content,
    )
}

@Composable
fun RowDivider(inset: Boolean = true) {
    Box(
        Modifier
            .padding(start = if (inset) 16.dp else 0.dp)
            .fillMaxWidth()
            .height(0.5.dp)
            .background(Theme.colors.separator),
    )
}

/** The iPhone's LabeledContent: a title (and a quieter second line) on the left, a quiet value on the right. */
@Composable
fun Labeled(
    title: String,
    subtitle: String? = null,
    subtitleStyle: TextStyle = Type.subheadline,
    leading: (@Composable () -> Unit)? = null,
    value: @Composable () -> Unit = {},
) {
    ListRow {
        if (leading != null) {
            leading()
            Spacer(Modifier.width(14.dp))
        }
        Column(Modifier.weight(1f)) {
            Text(title)
            if (subtitle != null) Text(subtitle, style = subtitleStyle, color = Theme.colors.muted)
        }
        Spacer(Modifier.width(8.dp))
        CompositionLocalProvider(LocalContentColor provides Theme.colors.muted) { value() }
    }
}

@Composable
fun Caption(text: String, modifier: Modifier = Modifier, color: Color = Theme.colors.muted, align: TextAlign? = null) {
    Text(text, style = Type.caption, color = color, modifier = modifier, textAlign = align)
}

fun toneColor(tone: Tone, colors: OstraColors) = when (tone) {
    Tone.POSITIVE -> colors.pos
    Tone.NEGATIVE -> colors.neg
    Tone.MUTED -> colors.muted
    Tone.WARNING -> colors.warn
}

/** The iPhone's linear ProgressView. */
@Composable
fun ProgressBar(value: Float, color: Color, modifier: Modifier = Modifier) {
    val shown by animateFloatAsState(value.coerceIn(0f, 1f), Motion.spring(), label = "progress")
    Box(modifier.fillMaxWidth().height(4.dp).clip(CircleShape).background(Theme.colors.fill)) {
        Box(Modifier.fillMaxWidth(shown).fillMaxHeight().clip(CircleShape).background(color))
    }
}

/** The iPhone's segmented Picker. */
@Composable
fun <T> Segmented(options: List<T>, selected: T, label: (T) -> String, onSelect: (T) -> Unit, modifier: Modifier = Modifier) {
    Row(modifier.fillMaxWidth().height(32.dp).clip(CircleShape).background(Theme.colors.fill).padding(2.dp)) {
        for (option in options) {
            val chosen = option == selected
            Box(
                Modifier
                    .weight(1f)
                    .fillMaxHeight()
                    .clip(CircleShape)
                    .background(if (chosen) Theme.colors.segment else Color.Transparent)
                    .clickable(role = Role.Tab) { onSelect(option) }
                    .semantics { this.selected = chosen },
                contentAlignment = Alignment.Center,
            ) {
                Text(label(option), style = TextStyle(fontFamily = Inter, fontSize = 13.sp, fontWeight = if (chosen) FontWeight.SemiBold else FontWeight.Medium))
            }
        }
    }
}

/** The iPhone's menu Picker: the choice on the right, a menu on tap. */
@Composable
fun <T> PickerRow(title: String, options: List<T>, selected: T?, label: (T) -> String, onSelect: (T) -> Unit) {
    var open by remember { mutableStateOf(false) }
    Box {
        ListRow(onClick = { open = true }) {
            Text(title, Modifier.weight(1f))
            Text(selected?.let(label) ?: "", color = Theme.colors.muted, maxLines = 1)
            Spacer(Modifier.width(4.dp))
            Icon(Icons.Filled.UnfoldMore, contentDescription = null, tint = Theme.colors.muted, modifier = Modifier.size(16.dp))
        }
        DropdownMenu(expanded = open, onDismissRequest = { open = false }, modifier = Modifier.background(Theme.colors.card)) {
            for (option in options) {
                DropdownMenuItem(
                    text = { Text(label(option)) },
                    leadingIcon = {
                        Box(Modifier.size(18.dp)) {
                            if (option == selected) Icon(Icons.Filled.Check, contentDescription = "Chosen", modifier = Modifier.size(18.dp))
                        }
                    },
                    onClick = {
                        onSelect(option)
                        open = false
                    },
                )
            }
        }
    }
}

/** The iPhone's borderedProminent button at large size. */
@Composable
fun ProminentButton(onClick: () -> Unit, modifier: Modifier = Modifier, enabled: Boolean = true, content: @Composable RowScope.() -> Unit) {
    val colors = Theme.colors
    Row(
        modifier
            .fillMaxWidth()
            .heightIn(min = 50.dp)
            .clip(CircleShape)
            .background(if (enabled) colors.tint else colors.fill)
            .clickable(enabled = enabled, role = Role.Button, onClick = onClick)
            .padding(horizontal = 20.dp),
        horizontalArrangement = Arrangement.Center,
        verticalAlignment = Alignment.CenterVertically,
    ) {
        CompositionLocalProvider(LocalContentColor provides if (enabled) Color.White else colors.muted) {
            ProvideTextStyle(Type.headline) { content() }
        }
    }
}

/** A plain tinted text button with a 44 dp tap target. */
@Composable
fun PlainButton(text: String, onClick: () -> Unit, modifier: Modifier = Modifier, style: TextStyle = Type.body, enabled: Boolean = true) {
    Box(
        modifier
            .heightIn(min = 44.dp)
            .clip(RoundedCornerShape(8.dp))
            .clickable(enabled = enabled, role = Role.Button, onClick = onClick)
            .padding(horizontal = 4.dp),
        contentAlignment = Alignment.Center,
    ) {
        Text(text, style = style, color = Theme.colors.tint)
    }
}

/** A text field drawn the iPhone's way: a placeholder in the same font, no underline. */
@Composable
fun Field(
    value: String,
    onValueChange: (String) -> Unit,
    placeholder: String,
    modifier: Modifier = Modifier,
    style: TextStyle = LocalTextStyle.current,
    keyboard: KeyboardOptions = KeyboardOptions.Default,
    actions: KeyboardActions = KeyboardActions.Default,
    password: Boolean = false,
    bordered: Boolean = false,
) {
    val colors = Theme.colors
    val textStyle = style.copy(color = colors.fg)
    BasicTextField(
        value = value,
        onValueChange = onValueChange,
        modifier = modifier,
        textStyle = textStyle,
        singleLine = true,
        keyboardOptions = keyboard,
        keyboardActions = actions,
        visualTransformation = if (password) PasswordVisualTransformation() else VisualTransformation.None,
        cursorBrush = SolidColor(colors.tint),
        decorationBox = { inner ->
            val frame = if (bordered) {
                Modifier
                    .fillMaxWidth()
                    .clip(RoundedCornerShape(8.dp))
                    .background(colors.card)
                    .border(0.5.dp, colors.separator, RoundedCornerShape(8.dp))
                    .padding(horizontal = 10.dp, vertical = 11.dp)
            } else {
                Modifier.fillMaxWidth()
            }
            Box(frame, contentAlignment = if (textStyle.textAlign == TextAlign.Center) Alignment.Center else Alignment.CenterStart) {
                if (value.isEmpty()) Text(placeholder, style = textStyle.copy(color = colors.muted.copy(alpha = 0.7f)))
                inner()
            }
        },
    )
}

/** The iPhone's numericText transition: a changed figure rolls into place. */
@Composable
fun RollingText(text: String, style: TextStyle, color: Color = Color.Unspecified, fit: Boolean = false) {
    AnimatedContent(
        targetState = text,
        transitionSpec = { (slideInVertically { it / 2 } + fadeIn()) togetherWith (slideOutVertically { -it / 2 } + fadeOut()) },
        label = "number",
    ) { shown ->
        if (fit) FitText(shown, style, color) else Text(shown, style = style, color = color, maxLines = 1)
    }
}

/** One line that shrinks to fit, down to 60%, like minimumScaleFactor(0.6). */
@Composable
fun FitText(text: String, style: TextStyle, color: Color = Color.Unspecified, minScale: Float = 0.6f, modifier: Modifier = Modifier) {
    var scale by remember(text) { mutableFloatStateOf(1f) }
    Text(
        text,
        style = style.copy(fontSize = style.fontSize * scale),
        color = color,
        maxLines = 1,
        softWrap = false,
        modifier = modifier,
        onTextLayout = { if (it.hasVisualOverflow && scale > minScale) scale = maxOf(minScale, scale * 0.92f) },
    )
}
