package app.ostra.mobile.data

import app.ostra.core.Snapshot
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.addJsonObject
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
import java.time.LocalDateTime
import java.time.ZoneId

/** Sample data for `--ez demo true`, the same figures as the iPhone's -demo. Never sent anywhere. */
object Demo {
    val now = LocalDateTime.of(2026, 11, 28, 18, 5).atZone(ZoneId.systemDefault()).toInstant()

    fun snapshot(): Snapshot? {
        val months = listOf(Triple(6, 80000, 58000), Triple(7, 80000, 61000), Triple(8, 92000, 55000),
            Triple(9, 80000, 63000), Triple(10, 82000, 56510), Triple(11, 85000, 52310))
        fun month(m: Triple<Int, Int, Int>) = buildJsonObject {
            put("period", "2026-%02d".format(m.first))
            put("income_paise", m.second * 100L)
            put("expense_paise", m.third * 100L)
        }
        val accounts = listOf(Triple("5102", "Groceries", "expense") to 40, Triple("5103", "Fuel", "expense") to 25,
            Triple("5104", "Medicine", "expense") to 12, Triple("5201", "Loan interest", "expense") to 6,
            Triple("1001", "Cash in hand", "cash") to 30, Triple("1002", "SBI savings", "bank") to 20)
        val spend = listOf(Triple("5102", "Groceries", 17800 to 16650), Triple("5201", "Loan interest", 12550 to 12900),
            Triple("5103", "Fuel", 8900 to 9400), Triple("5104", "Medicine", 5750 to 6100),
            Triple("5105", "Power", 4000 to 6200), Triple("5106", "Phone", 3310 to 5260))
        val json = buildJsonObject {
            put("schema_version", 1)
            put("generated_at", "2026-11-28T12:35:00Z")
            put("fy", "2026-27")
            put("accounts", buildJsonArray {
                for ((a, uses) in accounts) addJsonObject {
                    put("code", a.first); put("name", a.second); put("group", ""); put("nature", "Dr")
                    put("kind", a.third); put("uses", uses)
                }
            })
            put("balances", buildJsonArray {
                addJsonObject { put("code", "1001"); put("name", "Cash in hand"); put("balance_paise", 1_234_500); put("side", "Dr") }
                addJsonObject { put("code", "1002"); put("name", "SBI savings"); put("balance_paise", 12_345_600); put("side", "Dr") }
            })
            put("month", month(months.last()))
            put("budgets", buildJsonArray {
                addJsonObject { put("name", "Groceries"); put("period", "month"); put("budget_paise", 1_720_000); put("actual_paise", 1_780_000); put("state", "over") }
                addJsonObject { put("name", "Fuel"); put("period", "month"); put("budget_paise", 1_034_000); put("actual_paise", 890_000); put("state", "near") }
            })
            put("reminders", buildJsonArray {
                addJsonObject {
                    put("id", "EMI:3:2026-12-05"); put("kind", "EMI"); put("title", "Home loan EMI")
                    put("due_date", "2026-12-05"); put("amount_paise", 2_345_600)
                }
                listOf(
                    listOf("Card:1:2026-11-25", "Card", "HDFC Regalia bill", "2026-11-25", 2_431_000L),
                    listOf("Reminder:2:2026-11-30", "Reminder", "Renew car insurance", "2026-11-30", 1_420_000L),
                    listOf("Payment:4:2026-12-01", "Payment", "Electricity", "2026-12-01", 180_000L),
                    listOf("Receipt:5:2026-12-01", "Receipt", "Pension", "2026-12-01", 4_200_000L),
                    listOf("Reminder:3:2026-12-20", "Reminder", "Renew driving licence", "2026-12-20", null),
                ).forEach { (id, kind, title, due, amount) ->
                    addJsonObject {
                        put("id", id as String); put("kind", kind as String); put("title", title as String)
                        put("due_date", due as String)
                        if (amount != null) put("amount_paise", amount as Long)
                    }
                }
            })
            put("inbox_status", JsonArray(emptyList()))
            put("history", JsonArray(months.map(::month)))
            put("expense_by_account", JsonArray(spend.flatMap { (code, name, amounts) ->
                listOf("2026-11" to amounts.first, "2026-10" to amounts.second).map { (period, rupees) ->
                    JsonObject(mapOf("period" to JsonPrimitive(period), "code" to JsonPrimitive(code),
                        "name" to JsonPrimitive(name), "amount_paise" to JsonPrimitive(rupees * 100L)))
                }
            }))
        }
        return runCatching { Snapshot.decode(json.toString().encodeToByteArray()) }.getOrNull()
    }

    suspend fun fill(dao: OutboxDao) {
        val at = now.toEpochMilli()
        dao.insert(OutboxItem("demo-1", ByteArray(0), at, "Vegetables", 45000))
        dao.insert(OutboxItem("demo-2", ByteArray(0), at - 3_600_000, "Petrol", 100_000, state = "sent", number = "PMT/2026-27/00042"))
    }
}
