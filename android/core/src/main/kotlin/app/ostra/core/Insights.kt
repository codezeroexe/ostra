package app.ostra.core

import kotlin.math.abs

/** The numbers behind the Insights screen. */
object Insights {
    /** Up to six months for the chart; the computer may send an empty history. */
    fun months(s: Snapshot): List<Snapshot.Month> =
        s.history?.takeIf { it.isNotEmpty() }?.takeLast(6) ?: listOf(s.month)

    /** `color` is 0 to 3 for the four largest accounts and 4 for everything else. */
    data class Slice(val name: String, val paise: Long, val color: Int)

    fun slices(s: Snapshot): List<Slice> {
        val spend = s.expenseByAccount ?: return emptyList()
        val rows = spend.filter { it.period == s.month.period && it.amountPaise > 0 }
            .sortedByDescending { it.amountPaise }
        val slices = rows.take(4).mapIndexed { i, row -> Slice(row.name, row.amountPaise, i) }.toMutableList()
        val rest = rows.drop(4).sumOf { it.amountPaise }
        if (rest > 0) slices += Slice("Everything else", rest, 4)
        return slices
    }

    /** The slice at `value` paise around the ring, counting clockwise from the top. */
    fun sliceAt(slices: List<Slice>, value: Double): Slice? {
        var running = 0L
        for (slice in slices) {
            running += slice.paise
            if (value <= running) return slice
        }
        return null
    }

    fun percentOf(slice: Slice, slices: List<Slice>): Int {
        val total = maxOf(1L, slices.sumOf { it.paise })
        return roundAway(slice.paise.toDouble() / total * 100)
    }

    data class Comparison(
        val before: Snapshot.Month,
        val difference: Long,
        val percent: Int,
        /** The account that grew the most since last month, and by how much. */
        val rise: Pair<String, Long>?,
    )

    fun compared(s: Snapshot): Comparison? {
        val spend = s.expenseByAccount ?: return null
        val history = s.history ?: emptyList()
        if (history.size < 2) return null
        val before = history.dropLast(1).last()
        if (before.expensePaise <= 0) return null
        val difference = s.month.expensePaise - before.expensePaise
        val percent = roundAway(abs(difference).toDouble() / before.expensePaise * 100)
        val old = spend.filter { it.period == before.period }.groupBy { it.code }
            .mapValues { (_, rows) -> rows.sumOf { it.amountPaise } }
        val rise = spend.filter { it.period == s.month.period }
            .map { it.name to it.amountPaise - (old[it.code] ?: 0) }
            .filter { it.second > 0 }
            .maxByOrNull { it.second }
        return Comparison(before, difference, percent, rise)
    }

    /** Share of income kept, rounded; null with no income. */
    fun rate(month: Snapshot.Month): Int? {
        if (month.incomePaise <= 0) return null
        return roundAway((month.incomePaise - month.expensePaise).toDouble() / month.incomePaise * 100)
    }

    fun averageRate(months: List<Snapshot.Month>): Int {
        val rates = months.mapNotNull(::rate)
        return rates.sum() / maxOf(1, rates.size)
    }

    /** Account names are the user's own, so match on words and fall back to a tag. */
    fun iconKey(account: String): String {
        val icons = listOf(
            "grocer" to "cart", "household" to "house", "electric" to "bolt", "power" to "bolt",
            "water" to "drop", "phone" to "phone", "internet" to "wifi", "fuel" to "fuelpump",
            "medic" to "medical", "insurance" to "shield", "interest" to "percent", "bank" to "bank",
            "everything else" to "more",
        )
        val name = account.lowercase()
        return icons.firstOrNull { name.contains(it.first) }?.second ?: "tag"
    }
}
