package app.ostra.core

import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale

/** "yyyy-MM-dd" dates in the phone's own time zone. The books are Gregorian. */
object Day {
    fun string(instant: Instant, zone: ZoneId): String = instant.atZone(zone).toLocalDate().toString()

    fun date(string: String): LocalDate? {
        val p = string.split("-").mapNotNull { it.toIntOrNull() }
        if (p.size != 3) return null
        return runCatching { LocalDate.of(p[0], p[1], p[2]) }.getOrNull()
    }
}

/** "5 Dec". The app passes the phone's own pattern; this is the fallback. */
fun shortDay(date: LocalDate, locale: Locale = Locale.getDefault()): String =
    DateTimeFormatter.ofPattern("d MMM", locale).format(date)

/** Like Swift's `.rounded()`: halves go away from zero. */
internal fun roundAway(x: Double): Int =
    if (x >= 0) kotlin.math.floor(x + 0.5).toInt() else -kotlin.math.floor(-x + 0.5).toInt()
