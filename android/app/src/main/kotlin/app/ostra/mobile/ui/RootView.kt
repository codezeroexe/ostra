package app.ostra.mobile.ui

import android.content.Context
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.AddCircle
import androidx.compose.material.icons.filled.BarChart
import androidx.compose.material.icons.filled.CalendarMonth
import androidx.compose.material.icons.filled.Home
import androidx.compose.material.icons.filled.Settings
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
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import app.ostra.mobile.data.Store

enum class AppTab(val title: String, val icon: ImageVector) {
    HOME("Home", Icons.Filled.Home),
    INSIGHTS("Insights", Icons.Filled.BarChart),
    DUE("Due", Icons.Filled.CalendarMonth),
    SETTINGS("Settings", Icons.Filled.Settings),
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

/** The bar above the tabs keeps the one main action under the thumb, then the floating tab bar. */
@Composable
private fun Bars(tab: AppTab, onTab: (AppTab) -> Unit, onAdd: () -> Unit) {
    val colors = Theme.colors
    Column(Modifier.navigationBarsPadding().padding(horizontal = 16.dp).padding(bottom = 6.dp)) {
        Row(
            Modifier
                .fillMaxWidth()
                .height(48.dp)
                .clip(CircleShape)
                .background(colors.tint)
                .clickable(role = Role.Button, onClick = onAdd),
            horizontalArrangement = Arrangement.Center,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Icon(Icons.Filled.AddCircle, contentDescription = null, tint = Color.White, modifier = Modifier.size(20.dp))
            Spacer(Modifier.width(6.dp))
            Text("Add expense", style = Type.headline, color = Color.White)
        }
        Spacer(Modifier.height(8.dp))
        Row(
            Modifier
                .fillMaxWidth()
                .height(62.dp)
                .shadow(12.dp, CircleShape, ambientColor = Color.Black.copy(alpha = 0.2f), spotColor = Color.Black.copy(alpha = 0.2f))
                .clip(CircleShape)
                .background(colors.card)
                .padding(horizontal = 6.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            for (item in AppTab.entries) {
                val chosen = item == tab
                val color = if (chosen) colors.tint else colors.fg
                Column(
                    Modifier
                        .weight(1f)
                        .clip(CircleShape)
                        .background(if (chosen) colors.fill else Color.Transparent)
                        .clickable(role = Role.Tab) { onTab(item) }
                        .semantics { selected = chosen }
                        .padding(vertical = 7.dp),
                    horizontalAlignment = Alignment.CenterHorizontally,
                ) {
                    Icon(item.icon, contentDescription = null, tint = color, modifier = Modifier.size(24.dp))
                    Text(item.title, style = Type.tab, color = color)
                }
            }
        }
    }
}
