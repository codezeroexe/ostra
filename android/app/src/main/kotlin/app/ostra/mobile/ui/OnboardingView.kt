package app.ostra.mobile.ui

import android.Manifest
import android.content.Context
import android.content.pm.PackageManager
import androidx.core.content.ContextCompat
import android.os.Build
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Lock
import androidx.compose.material.icons.filled.Wifi
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import app.ostra.core.PairingCode
import app.ostra.core.SyncError
import app.ostra.mobile.data.Store
import kotlinx.coroutines.launch

@Composable
fun OnboardingView(store: Store) {
    val context = LocalContext.current
    val colors = Theme.colors
    val scope = rememberCoroutineScope()
    var step by rememberSaveable {
        mutableIntStateOf(context.getSharedPreferences("ostra", Context.MODE_PRIVATE).getInt("step", 0))
    }
    var code by remember { mutableStateOf<PairingCode?>(null) }
    var password by rememberSaveable { mutableStateOf("") }
    var problem by rememberSaveable { mutableStateOf<String?>(null) }
    var busy by remember { mutableStateOf(false) }
    // Scanning shows the camera in the frame; noScanner swaps it for a paste field
    // when there is no camera or the camera permission was refused.
    var scanning by rememberSaveable { mutableStateOf(false) }
    var noScanner by rememberSaveable { mutableStateOf(false) }
    var pasted by rememberSaveable { mutableStateOf("") }

    val askReminders = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { store.finishOnboarding() }

    fun go(to: Int) {
        problem = null
        scanning = false
        step = to.coerceIn(0, 3)
    }

    fun read(text: String) {
        val parsed = PairingCode.parse(text.trim())
        if (parsed != null) {
            code = parsed
            go(2)
        } else {
            problem = "That is not an Ostra pairing code."
        }
    }

    fun cameraless(why: String) {
        scanning = false
        noScanner = true
        problem = why
    }

    val askCamera = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        if (granted) scanning = true else cameraless("Ostra can't use the camera. Paste the code instead.")
    }

    fun scan() {
        problem = null
        when {
            !context.packageManager.hasSystemFeature(PackageManager.FEATURE_CAMERA_ANY) ->
                cameraless("This phone has no camera. Paste the code instead.")
            ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED ->
                scanning = true
            else -> askCamera.launch(Manifest.permission.CAMERA)
        }
    }

    fun scanned(text: String) {
        if (PairingCode.parse(text.trim()) != null) scanning = false
        read(text)
    }

    fun next() {
        problem = null
        when (step) {
            0 -> go(1)
            1 -> if (noScanner) read(pasted) else if (!scanning) scan()
            2 -> {
                val chosen = code ?: return go(1)
                busy = true
                scope.launch {
                    try {
                        store.pair(chosen, password)
                        go(3)
                    } catch (e: SyncError) {
                        problem = e.message
                    } catch (e: Exception) {
                        problem = e.message ?: "Something went wrong."
                    } finally {
                        busy = false
                    }
                }
            }
            else -> if (Build.VERSION.SDK_INT >= 33) { store.askedNotifications = true; askReminders.launch(Manifest.permission.POST_NOTIFICATIONS) } else store.finishOnboarding()
        }
    }

    Column(
        Modifier.fillMaxSize().background(colors.page).safeDrawingPadding().padding(18.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        Brand()
        Row(Modifier.heightIn(min = 44.dp), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            PlainButton("Back", { go(step - 1) }, Modifier.alpha(if (step > 0) 1f else 0f), style = Type.callout, enabled = step > 0)
            ProgressBar((step + 1) / 4f, colors.tint, Modifier.weight(1f))
            Caption("${step + 1} of 4")
        }
        AnimatedContent(
            targetState = step,
            transitionSpec = { fadeIn() togetherWith fadeOut() },
            modifier = Modifier.weight(1f),
            label = "step",
        ) { shown ->
            Column(Modifier.fillMaxWidth().verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                Content(
                    shown, password, { password = it }, noScanner, pasted, { pasted = it },
                    scanning, ::scanned, { cameraless("The camera didn't start. Paste the code instead.") },
                )
            }
        }
        problem?.let { Text(it, style = Type.callout, color = colors.neg) }
        ProminentButton(::next, enabled = !busy && !(step == 2 && password.isEmpty()) && !(step == 1 && scanning)) {
            if (busy) {
                CircularProgressIndicator(Modifier.size(22.dp), color = Color.White, strokeWidth = 2.dp)
            } else {
                val scanLabel = if (noScanner) "Use code" else if (scanning) "Point at the code" else "Scan code"
                Text(listOf("Get started", scanLabel, "Pair", "Allow reminders")[step])
            }
        }
        if (step > 0) {
            PlainButton(
                if (step == 3) "Not now" else "Skip for now",
                { if (step == 3) store.finishOnboarding() else go(3) },
                Modifier.fillMaxWidth(),
                style = Type.callout,
            )
        }
    }
}

@Composable
private fun ColumnScope.Content(
    step: Int, password: String, onPassword: (String) -> Unit,
    noScanner: Boolean, pasted: String, onPasted: (String) -> Unit,
    scanning: Boolean, onScanned: (String) -> Unit, onCameraError: () -> Unit,
) {
    val colors = Theme.colors
    when (step) {
        0 -> {
            Box(Modifier.fillMaxWidth().padding(top = 30.dp, bottom = 10.dp).rise(0), contentAlignment = Alignment.Center) { LogoMark(164.dp) }
            Text("Your household books, on your phone", style = Type.title, textAlign = TextAlign.Center, modifier = Modifier.fillMaxWidth().rise(1))
            Text("Add spends in seconds and see where the money goes.", style = Type.subheadline, color = colors.muted,
                textAlign = TextAlign.Center, modifier = Modifier.fillMaxWidth().rise(2))
            Column(
                Modifier.fillMaxWidth().rise(3).clip(RoundedCornerShape(12.dp)).background(colors.card).padding(16.dp),
                verticalArrangement = Arrangement.spacedBy(14.dp),
            ) {
                Point(Icons.Outlined.Lock, "No account, no cloud")
                Point(Icons.Filled.Wifi, "Syncs only on your home Wi-Fi")
            }
        }
        1 -> {
            Title("Scan the code on your computer", "In Ostra on the computer, open Settings, then Pair a phone.")
            Box(Modifier.fillMaxWidth().padding(vertical = 30.dp).rise(2), contentAlignment = Alignment.Center) {
                if (scanning) {
                    QrCamera(onScanned, onCameraError, Modifier.size(210.dp).clip(RoundedCornerShape(24.dp)))
                }
                ScanFrame()
            }
            if (noScanner) Field(pasted, onPasted, "Paste the code", bordered = true)
        }
        2 -> {
            Title("Enter your Ostra password", "The one set on the computer. Asked once.")
            Field(password, onPassword, "Password", Modifier.rise(2), password = true, bordered = true,
                keyboard = KeyboardOptions(keyboardType = KeyboardType.Password))
        }
        else -> {
            Title("Never miss a due date", "3 days before, and at 9:00 on the day.")
            Sample("Home loan EMI in 3 days", "₹23,456.00, 5 Dec", Modifier.rise(3))
            Sample("Credit card due today", "₹8,140.00, 9:00 AM", Modifier.rise(6))
        }
    }
}

@Composable
private fun Point(icon: androidx.compose.ui.graphics.vector.ImageVector, text: String) {
    Row(verticalAlignment = Alignment.CenterVertically) {
        Icon(icon, contentDescription = null, modifier = Modifier.size(22.dp))
        Spacer(Modifier.width(12.dp))
        Text(text)
    }
}

@Composable
private fun Title(head: String, sub: String) {
    Text(head, style = Type.title, modifier = Modifier.rise(0))
    Text(sub, style = Type.subheadline, color = Theme.colors.muted, modifier = Modifier.rise(1))
}

@Composable
private fun Sample(head: String, sub: String, modifier: Modifier) {
    Column(modifier.fillMaxWidth().clip(RoundedCornerShape(12.dp)).background(Theme.colors.card).padding(16.dp)) {
        Text(head)
        Text(sub, style = num(12), color = Theme.colors.muted)
    }
}

@Composable
private fun ScanFrame() {
    val tint = Theme.colors.tint
    val reduce = reduceMotion()
    val travel = rememberInfiniteTransition(label = "scan")
    val down by travel.animateFloat(0f, 1f, infiniteRepeatable(tween(2000), RepeatMode.Reverse), label = "line")
    Box(
        Modifier
            .size(210.dp)
            .border(2.dp, tint, RoundedCornerShape(24.dp))
            .clearAndSetSemantics {},
    ) {
        val y = if (reduce) 18f else 18f + 170f * down
        Box(Modifier.padding(horizontal = 14.dp).fillMaxWidth().height(2.dp).offset(y = y.dp).background(tint))
    }
}

