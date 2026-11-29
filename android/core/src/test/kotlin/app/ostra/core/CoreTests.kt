package app.ostra.core

import kotlinx.coroutines.test.runTest
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.util.Locale
import java.util.UUID
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertNull
import kotlin.test.assertTrue

/** The iPhone's OstraCore tests, ported one for one, plus the Android-only pieces. */
class CoreTests {
    private val ist = ZoneId.of("Asia/Kolkata")
    private fun date(s: String) = Instant.parse(s)
    private val label = { d: LocalDate -> shortDay(d, Locale.ENGLISH) }

    @Test fun indianGrouping() {
        assertEquals("₹1,23,456.00", Money.format(12_345_600))
        assertEquals("₹1,23,45,678.00", Money.format(1_234_567_800))
        assertEquals("₹0.05", Money.format(5))
        assertEquals("-₹1,000.50", Money.format(-100_050))
        assertEquals("₹10,897", Money.format(1_089_667, decimals = false))
        assertEquals("₹0", Money.format(-20, decimals = false))
    }

    @Test fun keypad() {
        val a = AmountInput()
        for (k in listOf("0", "4", "5", "0", ".", "5", ".", "0", "9")) a.press(k)
        assertEquals(45050, a.paise)
        assertEquals("₹450.50", a.display)
        a.press("⌫"); a.press("⌫")
        assertEquals("₹450.", a.display)
        assertEquals(45000, a.paise)
    }

    @Test fun typedAmount() {
        assertEquals(45050, AmountInput("0450,505").paise)
        assertEquals("12.34", AmountInput("12a.3.4").text)
        assertEquals("1234567", AmountInput("123456789").text)
    }

    @Test fun entryJsonMatchesSpec() {
        // 22:38 UTC is already the next day in India.
        val entry = Entry.expense(
            amountPaise = 45000, accountCode = "5102", paidFromCode = "1001", mode = Entry.Mode.UPI,
            narration = "Vegetables", deviceId = "phone-1", now = date("2026-11-25T22:38:26Z"), zone = ist,
            uuid = UUID.fromString("6F1C2A9E-3B7D-4E1A-9C55-0D2F8E7A1B34"),
        )
        assertEquals(
            """{"created_at":"2026-11-25T22:38:26Z","device_id":"phone-1","kind":"expense","payload":{"account_code":"5102","amount_paise":45000,"date":"2026-11-26","narration":"Vegetables","paid_from_code":"1001","payment_mode":"upi","ref":""},"schema_version":1,"uuid":"6f1c2a9e-3b7d-4e1a-9c55-0d2f8e7a1b34"}""",
            entry.json().decodeToString(),
        )
    }

    private val snapshotJson = """
    {"schema_version":1,"generated_at":"2026-11-25T17:00:00Z","fy":"2026-27",
     "accounts":[{"code":"5102","name":"Groceries","group":"Household","nature":"Dr","kind":"expense","uses":12},
                 {"code":"5103","name":"Fuel","group":"Household","nature":"Dr","kind":"expense","uses":30},
                 {"code":"1001","name":"Cash in hand","group":"Cash and bank","nature":"Dr","kind":"cash","uses":3},
                 {"code":"1002","name":"SBI","group":"Cash and bank","nature":"Dr","kind":"bank","uses":9}],
     "balances":[{"code":"1001","name":"Cash in hand","balance_paise":1234500,"side":"Dr"},
                 {"code":"1002","name":"SBI","balance_paise":100,"side":"Cr"}],
     "month":{"period":"2026-11","income_paise":8500000,"expense_paise":5231000},
     "budgets":[{"name":"Fuel","period":"month","budget_paise":100,"actual_paise":86,"state":"near"},
                {"name":"Groceries","period":"month","budget_paise":100,"actual_paise":160,"state":"over"},
                {"name":"Rent","period":"month","budget_paise":100,"actual_paise":1,"state":"ok"}],
     "reminders":[{"id":"EMI:3:2026-12-05","kind":"EMI","title":"Home loan","due_date":"2026-12-05","amount_paise":2345600},
                  {"id":"Reminder:1:2026-11-26","kind":"Reminder","title":"Licence","due_date":"2026-11-26","amount_paise":null}],
     "inbox_status":[{"uuid":"a","status":"posted","number":"PMT/2026-27/00042"}]}
    """

    private fun snapshot() = Snapshot.decode(snapshotJson.encodeToByteArray())

    @Test fun snapshotParsingAndDerivedValues() {
        val s = snapshot()
        assertNull(s.history)
        assertEquals(3_269_000, s.leftPaise)
        assertEquals(1_089_666, s.perDayPaise(date("2026-11-28T06:00:00Z"), ist))
        assertNull(s.perDayPaise(date("2026-12-02T06:00:00Z"), ist))
        assertEquals(1_234_500, s.total("cash"))
        assertEquals(-100, s.total("bank"))
        assertEquals(listOf("5103", "5102"), s.expenseAccounts.map { it.code })
        assertEquals(listOf("1002", "1001"), s.paidFromAccounts.map { it.code })
        assertEquals(listOf("Groceries", "Fuel"), s.attention.map { it.name })
        assertEquals("Licence", s.dueSorted.first().title)
        assertEquals("PMT/2026-27/00042", s.inboxStatus.first().number)
    }

    @Test fun notificationIdsDatesAndRemoval() {
        val s = snapshot()
        // 08:00 IST on 26 Nov: the licence is due today, its 3-days-before time has passed.
        val planned = ReminderPlan.notifications(s.reminders, date("2026-11-26T02:30:00Z"), ist, label)
        assertEquals(
            listOf("ostra.due.Reminder:1:2026-11-26.due", "ostra.due.EMI:3:2026-12-05.before", "ostra.due.EMI:3:2026-12-05.due"),
            planned.map { it.id },
        )
        assertEquals(2, planned[1].fire.dayOfMonth)
        assertEquals(12, planned[1].fire.monthValue)
        assertEquals(9, planned[1].fire.hour)
        assertEquals("Home loan due in 3 days", planned[1].title)
        assertEquals("₹23,456.00, 5 Dec", planned[1].body)
        assertEquals("Licence due today", planned[0].title)
        assertEquals("26 Nov", planned[0].body)
        assertEquals(
            listOf("ostra.due.Payment:9:2026-11-30.due"),
            ReminderPlan.stale(listOf("ostra.due.Payment:9:2026-11-30.due", planned[0].id, "other"), planned),
        )
    }

    @Test fun notificationCap() {
        val many = (0 until 40).map { Snapshot.Reminder("r$it", "Reminder", "t", "2027-01-10", null) }
        assertEquals(60, ReminderPlan.notifications(many, date("2026-11-28T06:00:00Z"), ist, label).size)
    }

    // Android-only: logic the iPhone keeps in its views, moved here so it can be tested.

    @Test fun dueInAndStatus() {
        val today = LocalDate.of(2026, 11, 28)
        assertEquals("overdue", Texts.dueIn("2026-11-27", today))
        assertEquals("today", Texts.dueIn("2026-11-28", today))
        assertEquals("tomorrow", Texts.dueIn("2026-11-29", today))
        assertEquals("in 7 days", Texts.dueIn("2026-12-05", today))
        assertEquals("PMT/2026-27/00042" to Tone.POSITIVE, Texts.status("sent", null, "PMT/2026-27/00042"))
        assertEquals("Rejected: no reason given" to Tone.NEGATIVE, Texts.status("rejected", null, null))
        assertEquals("Received" to Tone.MUTED, Texts.status("sent", null, null))
        assertEquals("Waiting" to Tone.WARNING, Texts.status("waiting", null, null))
        val rows = (0 until 14).map { if (it == 12) "waiting" to it else "sent" to it }
        assertEquals((0 until 10).toList() + 12, Texts.shown(rows) { it.first }.map { it.second })
    }

    private val demoJson = """
    {"schema_version":1,"generated_at":"2026-11-28T12:35:00Z","fy":"2026-27","accounts":[],"balances":[],
     "month":{"period":"2026-11","income_paise":8500000,"expense_paise":5231000},"budgets":[],"reminders":[],"inbox_status":[],
     "history":[{"period":"2026-06","income_paise":8000000,"expense_paise":5800000},
                {"period":"2026-10","income_paise":8200000,"expense_paise":5651000},
                {"period":"2026-11","income_paise":8500000,"expense_paise":5231000}],
     "expense_by_account":[
       {"period":"2026-11","code":"5102","name":"Groceries","amount_paise":1780000},{"period":"2026-10","code":"5102","name":"Groceries","amount_paise":1665000},
       {"period":"2026-11","code":"5201","name":"Loan interest","amount_paise":1255000},{"period":"2026-10","code":"5201","name":"Loan interest","amount_paise":1290000},
       {"period":"2026-11","code":"5103","name":"Fuel","amount_paise":890000},
       {"period":"2026-11","code":"5104","name":"Medicine","amount_paise":575000},
       {"period":"2026-11","code":"5105","name":"Power","amount_paise":400000},
       {"period":"2026-11","code":"5106","name":"Phone","amount_paise":331000},
       {"period":"2026-11","code":"5107","name":"Nothing","amount_paise":0}]}
    """

    @Test fun insights() {
        val s = Snapshot.decode(demoJson.encodeToByteArray())
        assertEquals(3, Insights.months(s).size)
        val slices = Insights.slices(s)
        assertEquals(listOf("Groceries", "Loan interest", "Fuel", "Medicine", "Everything else"), slices.map { it.name })
        assertEquals(731_000, slices.last().paise)
        assertEquals(4, slices.last().color)
        assertEquals("Groceries", Insights.sliceAt(slices, 1.0)?.name)
        assertEquals("Loan interest", Insights.sliceAt(slices, 1_780_001.0)?.name)
        assertEquals(34, Insights.percentOf(slices[0], slices))
        val c = Insights.compared(s)!!
        assertEquals(-420_000, c.difference)
        assertEquals(7, c.percent)
        // Fuel had no October row, so all of it counts as a rise.
        assertEquals("Fuel" to 890_000L, c.rise)
        assertEquals(38, Insights.rate(s.month))
        assertEquals(32, Insights.averageRate(Insights.months(s)))  // 28, 31 and 38
        assertNull(Insights.rate(Snapshot.Month("2026-12", 0, 10)))
        assertEquals("cart", Insights.iconKey("Groceries"))
        assertEquals("tag", Insights.iconKey("Gifts"))
    }

    @Test fun pairingCodeAndProtocol() {
        val code = PairingCode.parse(
            """{"v":1,"server_id":"s","name":"PC","hosts":["192.168.1.5"],"port":8443,"cert_sha256":"ab","pair_code":"123456","extra":1}""",
        )!!
        assertEquals("123456", code.pairCode)
        assertNull(PairingCode.parse("""{"v":2,"server_id":"s","name":"PC","hosts":[],"port":1,"cert_sha256":"","pair_code":""}"""))
        assertNull(PairingCode.parse("not json"))
        assertEquals("https://192.168.1.5:8443", Protocol.url("192.168.1.5", 8443))
        assertEquals("https://[fe80::1%25en0]:8443", Protocol.url("fe80::1%en0", 8443))
        assertEquals("tok", Protocol.pairResult(200, """{"token":"tok"}""".encodeToByteArray()))
        assertEquals("Wrong password.", assertFailsWith<SyncError.Failed> { Protocol.pairResult(403, ByteArray(0)) }.message)
        assertNull(Protocol.sendResult(200, """{"status":"duplicate"}""".encodeToByteArray()))
        assertFailsWith<SyncError.Failed> { Protocol.sendResult(200, """{"status":"ok"}""".encodeToByteArray()) }
        assertEquals("bad account", Protocol.sendResult(422, """{"reason":"bad account"}""".encodeToByteArray()))
        assertFailsWith<SyncError.Unpaired> { Protocol.sendResult(401, ByteArray(0)) }
        val p = Pairing("s", listOf("h"), 1, "ab", "tok")
        assertEquals(p, Pairing.decode(p.encode()))
    }

    private class FakeHost(var waitingItems: MutableList<Waiting>, val reject: Set<String> = emptySet(), val failing: Set<String> = emptySet()) : SyncHost {
        val marked = mutableListOf<Pair<String, String?>>()
        val applied = mutableListOf<String>()
        var snapshotsAsked = 0
        var pairing: Boolean? = null
        var unpaired = false
        override fun paired() = true
        override suspend fun connect(): Pair<SyncConnection, ByteArray?> {
            if (unpaired) throw SyncError.Unpaired
            return object : SyncConnection {
                override suspend fun send(entry: ByteArray): String? {
                    val uuid = entry.decodeToString()
                    if (uuid in failing) throw SyncError.Failed("no")
                    return if (uuid in reject) "bad" else null
                }
                override suspend fun snapshot(): ByteArray { snapshotsAsked++; return "fresh".encodeToByteArray() }
                override fun close() {}
            } to "probe".encodeToByteArray()
        }
        override suspend fun waiting() = waitingItems.toList()
        override suspend fun mark(uuid: String, rejected: String?) { marked += uuid to rejected; waitingItems.removeAll { it.uuid == uuid } }
        override suspend fun apply(snapshot: ByteArray) { applied += snapshot.decodeToString() }
        override fun needsPairing(value: Boolean) { pairing = value }
    }


    @Test fun dueGroups() {
        fun r(id: String, kind: String, title: String, due: String, amount: Long?) = Snapshot.Reminder(id, kind, title, due, amount)
        val items = listOf(
            r("Receipt:2:2026-12-01", "Receipt", "Rent in", "2026-12-01", 1_500_000),
            r("EMI:3:2026-12-05", "EMI", "Home loan", "2026-12-05", 2_150_000),
            r("Card:1:2026-11-25", "Card", "HDFC bill", "2026-11-25", 2_431_000),
            r("Reminder:1:2026-11-28", "Reminder", "Licence", "2026-11-28", null),
            r("Payment:4:2026-12-04", "Payment", "Power", "2026-12-04", 180_000),
            r("bad", "Reminder", "No date", "soon", null),
        )
        // 28 Nov, 18:05 in India.
        val today = date("2026-11-28T12:35:00Z").atZone(ist).toLocalDate()
        val groups = DueList.groups(items, today)
        assertEquals(listOf("Overdue", "This week", "Later"), groups.map { it.title })
        assertEquals(listOf("HDFC bill"), groups[0].items.map { it.title })
        assertEquals(listOf("Licence", "Rent in", "Power"), groups[1].items.map { it.title })
        assertEquals(180_000, groups[1].outPaise)
        assertEquals(listOf("Home loan"), groups[2].items.map { it.title })
        assertTrue(DueList.groups(emptyList(), today).isEmpty())
        assertEquals("Card bill", DueList.label("Card"))
    }

    @Test fun syncSendsThenFetches() = runTest {
        val host = FakeHost(mutableListOf(Waiting("a", "a".encodeToByteArray()), Waiting("b", "b".encodeToByteArray()), Waiting("c", "c".encodeToByteArray())),
            reject = setOf("b"), failing = setOf("c"))
        SyncEngine(host).sync()
        assertEquals(listOf("a" to null, "b" to "bad"), host.marked)
        assertEquals(listOf("fresh"), host.applied)
        assertEquals(false, host.pairing)
    }

    @Test fun syncReusesProbeWhenNothingWaits() = runTest {
        val host = FakeHost(mutableListOf())
        SyncEngine(host).sync()
        assertEquals(listOf("probe"), host.applied)
        assertEquals(0, host.snapshotsAsked)
    }

    @Test fun syncUnpaired() = runTest {
        val host = FakeHost(mutableListOf()).apply { unpaired = true }
        SyncEngine(host).sync()
        assertEquals(true, host.pairing)
        assertTrue(host.applied.isEmpty())
    }
}
