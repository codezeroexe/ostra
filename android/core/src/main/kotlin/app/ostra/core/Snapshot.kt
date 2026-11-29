package app.ostra.core

import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable
import java.time.Instant
import java.time.ZoneId
import kotlin.math.max
import kotlin.math.min

/**
 * What the PC sends back (docs/SPEC.md §6). `history` and `expenseByAccount` are asked for
 * but not in the spec yet, so they are optional.
 */
@Serializable
data class Snapshot(
    @SerialName("schema_version") val schemaVersion: Int,
    @SerialName("generated_at") val generatedAt: String,
    val fy: String,
    val accounts: List<Account>,
    val balances: List<Balance>,
    val month: Month,
    val budgets: List<Budget>,
    val reminders: List<Reminder>,
    @SerialName("inbox_status") val inboxStatus: List<InboxStatus>,
    val history: List<Month>? = null,
    @SerialName("expense_by_account") val expenseByAccount: List<AccountSpend>? = null,
) {
    @Serializable
    data class Account(
        val code: String, val name: String, val group: String, val nature: String, val kind: String,
        val uses: Int,
    )

    @Serializable
    data class Balance(
        val code: String, val name: String,
        @SerialName("balance_paise") val balancePaise: Long,
        val side: String,
    )

    @Serializable
    data class Month(
        val period: String,
        @SerialName("income_paise") val incomePaise: Long,
        @SerialName("expense_paise") val expensePaise: Long,
    )

    @Serializable
    data class Budget(
        val name: String, val period: String,
        @SerialName("budget_paise") val budgetPaise: Long,
        @SerialName("actual_paise") val actualPaise: Long,
        val state: String,
    )

    @Serializable
    data class Reminder(
        val id: String, val kind: String, val title: String,
        @SerialName("due_date") val dueDate: String,
        @SerialName("amount_paise") val amountPaise: Long? = null,
    )

    @Serializable
    data class InboxStatus(
        val uuid: String, val status: String,
        val number: String? = null, val reason: String? = null,
    )

    @Serializable
    data class AccountSpend(
        val period: String, val code: String, val name: String,
        @SerialName("amount_paise") val amountPaise: Long,
    )

    // What the screens show

    val leftPaise: Long get() = month.incomePaise - month.expensePaise

    /** Share of income already spent, 0..1. */
    val spentFraction: Double
        get() {
            if (month.incomePaise <= 0) return if (month.expensePaise > 0) 1.0 else 0.0
            return min(1.0, max(0.0, month.expensePaise.toDouble() / month.incomePaise.toDouble()))
        }

    /**
     * What is left, spread over the days remaining in the month, today included.
     * Null once the month has rolled over since the last sync.
     */
    fun perDayPaise(now: Instant, zone: ZoneId = ZoneId.systemDefault()): Long? {
        val today = now.atZone(zone).toLocalDate()
        if (!today.toString().startsWith(month.period)) return null
        return max(0, leftPaise) / (today.lengthOfMonth() - today.dayOfMonth + 1)
    }

    /** Cash or bank total; a credit balance counts against it. */
    fun total(kind: String): Long {
        val codes = accounts.filter { it.kind == kind }.map { it.code }.toSet()
        return balances.filter { it.code in codes }
            .sumOf { if (it.side == "Cr") -it.balancePaise else it.balancePaise }
    }

    /** Most used first, then by name. */
    val expenseAccounts: List<Account> get() = sorted { it.kind == "expense" }
    val paidFromAccounts: List<Account> get() = sorted { it.kind == "cash" || it.kind == "bank" }

    private fun sorted(include: (Account) -> Boolean) =
        accounts.filter(include).sortedWith(compareByDescending<Account> { it.uses }.thenBy { it.name })

    val attention: List<Budget>
        get() = budgets.filter { it.state != "ok" }.sortedBy { if (it.state == "over") 0 else 1 }

    val dueSorted: List<Reminder>
        get() = reminders.sortedWith(compareBy<Reminder> { it.dueDate }.thenBy { it.id })

    companion object {
        fun decode(data: ByteArray): Snapshot = OstraJson.decodeFromString(serializer(), data.decodeToString())
    }
}
