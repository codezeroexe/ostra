package app.ostra.mobile.data

import android.content.Context
import android.os.Build
import android.provider.Settings
import android.text.format.DateFormat
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.room.Room
import app.ostra.core.Entry
import app.ostra.core.PairingCode
import app.ostra.core.Snapshot
import app.ostra.core.SyncConnection
import app.ostra.core.SyncEngine
import app.ostra.core.SyncError
import app.ostra.core.SyncHost
import app.ostra.core.Texts
import app.ostra.core.Tone
import app.ostra.core.Waiting
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.util.Date
import java.util.UUID

/** One store for the process, as on the iPhone. */
object Graph {
    @Volatile private var store: Store? = null

    /** The first caller decides demo mode; the activity calls first when it is opened. */
    fun store(context: Context, demo: Boolean = false, onboarding: Boolean = false): Store =
        store ?: synchronized(this) {
            store ?: run {
                val app = context.applicationContext
                val db = if (demo) {
                    Room.inMemoryDatabaseBuilder(app, OstraDatabase::class.java).build()
                } else {
                    Room.databaseBuilder(app, OstraDatabase::class.java, "ostra.db").build()
                }
                Store(app, db, demo, onboarding).also { store = it }
            }
        }
}

/** The app's state and actions. Runs on the main thread; disk and network work move off it. */
class Store(private val context: Context, db: OstraDatabase, val demo: Boolean, startOnboarding: Boolean) {
    var snapshot by mutableStateOf<Snapshot?>(null)
        private set
    var syncedAt by mutableStateOf<Instant?>(null)
        private set
    var onboarded by mutableStateOf(false)
        private set
    var needsPairing by mutableStateOf(false)
        private set

    private val dao = db.outbox()
    private val prefs = context.getSharedPreferences("ostra", Context.MODE_PRIVATE)
    private val pairing = PairingStore(context)
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val engine = SyncEngine(Host())
    private val file = File(context.filesDir, "snapshot.json")

    /** Newest first, for the Home list. */
    val outbox: Flow<List<OutboxItem>> = dao.newestFirst()

    val zone: ZoneId get() = ZoneId.systemDefault()

    /** Fixed in demo mode so screenshots match the iPhone's. */
    fun now(): Instant = if (demo) Demo.now else Instant.now()
    fun today(): LocalDate = now().atZone(zone).toLocalDate()

    val deviceId: String by lazy {
        prefs.getString("deviceId", null) ?: ("android-" + UUID.randomUUID().toString().take(8)).also {
            prefs.edit().putString("deviceId", it).apply()
        }
    }

    init {
        onboarded = !startOnboarding && (demo || prefs.getBoolean("onboarded", false))
        if (demo) {
            snapshot = Demo.snapshot()
            syncedAt = Demo.now
            scope.launch { Demo.fill(dao) }
        } else if (file.exists()) {
            snapshot = runCatching { Snapshot.decode(file.readBytes()) }.getOrNull()
            syncedAt = prefs.getLong("syncedAt", 0).takeIf { it > 0 }?.let(Instant::ofEpochMilli)
        }
    }

    /** Lets a test run pair without a camera: adb shell am start ... --es pair '<QR text>' --es password '...' */
    suspend fun debugPair(text: String, password: String, add: Boolean) {
        val code = PairingCode.parse(text) ?: return
        runCatching {
            pair(code, password)
            finishOnboarding()
            if (add) {
                addExpense(45000, snapshot?.expenseAccounts?.firstOrNull(), snapshot?.paidFromAccounts?.firstOrNull(),
                    Entry.Mode.UPI, "Test vegetables")
            }
            sync()
        }.onFailure { android.util.Log.w("Ostra", "debug pair failed", it) }
    }

    // Text for the screens

    fun syncedText(): String {
        if (needsPairing) return "Pair again"
        val at = syncedAt ?: return "Not synced yet"
        val sameDay = at.atZone(zone).toLocalDate() == today()
        return "Synced " + if (sameDay) DateFormat.getTimeFormat(context).format(Date.from(at)) else Reminders.dayLabel(at.atZone(zone).toLocalDate())
    }

    fun dueIn(day: String): String = Texts.dueIn(day, today())

    fun status(item: OutboxItem): Pair<String, Tone> = Texts.status(item.state, item.reason, item.number)

    // Actions

    fun addExpense(amountPaise: Long, account: Snapshot.Account?, paidFrom: Snapshot.Account?, mode: Entry.Mode, note: String) {
        val entry = Entry.expense(amountPaise, account?.code ?: "", paidFrom?.code ?: "", mode, note, deviceId, now(), zone)
        val title = note.ifEmpty { account?.name ?: "Expense" }
        val item = OutboxItem(entry.uuid, entry.json(), now().toEpochMilli(), title, amountPaise)
        scope.launch {
            dao.insert(item)
            sync()
        }
    }

    /** What the computer lists this phone as. */
    val deviceName: String
        get() = Settings.Global.getString(context.contentResolver, Settings.Global.DEVICE_NAME) ?: Build.MODEL

    /** Whether the app has asked for the notification permission yet (Android 13 and later only ask once or twice). */
    var askedNotifications: Boolean
        get() = prefs.getBoolean("asked_notifications", false)
        set(value) = prefs.edit().putBoolean("asked_notifications", value).apply()

    suspend fun pair(code: PairingCode, password: String) {
        pairing.save(SyncClient.pair(context, code, password, deviceId, deviceName))
        needsPairing = false
    }

    fun finishOnboarding() {
        prefs.edit().putBoolean("onboarded", true).apply()
        onboarded = true
        scope.launch { sync() }
    }

    fun restartOnboarding() {
        onboarded = false
    }

    /** One shot: send what is waiting, fetch the snapshot, stop. */
    suspend fun sync() {
        if (demo) return
        engine.sync()
    }

    private suspend fun apply(data: ByteArray) {
        val new = Snapshot.decode(data)
        withContext(Dispatchers.IO) {
            val temp = File(file.path + ".tmp")
            temp.writeBytes(data)
            if (!temp.renameTo(file)) throw SyncError.Failed("Could not save the snapshot.")
        }
        for (status in new.inboxStatus) {
            dao.setNumber(status.uuid, status.number)
            if (status.status == "rejected") dao.mark(status.uuid, "rejected", status.reason)
        }
        snapshot = new
        syncedAt = Instant.now()
        prefs.edit().putLong("syncedAt", System.currentTimeMillis()).apply()
        // Awaited, so a background run does not end before the reminders are in place.
        Reminders.replace(context, new.reminders)
    }

    private inner class Host : SyncHost {
        override fun paired() = !demo && pairing.load() != null

        override suspend fun connect(): Pair<SyncConnection, ByteArray?> =
            SyncClient.connect(context, pairing.load() ?: throw SyncError.NotFound)

        override suspend fun waiting() = dao.waiting().map { Waiting(it.uuid, it.json) }

        override suspend fun mark(uuid: String, rejected: String?) =
            dao.mark(uuid, if (rejected == null) "sent" else "rejected", rejected)

        override suspend fun apply(snapshot: ByteArray) = this@Store.apply(snapshot)

        override fun needsPairing(value: Boolean) {
            needsPairing = value
        }
    }
}
