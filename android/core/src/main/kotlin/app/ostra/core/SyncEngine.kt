package app.ostra.core

/** An open connection to the computer for one sync. */
interface SyncConnection {
    /** Null when the computer has it, else why it rejected it. */
    suspend fun send(entry: ByteArray): String?
    suspend fun snapshot(): ByteArray
    fun close()
}

/** An entry still waiting to be sent, oldest first. */
data class Waiting(val uuid: String, val json: ByteArray)

/** What the engine needs from the app: storage, the network and the screens. */
interface SyncHost {
    fun paired(): Boolean

    /** The first address that answers, and the snapshot it answered with (null unless 200). */
    suspend fun connect(): Pair<SyncConnection, ByteArray?>
    suspend fun waiting(): List<Waiting>
    suspend fun mark(uuid: String, rejected: String?)
    suspend fun apply(snapshot: ByteArray)
    fun needsPairing(value: Boolean)
}

/** One shot: send what is waiting, fetch the snapshot, stop. The same steps as the iPhone app. */
class SyncEngine(private val host: SyncHost) {
    private val lock = Any()
    private var syncing = false
    private var again = false

    suspend fun sync() {
        if (!host.paired()) return
        // An entry saved while a sync is running gets its own pass afterwards.
        synchronized(lock) {
            if (syncing) { again = true; return }
            syncing = true
        }
        try {
            do {
                synchronized(lock) { again = false }
                if (!pass()) return
            } while (synchronized(lock) { again })
        } finally {
            synchronized(lock) { syncing = false }
        }
    }

    /** False when the sync should stop. */
    private suspend fun pass(): Boolean {
        // Checked each pass: the phone may have been paired again meanwhile.
        if (!host.paired()) return false
        try {
            val (client, probed) = host.connect()
            try {
                val waiting = host.waiting()
                for (item in waiting) {
                    try {
                        host.mark(item.uuid, client.send(item.json))
                    } catch (e: SyncError.Failed) {
                        continue // one entry the computer cannot take must not hold back the rest
                    }
                }
                // Ask again only if something was sent since the probe.
                host.apply(if (waiting.isEmpty() && probed != null) probed else client.snapshot())
                host.needsPairing(false)
            } finally {
                client.close()
            }
        } catch (e: SyncError.Unpaired) {
            host.needsPairing(true)
            return false
        } catch (e: kotlinx.coroutines.CancellationException) {
            throw e
        } catch (e: Exception) {
            return false // not at home or the computer is off: entries stay waiting
        }
        return true
    }
}
