package app.ostra.core

import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive

/** The QR code shown by the computer (docs/SPEC.md §4). */
@Serializable
data class PairingCode(
    val v: Int,
    @SerialName("server_id") val serverId: String,
    val name: String,
    val hosts: List<String>,
    val port: Int,
    @SerialName("cert_sha256") val certSha256: String,
    @SerialName("pair_code") val pairCode: String,
) {
    companion object {
        fun parse(text: String): PairingCode? =
            runCatching { OstraJson.decodeFromString(serializer(), text) }.getOrNull()?.takeIf { it.v == 1 }
    }
}

/** What is kept after pairing, encrypted on the phone. */
@Serializable
data class Pairing(
    val serverId: String,
    val hosts: List<String>,
    val port: Int,
    val certSha256: String,
    val token: String,
) {
    fun encode(): String = OstraJson.encodeToString(serializer(), this)

    companion object {
        fun decode(text: String): Pairing? = runCatching { OstraJson.decodeFromString(serializer(), text) }.getOrNull()
    }
}

sealed class SyncError(message: String) : Exception(message) {
    data object Unpaired : SyncError("Pair the phone again.")
    data object NotFound : SyncError("Could not reach the computer. Is Ostra open, and are both on the same Wi-Fi?")
    class Failed(text: String) : SyncError(text)
}

/** The wire rules of the phone-to-computer API, kept apart from the HTTP client so they can be tested. */
object Protocol {
    fun url(host: String, port: Int): String =
        if (host.contains(":")) "https://[${host.replace("%", "%25")}]:$port" else "https://$host:$port"

    fun pairBody(code: PairingCode, password: String, deviceId: String, deviceName: String): ByteArray =
        JsonObject(
            mapOf(
                "pair_code" to JsonPrimitive(code.pairCode), "password" to JsonPrimitive(password),
                "device_id" to JsonPrimitive(deviceId), "device_name" to JsonPrimitive(deviceName),
            ),
        ).toString().encodeToByteArray()

    /** The token from a pairing answer, or the reason it failed. */
    fun pairResult(status: Int, body: ByteArray): String = when (status) {
        200 -> field(body, "token") ?: throw SyncError.Failed("The computer sent an unexpected answer.")
        403 -> throw SyncError.Failed("Wrong password.")
        410 -> throw SyncError.Failed("That code was used or has expired. Show a new one on the computer.")
        else -> throw SyncError.Failed("The computer answered $status.")
    }

    /** Null when the computer has the entry, else why it rejected it. */
    fun sendResult(status: Int, body: ByteArray): String? = when (status) {
        200 -> {
            // Sent means the computer said so, not merely that something answered 200.
            val answer = field(body, "status")
            if (answer != "received" && answer != "duplicate") throw SyncError.Failed("The computer sent an unexpected answer.")
            null
        }
        422 -> field(body, "reason") ?: "no reason given"
        401 -> throw SyncError.Unpaired
        else -> throw SyncError.Failed("The computer answered $status.")
    }

    fun snapshotResult(status: Int, body: ByteArray): ByteArray = when (status) {
        200 -> body
        401 -> throw SyncError.Unpaired
        else -> throw SyncError.Failed("The computer answered $status.")
    }

    private fun field(body: ByteArray, name: String): String? = runCatching {
        OstraJson.parseToJsonElement(body.decodeToString()).jsonObject[name]?.jsonPrimitive?.contentOrNull
    }.getOrNull()
}
