package app.ostra.mobile.ui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.AccountBalance
import androidx.compose.material.icons.filled.Bolt
import androidx.compose.material.icons.filled.Home
import androidx.compose.material.icons.filled.LocalGasStation
import androidx.compose.material.icons.filled.MedicalServices
import androidx.compose.material.icons.filled.MoreHoriz
import androidx.compose.material.icons.filled.Percent
import androidx.compose.material.icons.filled.Phone
import androidx.compose.material.icons.filled.Sell
import androidx.compose.material.icons.filled.Shield
import androidx.compose.material.icons.filled.ShoppingCart
import androidx.compose.material.icons.filled.WaterDrop
import androidx.compose.material.icons.filled.Wifi
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import app.ostra.core.Day
import app.ostra.core.Insights
import app.ostra.core.Money
import app.ostra.core.Snapshot
import app.ostra.mobile.data.Store
import java.time.format.TextStyle as DateStyle
import java.util.Locale
import kotlin.math.abs

@Composable
fun InsightsView(store: Store) {
    // The last month and slice touched stay picked when the finger lifts.
    var picked by rememberSaveable { mutableStateOf<String?>(null) }
    var tapped by rememberSaveable { mutableStateOf<String?>(null) }

    Page(onRefresh = store::sync, title = "Insights", leading = { LogoMark(28.dp) }) {
        val s = store.snapshot
        if (s == null) {
            Section { ListRow { Caption("Insights appear after the first sync with your computer.") } }
            return@Page
        }
        val months = Insights.months(s)
        Trend(months, picked) { picked = it }
        if (s.expenseByAccount != null) {
            WhereItWent(s, tapped) { tapped = it }
            Insights.compared(s)?.let { Compared(it) }
        }
        Savings(s, months)
    }
}

private fun name(period: String, style: DateStyle) =
    Day.date("$period-01")?.month?.getDisplayName(style, Locale.getDefault()) ?: period

@Composable
private fun Trend(months: List<Snapshot.Month>, picked: String?, onPick: (String) -> Unit) {
    val colors = Theme.colors
    val haptics = rememberHaptics()
    val index = months.indexOfFirst { it.period == picked }.takeIf { it >= 0 } ?: months.lastIndex
    val chosen = months[index]
    val caption = "${name(chosen.period, DateStyle.SHORT)}: in ${Money.format(chosen.incomePaise, false)} (blue), " +
        "out ${Money.format(chosen.expensePaise, false)} (amber)"
    Section("Income and expense") {
        Column(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 11.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Caption(caption)
            TrendChart(
                labels = months.map { name(it.period, DateStyle.SHORT) },
                series = listOf(Series(months.map { it.incomePaise }, colors.c1), Series(months.map { it.expensePaise }, colors.c3)),
                chosen = index,
                onPick = { i ->
                    if (months[i].period != chosen.period) haptics.selection()
                    onPick(months[i].period)
                },
                description = caption,
            )
        }
    }
}

@Composable
private fun WhereItWent(s: Snapshot, tapped: String?, onTap: (String) -> Unit) {
    val colors = Theme.colors
    val haptics = rememberHaptics()
    val slices = Insights.slices(s)
    val chosen = slices.firstOrNull { it.name == tapped }
    Section("Where ${name(s.month.period, DateStyle.FULL)} went") {
        Labeled("Spent") { Text(Money.format(s.month.expensePaise, false), style = num(15)) }
        RowDivider()
        Donut(
            slices = slices,
            colorOf = { colors.chart[it.color] },
            tapped = chosen?.name,
            onTap = {
                if (it.name != chosen?.name) haptics.selection()
                onTap(it.name)
            },
            modifier = Modifier.padding(vertical = 8.dp),
        ) {
            RollingText(Money.format(chosen?.paise ?: s.month.expensePaise, false), num(20, true))
            Caption(chosen?.let { "${it.name} ${Insights.percentOf(it, slices)}%" } ?: "Tap a slice", align = TextAlign.Center)
        }
        for (slice in slices) {
            RowDivider()
            Labeled(
                slice.name,
                leading = { Icon(icon(Insights.iconKey(slice.name)), contentDescription = null, tint = colors.chart[slice.color], modifier = Modifier.size(22.dp)) },
            ) { Text(Money.format(slice.paise, false), style = num(14)) }
        }
    }
}

@Composable
private fun Compared(c: Insights.Comparison) {
    val colors = Theme.colors
    val down = c.difference <= 0
    Section("Compared with ${name(c.before.period, DateStyle.FULL)}") {
        Column(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 11.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Text(
                Money.format(abs(c.difference), false) + if (down) " less" else " more",
                style = num(28, true).copy(letterSpacing = (-1).sp),
                color = if (down) colors.pos else colors.neg,
            )
            Caption(
                "Spending is ${if (down) "down" else "up"} ${c.percent}%." +
                    (c.rise?.let { " ${it.first} is up ${Money.format(it.second, false)}." } ?: ""),
            )
        }
    }
}

@Composable
private fun Savings(s: Snapshot, months: List<Snapshot.Month>) {
    Section("Savings rate") {
        Column(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 11.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Text(Insights.rate(s.month)?.let { "$it%" } ?: "No income yet", style = num(28, true).copy(letterSpacing = (-1).sp))
            if (months.size > 1) {
                val count = if (months.size == 6) "Six" else "${months.size}"
                Caption("$count-month average is ${Insights.averageRate(months)}%.")
            }
        }
    }
}

/** The Android stand-ins for the iPhone's SF Symbols. */
private fun icon(key: String): ImageVector = when (key) {
    "cart" -> Icons.Filled.ShoppingCart
    "house" -> Icons.Filled.Home
    "bolt" -> Icons.Filled.Bolt
    "drop" -> Icons.Filled.WaterDrop
    "phone" -> Icons.Filled.Phone
    "wifi" -> Icons.Filled.Wifi
    "fuelpump" -> Icons.Filled.LocalGasStation
    "medical" -> Icons.Filled.MedicalServices
    "shield" -> Icons.Filled.Shield
    "percent" -> Icons.Filled.Percent
    "bank" -> Icons.Filled.AccountBalance
    "more" -> Icons.Filled.MoreHoriz
    else -> Icons.Filled.Sell
}
