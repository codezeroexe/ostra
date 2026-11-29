package app.ostra.core

import java.time.LocalDate
import java.time.temporal.ChronoUnit

/** How a line of text should be coloured; the app maps these to its theme. */
enum class Tone { POSITIVE, NEGATIVE, MUTED, WARNING }

object Texts {
    fun dueIn(day: String, today: LocalDate): String {
        val date = Day.date(day) ?: return ""
        val days = ChronoUnit.DAYS.between(today, date)
        return when {
            days < 0 -> "overdue"
            days == 0L -> "today"
            days == 1L -> "tomorrow"
            else -> "in $days days"
        }
    }

    /** What a sent entry's row says on the right. */
    fun status(state: String, reason: String?, number: String?): Pair<String, Tone> = when {
        number != null -> number to Tone.POSITIVE
        state == "rejected" -> "Rejected: " + (reason ?: "no reason given") to Tone.NEGATIVE
        state == "sent" -> "Received" to Tone.MUTED
        else -> "Waiting" to Tone.WARNING
    }

    /** Everything waiting or rejected, however old, plus the ten latest the computer has taken. */
    fun <T> shown(newestFirst: List<T>, state: (T) -> String): List<T> {
        val recent = newestFirst.filter { state(it) == "sent" }.take(10).toSet()
        return newestFirst.filter { state(it) != "sent" || it in recent }
    }
}
