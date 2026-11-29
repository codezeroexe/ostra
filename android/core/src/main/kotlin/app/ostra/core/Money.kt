package app.ostra.core

import kotlin.math.abs

/** Money is integer paise everywhere; it is only formatted on screen. */
object Money {
    /** "₹1,23,456.00" (Indian grouping: last three digits, then twos). */
    fun format(paise: Long, decimals: Boolean = true): String {
        val magnitude = abs(paise)
        val rupees = if (decimals) magnitude / 100 else (magnitude + 50) / 100
        var out = "₹" + group(rupees.toString())
        if (decimals) out += "." + (magnitude % 100).toString().padStart(2, '0')
        return if (paise < 0 && (if (decimals) magnitude else rupees) > 0) "-$out" else out
    }

    fun group(digits: String): String {
        if (digits.length <= 3) return digits
        var head = digits.dropLast(3)
        val parts = ArrayDeque(listOf(digits.takeLast(3)))
        while (head.length > 2) {
            parts.addFirst(head.takeLast(2))
            head = head.dropLast(2)
        }
        parts.addFirst(head)
        return parts.joinToString(",")
    }
}

/** What the keypad has typed so far: up to 7 rupee digits and 2 paise digits. */
class AmountInput() {
    var text = ""
        private set

    /** From a text field: replays what was typed through the same rules, "," counting as the point. */
    constructor(typed: String) : this() {
        for (key in typed.replace(',', '.')) if (key in "0123456789.") press(key.toString())
    }

    fun press(key: String) {
        if (key == "⌫") {
            if (text.isNotEmpty()) text = text.dropLast(1)
            return
        }
        val parts = text.split(".")
        when {
            key == "." -> if (parts.size == 1) text = if (text.isEmpty()) "0." else "$text."
            parts.size == 2 -> if (parts[1].length < 2) text += key
            text == "0" -> text = key
            text.length < 7 -> text += key
        }
    }

    val paise: Long
        get() {
            val parts = text.split(".")
            val rupees = parts.first().toLongOrNull() ?: 0
            val fraction = if (parts.size == 2) parts[1].padEnd(2, '0').take(2) else "00"
            return rupees * 100 + (fraction.toLongOrNull() ?: 0)
        }

    /** Grouped, keeping whatever is typed after the point. */
    val display: String
        get() {
            val parts = text.split(".")
            val head = "₹" + Money.group((parts.first().toLongOrNull() ?: 0).toString())
            return if (parts.size == 2) head + "." + parts[1] else head
        }
}
