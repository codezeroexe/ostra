package app.ostra.mobile.ui

import android.Manifest
import android.content.Intent
import android.os.Build
import android.provider.Settings
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.CalendarMonth
import androidx.compose.material.icons.filled.CheckCircle
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.app.NotificationManagerCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LifecycleEventEffect
import app.ostra.core.DueList
import app.ostra.core.Money
import app.ostra.core.Snapshot
import app.ostra.mobile.BuildConfig
import app.ostra.mobile.data.Store
import kotlinx.coroutines.launch

/**
 * Bills, EMIs and reminders the computer says are due in the next 60 days, nearest first.
 * Read only: they are marked paid on the computer, and the next sync takes them off here.
 */
@Composable
fun DueView(store: Store) {
    val snapshot = store.snapshot
    if (snapshot == null) {
        Empty("Due", Icons.Filled.CalendarMonth, "Nothing yet", "Bills and EMIs appear after the first sync with your computer.")
        return
    }
    val groups = DueList.groups(snapshot.reminders, store.today())
    if (groups.isEmpty()) {
        Empty("Due", Icons.Filled.CheckCircle, "Nothing due", "Nothing is due in the next 60 days.")
        return
    }
    Page(onRefresh = store::sync, title = "Due") {
        groups.forEach { group ->
            Section(
                header = group.title,
                headerTrailing = if (group.outPaise > 0) Money.format(group.outPaise, decimals = false) else null,
                footer = if (group == groups.last()) "Mark a bill paid on the computer. ${store.syncedText()}." else null,
            ) {
                group.items.forEachIndexed { i, item ->
                    if (i > 0) RowDivider()
                    DueRow(store, item, overdue = group.title == "Overdue")
                }
            }
        }
    }
}

@Composable
private fun DueRow(store: Store, item: Snapshot.Reminder, overdue: Boolean) {
    val colors = Theme.colors
    val detail = "${DueList.label(item.kind)}, ${shortDate(item.dueDate)}, ${store.dueIn(item.dueDate)}"
    val amount = item.amountPaise?.let { Money.format(it) }
    ListRow(Modifier.clearAndSetSemantics { contentDescription = listOfNotNull(item.title, detail, amount).joinToString(", ") }) {
        Column(Modifier.weight(1f)) {
            Text(item.title)
            Text(detail, style = Type.subheadline, color = if (overdue) colors.neg else colors.muted)
        }
        if (amount != null) {
            Spacer(Modifier.size(8.dp))
            Text(amount, style = num(15), color = if (DueList.isOut(item)) colors.fg else colors.pos)
        }
    }
}

/** Sync, reminders and pairing. Everything about the books themselves is changed on the computer. */
@Composable
fun SettingsView(store: Store) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val outbox by store.outbox.collectAsState(initial = emptyList())
    val waiting = outbox.count { it.state == "waiting" }
    var syncing by remember { mutableStateOf(false) }
    var confirmPair by remember { mutableStateOf(false) }

    // On, off, or not asked yet (Android 13 and later ask at run time).
    fun readNotifications(): String = when {
        NotificationManagerCompat.from(context).areNotificationsEnabled() -> "On"
        Build.VERSION.SDK_INT >= 33 && !store.askedNotifications -> "Not asked yet"
        else -> "Off"
    }
    var notifications by remember { mutableStateOf(readNotifications()) }
    LifecycleEventEffect(Lifecycle.Event.ON_RESUME) { notifications = readNotifications() }
    val ask = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) {
        notifications = readNotifications()
        scope.launch { store.sync() }
    }

    Page(onRefresh = store::sync, title = "Settings") {
        Section(
            header = "Computer",
            footer = "Syncs over your home Wi-Fi while Ostra is open on the computer. Entries made away from home wait on this phone.",
        ) {
            Labeled("Status") { Text(store.syncedText()) }
            RowDivider()
            Labeled("Waiting to send") { Text(if (waiting == 0) "Nothing" else "$waiting") }
            RowDivider()
            ListRow(onClick = if (syncing) null else {
                {
                    syncing = true
                    scope.launch {
                        store.sync()
                        syncing = false
                    }
                }
            }) {
                Text("Sync now", color = if (syncing) Theme.colors.muted else Theme.colors.tint, modifier = Modifier.weight(1f))
                if (syncing) CircularProgressIndicator(Modifier.size(18.dp), strokeWidth = 2.dp, color = Theme.colors.muted)
            }
        }

        Section(header = "Reminders", footer = "9 AM three days before a bill is due, and 9 AM on the day.") {
            Labeled("Bill reminders") { Text(notifications) }
            when (notifications) {
                "Not asked yet" -> {
                    RowDivider()
                    ListRow(onClick = {
                        store.askedNotifications = true
                        ask.launch(Manifest.permission.POST_NOTIFICATIONS)
                    }) { Text("Allow reminders", color = Theme.colors.tint) }
                }
                "Off" -> {
                    RowDivider()
                    ListRow(onClick = {
                        context.startActivity(
                            Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS)
                                .putExtra(Settings.EXTRA_APP_PACKAGE, context.packageName)
                                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK),
                        )
                    }) { Text("Turn on in Settings", color = Theme.colors.tint) }
                }
            }
        }

        Section(
            header = "This phone",
            footer = "Pair again after a new computer, a new sync password, or if this phone was removed on the computer. Entries waiting here are kept.",
        ) {
            Labeled("Phone name") { Text(store.deviceName) }
            RowDivider()
            ListRow(onClick = { confirmPair = true }) { Text("Pair with the computer again", color = Theme.colors.tint) }
        }

        Section {
            Labeled("Version") { Text("${BuildConfig.VERSION_NAME} (${BuildConfig.VERSION_CODE})") }
        }
    }

    if (confirmPair) {
        AlertDialog(
            onDismissRequest = { confirmPair = false },
            title = { Text("Pair with the computer again?") },
            text = { Text("You'll scan a new code on the computer and enter the sync password.") },
            confirmButton = {
                TextButton(onClick = {
                    confirmPair = false
                    store.restartOnboarding()
                }) { Text("Pair again") }
            },
            dismissButton = { TextButton(onClick = { confirmPair = false }) { Text("Cancel") } },
            containerColor = Theme.colors.card,
        )
    }
}

/** The iPhone's ContentUnavailableView, under the screen's large title. */
@Composable
private fun Empty(title: String, icon: ImageVector, heading: String, message: String) {
    val colors = Theme.colors
    Column(Modifier.fillMaxSize().background(colors.page).statusBarsPadding().padding(horizontal = 16.dp)) {
        LargeTitle(title)
        Column(
            Modifier.fillMaxSize().padding(horizontal = 24.dp).padding(bottom = LocalBarPadding.current.calculateBottomPadding()),
            verticalArrangement = Arrangement.spacedBy(8.dp, Alignment.CenterVertically),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            Icon(icon, contentDescription = null, tint = colors.muted, modifier = Modifier.size(56.dp))
            Text(heading, fontSize = 22.sp, fontWeight = FontWeight.Bold)
            Text(message, style = Type.subheadline, color = colors.muted, textAlign = TextAlign.Center)
        }
    }
}
