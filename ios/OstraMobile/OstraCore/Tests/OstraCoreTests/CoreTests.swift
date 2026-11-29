import XCTest
@testable import OstraCore

final class CoreTests: XCTestCase {
    let ist: Calendar = {
        var c = Calendar(identifier: .gregorian)
        c.timeZone = TimeZone(identifier: "Asia/Kolkata")!
        return c
    }()

    func date(_ s: String) -> Date { ISO8601DateFormatter().date(from: s)! }

    func testIndianGrouping() {
        XCTAssertEqual(Money.format(12_345_600), "₹1,23,456.00")
        XCTAssertEqual(Money.format(1_234_567_800), "₹1,23,45,678.00")
        XCTAssertEqual(Money.format(5), "₹0.05")
        XCTAssertEqual(Money.format(-100_050), "-₹1,000.50")
        XCTAssertEqual(Money.format(1_089_667, decimals: false), "₹10,897")
        XCTAssertEqual(Money.format(-20, decimals: false), "₹0")
    }

    func testKeypad() {
        var a = AmountInput()
        for k in ["0", "4", "5", "0", ".", "5", ".", "0", "9"] { a.press(k) }
        XCTAssertEqual(a.paise, 45050)
        XCTAssertEqual(a.display, "₹450.50")
        a.press("⌫"); a.press("⌫")
        XCTAssertEqual(a.display, "₹450.")
        XCTAssertEqual(a.paise, 45000)
    }

    func testTypedAmount() {
        XCTAssertEqual(AmountInput(typed: "0450,505").paise, 45050)
        XCTAssertEqual(AmountInput(typed: "12a.3.4").text, "12.34")
        XCTAssertEqual(AmountInput(typed: "123456789").text, "1234567")
    }

    func testEntryJSONMatchesSpec() throws {
        // 22:38 UTC is already the next day in India.
        let entry = Entry.expense(amountPaise: 45000, accountCode: "5102", paidFromCode: "1001", mode: .upi,
                                  narration: "Vegetables", deviceId: "phone-1", now: date("2026-11-25T22:38:26Z"),
                                  calendar: ist, uuid: UUID(uuidString: "6F1C2A9E-3B7D-4E1A-9C55-0D2F8E7A1B34")!)
        XCTAssertEqual(String(decoding: try entry.json(), as: UTF8.self),
            #"{"created_at":"2026-11-25T22:38:26Z","device_id":"phone-1","kind":"expense","payload":{"account_code":"5102","amount_paise":45000,"date":"2026-11-26","narration":"Vegetables","paid_from_code":"1001","payment_mode":"upi","ref":""},"schema_version":1,"uuid":"6f1c2a9e-3b7d-4e1a-9c55-0d2f8e7a1b34"}"#)
    }

    let snapshotJSON = """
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

    func testSnapshotParsingAndDerivedValues() throws {
        let s = try Snapshot.decode(Data(snapshotJSON.utf8))
        XCTAssertNil(s.history)
        XCTAssertEqual(s.leftPaise, 3_269_000)
        XCTAssertEqual(s.perDayPaise(now: date("2026-11-28T06:00:00Z"), calendar: ist), 1_089_666)
        XCTAssertNil(s.perDayPaise(now: date("2026-12-02T06:00:00Z"), calendar: ist))
        XCTAssertEqual(s.total(kind: "cash"), 1_234_500)
        XCTAssertEqual(s.total(kind: "bank"), -100)
        XCTAssertEqual(s.expenseAccounts.map(\.code), ["5103", "5102"])
        XCTAssertEqual(s.paidFromAccounts.map(\.code), ["1002", "1001"])
        XCTAssertEqual(s.attention.map(\.name), ["Groceries", "Fuel"])
        XCTAssertEqual(s.dueSorted.first?.title, "Licence")
        XCTAssertEqual(s.inboxStatus.first?.number, "PMT/2026-27/00042")
    }

    func testNotificationIdsDatesAndRemoval() throws {
        let s = try Snapshot.decode(Data(snapshotJSON.utf8))
        // 08:00 IST on 26 Nov: the licence is due today, its 3-days-before time has passed.
        let planned = ReminderPlan.notifications(for: s.reminders, now: date("2026-11-26T02:30:00Z"), calendar: ist)
        XCTAssertEqual(planned.map(\.id), ["ostra.due.Reminder:1:2026-11-26.due",
                                           "ostra.due.EMI:3:2026-12-05.before",
                                           "ostra.due.EMI:3:2026-12-05.due"])
        XCTAssertEqual(planned[1].fire.day, 2)
        XCTAssertEqual(planned[1].fire.month, 12)
        XCTAssertEqual(planned[1].fire.hour, 9)
        XCTAssertEqual(planned[1].fire.calendar?.identifier, .gregorian)
        XCTAssertEqual(ReminderPlan.stale(pending: ["ostra.due.Payment:9:2026-11-30.due", planned[0].id, "other"], planned: planned),
                       ["ostra.due.Payment:9:2026-11-30.due"])
    }

    func testNotificationCap() {
        let many = (0..<40).map {
            Snapshot.Reminder(id: "r\($0)", kind: "Reminder", title: "t", dueDate: "2027-01-10", amountPaise: nil)
        }
        let planned = ReminderPlan.notifications(for: many, now: date("2026-11-28T06:00:00Z"), calendar: ist)
        XCTAssertEqual(planned.count, 60)
    }

    func testDueGroups() {
        let items = [
            Snapshot.Reminder(id: "Receipt:2:2026-12-01", kind: "Receipt", title: "Rent in", dueDate: "2026-12-01", amountPaise: 1_500_000),
            Snapshot.Reminder(id: "EMI:3:2026-12-05", kind: "EMI", title: "Home loan", dueDate: "2026-12-05", amountPaise: 2_150_000),
            Snapshot.Reminder(id: "Card:1:2026-11-25", kind: "Card", title: "HDFC bill", dueDate: "2026-11-25", amountPaise: 2_431_000),
            Snapshot.Reminder(id: "Reminder:1:2026-11-28", kind: "Reminder", title: "Licence", dueDate: "2026-11-28", amountPaise: nil),
            Snapshot.Reminder(id: "Payment:4:2026-12-04", kind: "Payment", title: "Power", dueDate: "2026-12-04", amountPaise: 180_000),
            Snapshot.Reminder(id: "bad", kind: "Reminder", title: "No date", dueDate: "soon", amountPaise: nil),
        ]
        // 28 Nov, 18:05 in India.
        let groups = DueList.groups(items, now: date("2026-11-28T12:35:00Z"), calendar: ist)
        XCTAssertEqual(groups.map(\.title), ["Overdue", "This week", "Later"])
        XCTAssertEqual(groups[0].items.map(\.title), ["HDFC bill"])
        XCTAssertEqual(groups[1].items.map(\.title), ["Licence", "Rent in", "Power"])
        XCTAssertEqual(groups[1].outPaise, 180_000)
        XCTAssertEqual(groups[2].items.map(\.title), ["Home loan"])
        XCTAssertTrue(DueList.groups([], now: date("2026-11-28T12:35:00Z"), calendar: ist).isEmpty)
        XCTAssertEqual(DueList.label("Card"), "Card bill")
    }
}
