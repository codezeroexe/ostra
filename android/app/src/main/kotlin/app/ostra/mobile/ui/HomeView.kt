package app.ostra.mobile.ui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.withStyle
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import app.ostra.core.Day
import app.ostra.core.Money
import app.ostra.core.Snapshot
import app.ostra.core.Texts
import app.ostra.mobile.data.OutboxItem
import app.ostra.mobile.data.Store
import java.time.format.TextStyle as DateStyle
import java.util.Locale

@Composable
fun HomeView(store: Store) {
    val sent by store.outbox.collectAsState(initial = emptyList())
    val shown = Texts.shown(sent) { it.state }

    Page(onRefresh = store::sync) {
        Row(Modifier.fillMaxWidth().padding(top = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            Brand()
            Spacer(Modifier.weight(1f))
            Caption(store.syncedText())
        }

        val s = store.snapshot
        if (s != null) {
            Section { Hero(s, store) }
            s.dueSorted.firstOrNull()?.let { NextDue(it, store) }
            if (s.attention.isNotEmpty()) Attention(s.attention)
        } else {
            Section { ListRow { Caption("Balances appear after the first sync with your computer.") } }
        }

        if (shown.isNotEmpty()) {
            Section("Sent from this phone") {
                shown.forEachIndexed { i, item ->
                    if (i > 0) RowDivider()
                    SentRow(item, store)
                }
            }
        }
    }
}

private fun monthName(period: String, style: DateStyle) =
    Day.date("$period-01")?.month?.getDisplayName(style, Locale.getDefault()) ?: period

@Composable
private fun Hero(s: Snapshot, store: Store) {
    val colors = Theme.colors
    val negative = s.leftPaise < 0
    Column(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 17.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Caption("Left to spend this ${monthName(s.month.period, DateStyle.FULL)}")
        RollingText(
            Money.format(s.leftPaise),
            num(38, true).copy(letterSpacing = (-1.5).sp),
            if (negative) colors.neg else colors.fg,
            fit = true,
        )
        ProgressBar(s.spentFraction.toFloat(), if (negative) colors.neg else colors.tint,
            Modifier.semantics { contentDescription = "Share of income spent" })
        Row {
            Text(amountLine("Spent ", s.month.expensePaise), style = Type.caption, color = colors.muted)
            Spacer(Modifier.weight(1f))
            Text(amountLine("of income ", s.month.incomePaise), style = Type.caption, color = colors.muted)
        }
        RowDivider(inset = false)
        Spacer(Modifier.height(0.dp))
        Row(verticalAlignment = Alignment.Top) {
            Figure("Cash", Money.format(s.total("cash")), Modifier.weight(1f))
            Spacer(Modifier.width(6.dp))
            Figure("Bank", Money.format(s.total("bank")), Modifier.weight(1f))
            Spacer(Modifier.width(6.dp))
            // Whole rupees, rounded down: never suggest more than is left.
            Figure("Per day left", s.perDayPaise(store.now(), store.zone)?.let { Money.format(it / 100 * 100, decimals = false) } ?: "-", Modifier.weight(1f))
        }
    }
}

private fun amountLine(label: String, paise: Long) = buildAnnotatedString {
    append(label)
    withStyle(SpanStyle(fontFamily = Inter, fontWeight = FontWeight.SemiBold, fontSize = 12.sp, fontFeatureSettings = "tnum")) {
        append(Money.format(paise, decimals = false))
    }
}

@Composable
private fun Figure(label: String, value: String, modifier: Modifier) {
    Column(modifier, verticalArrangement = Arrangement.spacedBy(2.dp)) {
        Caption(label)
        FitText(value, num(14), minScale = 0.7f)
    }
}

@Composable
private fun NextDue(item: Snapshot.Reminder, store: Store) {
    Section("Next due") {
        Labeled(item.title, "${shortDate(item.dueDate)}, ${store.dueIn(item.dueDate)}") {
            item.amountPaise?.let { Text(Money.format(it), style = num(15)) }
        }
    }
}

@Composable
private fun Attention(budgets: List<Snapshot.Budget>) {
    val colors = Theme.colors
    Section("Needs attention") {
        budgets.forEachIndexed { i, budget ->
            if (i > 0) RowDivider()
            val over = budget.state == "over"
            val used = if (budget.budgetPaise > 0) budget.actualPaise.toDouble() / budget.budgetPaise else 1.0
            Column(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 11.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text("${budget.name} budget", Modifier.weight(1f))
                    Text(
                        if (over) Money.format(budget.actualPaise - budget.budgetPaise, decimals = false) + " over" else "${(used * 100).toInt()}%",
                        style = num(14),
                        color = if (over) colors.neg else colors.warn,
                    )
                }
                ProgressBar(used.toFloat(), if (over) colors.neg else colors.c3)
            }
        }
    }
}

@Composable
private fun SentRow(item: OutboxItem, store: Store) {
    val (text, tone) = store.status(item)
    Labeled(item.title, Money.format(item.amountPaise), subtitleStyle = num(12)) {
        Text(text, style = Type.caption, color = toneColor(tone, Theme.colors), textAlign = TextAlign.End)
    }
}
