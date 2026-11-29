package app.ostra.core

import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable
import java.time.Instant
import java.time.ZoneId
import java.time.temporal.ChronoUnit
import java.util.UUID

/**
 * One entry the phone writes: the body of `POST /v1/entries` (docs/SPEC.md §3).
 * Fields are declared in key order so the JSON matches the iPhone's sorted keys byte for byte.
 */
@Serializable
data class Entry(
    @SerialName("created_at") val createdAt: String,
    @SerialName("device_id") val deviceId: String,
    val kind: Kind,
    val payload: Payload,
    @SerialName("schema_version") val schemaVersion: Int = 1,
    val uuid: String,
) {
    @Serializable
    enum class Kind {
        @SerialName("expense") EXPENSE,
        @SerialName("income") INCOME,
        @SerialName("transfer") TRANSFER,
        @SerialName("note") NOTE,
    }

    @Serializable
    enum class Mode(val label: String) {
        @SerialName("cash") CASH("Cash"),
        @SerialName("upi") UPI("UPI"),
        @SerialName("card") CARD("Card"),
        @SerialName("bank") BANK("Bank"),
    }

    @Serializable
    data class Payload(
        @SerialName("account_code") val accountCode: String,
        @SerialName("amount_paise") val amountPaise: Long,
        val date: String,
        val narration: String,
        @SerialName("paid_from_code") val paidFromCode: String,
        @SerialName("payment_mode") val paymentMode: Mode,
        val ref: String,
    )

    fun json(): ByteArray = OstraJson.encodeToString(serializer(), this).encodeToByteArray()

    companion object {
        fun expense(
            amountPaise: Long, accountCode: String, paidFromCode: String, mode: Mode, narration: String,
            deviceId: String, now: Instant = Instant.now(), zone: ZoneId = ZoneId.systemDefault(),
            uuid: UUID = UUID.randomUUID(),
        ) = Entry(
            createdAt = now.truncatedTo(ChronoUnit.SECONDS).toString(),
            deviceId = deviceId,
            kind = Kind.EXPENSE,
            payload = Payload(
                accountCode = accountCode, amountPaise = amountPaise, date = Day.string(now, zone),
                narration = narration, paidFromCode = paidFromCode, paymentMode = mode, ref = "",
            ),
            uuid = uuid.toString().lowercase(),
        )
    }
}
