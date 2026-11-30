package app.ostra.mobile.ui

import android.content.Context
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Add
import androidx.compose.material.icons.rounded.BarChart
import androidx.compose.material.icons.rounded.CalendarMonth
import androidx.compose.material.icons.rounded.Home
import androidx.compose.material.icons.rounded.Settings
import androidx.compose.material3.Icon
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import app.ostra.mobile.data.Store

enum class AppTab(val title: String, val icon: ImageVector) {
    HOME("Home", Icons.Rounded.Home),
    INSIGHTS("Insights", Icons.Rounded.BarChart),
    DUE("Due", Icons.Rounded.CalendarMonth),
    SETTINGS("Settings", Icons.Rounded.Settings),
}

@Composable
fun RootView(store: Store, startAdding: Boolean) {
    if (!store.onboarded) {
        OnboardingView(store)
        return
    }
    val prefs = LocalContext.current.getSharedPreferences("ostra", Context.MODE_PRIVATE)
    var tab by rememberSaveable { mutableStateOf(AppTab.entries.firstOrNull { it.title == prefs.getString("tab", null) } ?: AppTab.HOME) }
    var adding by rememberSaveable { mutableStateOf(startAdding) }
    val haptics = rememberHaptics()
    // Each tab keeps its scroll place, as the iPhone's TabView does.
    val saved = rememberSaveableStateHolder()

    Scaffold(
        containerColor = Theme.colors.page,
        contentWindowInsets = WindowInsets(0),
        bottomBar = {
            Bars(tab, onTab = { if (it != tab) { tab = it; haptics.selection() } }, onAdd = { adding = true })
        },
    ) { padding ->
        CompositionLocalProvider(LocalBarPadding provides padding) {
            saved.SaveableStateProvider(tab.name) {
                when (tab) {
                    AppTab.HOME -> HomeView(store)
                    AppTab.INSIGHTS -> InsightsView(store)
                    AppTab.DUE -> DueView(store)
                    AppTab.SETTINGS -> SettingsView(store)
                }
            }
        }
    }
    if (adding) AddExpenseSheet(store, onDismiss = { adding = false })
}

/**
 * One floating row at the bottom, as in iOS 26: the tab capsule, and beside it a round Add button
 * under the right thumb. It takes one row instead of two, so each screen shows more content.
 */
@Composable
private fun Bars(tab: AppTab, onTab: (AppTab) -> Unit, onAdd: () -> Unit) {
    val colors = Theme.colors
    val lift = Modifier.shadow(12.dp, CircleShape, ambientColor = Color.Black.copy(alpha = 0.2f), spotColor = Color.Black.copy(alpha = 0.2f))
    Row(
        Modifier.navigationBarsPadding().padding(horizontal = 16.dp).padding(bottom = 6.dp),
        horizontalArrangement = Arrangement.spacedBy(10.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Row(
            Modifier
                .weight(1f)
                .heightIn(min = 62.dp)
                .then(lift)
                .clip(CircleShape)
                .background(colors.card)
                .padding(horizontal = 6.dp, vertical = 5.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            for (item in AppTab.entries) {
                val chosen = item == tab
                val color = if (chosen) colors.tint else colors.muted
                Column(
                    Modifier
                        .weight(1f)
                        .heightIn(min = 52.dp)
                        .clip(CircleShape)
                        .background(if (chosen) colors.fill else Color.Transparent)
                        .clickable(role = Role.Tab) { onTab(item) }
                        .semantics { selected = chosen }
                        .padding(vertical = 6.dp),
                    horizontalAlignment = Alignment.CenterHorizontally,
                    verticalArrangement = Arrangement.Center,
                ) {
                    Icon(item.icon, contentDescription = null, tint = color, modifier = Modifier.size(24.dp))
                    Text(item.title, style = Type.tab, color = color, maxLines = 1)
                }
            }
        }
        Box(
            Modifier
                .size(62.dp)
                .then(lift)
                .clip(CircleShape)
                .background(colors.tint)
                .clickable(role = Role.Button, onClickLabel = "Add expense", onClick = onAdd)
                .semantics { contentDescription = "Add expense" },
            contentAlignment = Alignment.Center,
        ) {
            Icon(Icons.Rounded.Add, contentDescription = null, tint = Color.White, modifier = Modifier.size(30.dp))
        }
    }
}
