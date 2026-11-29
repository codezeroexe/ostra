package app.ostra.core

import java.time.LocalDate
import java.time.temporal.ChronoUnit

/** The Due screen's list: what the computer says is due, grouped by how soon. A port of OstraCore's DueList. */
object DueList {
    data class Group(
        val title: String,
        val items: List<Snapshot.Reminder>,
        /** Money going out in this group; receipts (money coming in) are left out. */
        val outPaise: Long,
    )

    /** Overdue, This week (today and the next 6 days), Later. Empty groups are left out. */
    fun groups(reminders: List<Snapshot.Reminder>, today: LocalDate): List<Group> {
        val overdue = mutableListOf<Snapshot.Reminder>()
        val week = mutableListOf<Snapshot.Reminder>()
        val later = mutableListOf<Snapshot.Reminder>()
        for (item in reminders.sortedWith(compareBy({ it.dueDate }, { it.id }))) {
            val due = Day.date(item.dueDate) ?: continue
            val days = ChronoUnit.DAYS.between(today, due)
            when {
                days < 0 -> overdue += item
                days <= 6 -> week += item
                else -> later += item
            }
        }
        return listOf("Overdue" to overdue, "This week" to week, "Later" to later)
            .filter { it.second.isNotEmpty() }
            .map { (title, items) -> Group(title, items, items.filter(::isOut).sumOf { it.amountPaise ?: 0 }) }
    }

    /** Everything but a receipt is money going out. */
    fun isOut(item: Snapshot.Reminder): Boolean = item.kind != "Receipt"

    /** The kind as a person would say it. */
    fun label(kind: String): String = when (kind) {
        "EMI" -> "Loan EMI"
        "Card" -> "Card bill"
        "Payment" -> "Regular payment"
        "Receipt" -> "Money in"
        else -> "Reminder"
    }
}
