package app.ostra.core

import java.time.Instant
import java.time.LocalDate
import java.time.LocalDateTime
import java.time.ZoneId

/** One local notification to schedule on the phone, at `fire` in the phone's own time zone. */
data class PlannedNotification(
    val id: String,
    val title: String,
    val body: String,
    val fire: LocalDateTime,
)

/** Turns the snapshot's due list into notifications: 9:00 three days before and 9:00 on the day. */
object ReminderPlan {
    const val PREFIX = "ostra.due."

    /** The iPhone keeps only 64 pending notifications, so both apps schedule the nearest 30 due items. */
    const val ITEM_LIMIT = 30

    fun notifications(
        reminders: List<Snapshot.Reminder>, now: Instant, zone: ZoneId = ZoneId.systemDefault(),
        dayLabel: (LocalDate) -> String = { shortDay(it) },
    ): List<PlannedNotification> {
        val planned = mutableListOf<PlannedNotification>()
        var items = 0
        for (item in reminders.sortedWith(compareBy<Snapshot.Reminder> { it.dueDate }.thenBy { it.id })) {
            if (items >= ITEM_LIMIT) continue
            val due = Day.date(item.dueDate) ?: continue
            var added = false
            for ((suffix, offset, whenText) in listOf(Triple("before", -3L, "in 3 days"), Triple("due", 0L, "today"))) {
                val fire = due.plusDays(offset).atTime(9, 0)
                if (!fire.atZone(zone).toInstant().isAfter(now)) continue
                val amount = item.amountPaise?.let { Money.format(it) + ", " } ?: ""
                planned += PlannedNotification(
                    id = "$PREFIX${item.id}.$suffix",
                    title = "${item.title} due $whenText",
                    body = amount + dayLabel(due),
                    fire = fire,
                )
                added = true
            }
            if (added) items += 1
        }
        return planned
    }

    /** Pending ids of ours that are no longer wanted (paid, removed or already replaced). */
    fun stale(pending: List<String>, planned: List<PlannedNotification>): List<String> {
        val wanted = planned.map { it.id }.toSet()
        return pending.filter { it.startsWith(PREFIX) && it !in wanted }
    }
}
