package app.ostra.mobile.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.CalendarMonth
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import app.ostra.mobile.data.Store

/** Placeholders: these two screens have no approved mock-up yet, as on the iPhone. */
@Composable
fun DueView() {
    val colors = Theme.colors
    Column(Modifier.fillMaxSize().background(colors.page).statusBarsPadding().padding(horizontal = 16.dp)) {
        LargeTitle("Due")
        Column(
            Modifier.fillMaxSize().padding(bottom = LocalBarPadding.current.calculateBottomPadding()),
            verticalArrangement = Arrangement.spacedBy(8.dp, Alignment.CenterVertically),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            Icon(Icons.Filled.CalendarMonth, contentDescription = null, tint = colors.muted, modifier = Modifier.size(56.dp))
            Text("Due", fontSize = 22.sp, fontWeight = FontWeight.Bold)
            Text("This screen is not designed yet.", style = Type.subheadline, color = colors.muted, textAlign = TextAlign.Center)
        }
    }
}

@Composable
fun SettingsView(store: Store) {
    Page(onRefresh = store::sync, title = "Settings") {
        Section(footer = "The rest of this screen is not designed yet.") {
            ListRow(onClick = store::restartOnboarding) { Text("Pair with the computer again", color = Theme.colors.tint) }
        }
    }
}
