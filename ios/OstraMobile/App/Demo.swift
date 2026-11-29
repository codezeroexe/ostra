import SwiftData
import Foundation
import OstraCore

/// Sample data for `-demo`, the same figures as the mock-up. Never sent anywhere.
enum Demo {
    static let now = Calendar.current.date(from: DateComponents(year: 2026, month: 11, day: 28, hour: 18, minute: 5))!

    static var snapshot: Snapshot? {
        let months = [(6, 80000, 58000), (7, 80000, 61000), (8, 92000, 55000), (9, 80000, 63000),
                      (10, 82000, 56510), (11, 85000, 52310)]
        let history = months.map { month -> [String: Any] in
            ["period": String(format: "2026-%02d", month.0), "income_paise": month.1 * 100, "expense_paise": month.2 * 100]
        }
        let accounts = [("5102", "Groceries", "expense", 40), ("5103", "Fuel", "expense", 25),
                        ("5104", "Medicine", "expense", 12), ("5201", "Loan interest", "expense", 6),
                        ("1001", "Cash in hand", "cash", 30), ("1002", "SBI savings", "bank", 20)]
            .map { a -> [String: Any] in
                ["code": a.0, "name": a.1, "group": "", "nature": "Dr", "kind": a.2, "uses": a.3]
            }
        let spend = [("5102", "Groceries", 17800, 16650), ("5201", "Loan interest", 12550, 12900),
                     ("5103", "Fuel", 8900, 9400), ("5104", "Medicine", 5750, 6100), ("5105", "Power", 4000, 6200), ("5106", "Phone", 3310, 5260)]
            .flatMap { a -> [[String: Any]] in
                [["period": "2026-11", "code": a.0, "name": a.1, "amount_paise": a.2 * 100],
                 ["period": "2026-10", "code": a.0, "name": a.1, "amount_paise": a.3 * 100]]
            }
        let json: [String: Any] = [
            "schema_version": 1, "generated_at": "2026-11-28T12:35:00Z", "fy": "2026-27",
            "accounts": accounts,
            "balances": [["code": "1001", "name": "Cash in hand", "balance_paise": 1_234_500, "side": "Dr"],
                         ["code": "1002", "name": "SBI savings", "balance_paise": 12_345_600, "side": "Dr"]],
            "month": history[history.count - 1],
            "budgets": [["name": "Groceries", "period": "month", "budget_paise": 1_720_000, "actual_paise": 1_780_000, "state": "over"],
                        ["name": "Fuel", "period": "month", "budget_paise": 1_034_000, "actual_paise": 890_000, "state": "near"]],
            "reminders": [["id": "EMI:3:2026-12-05", "kind": "EMI", "title": "Home loan EMI",
                           "due_date": "2026-12-05", "amount_paise": 2_345_600],
                          ["id": "Card:1:2026-11-25", "kind": "Card", "title": "HDFC Regalia bill",
                           "due_date": "2026-11-25", "amount_paise": 2_431_000],
                          ["id": "Reminder:2:2026-11-30", "kind": "Reminder", "title": "Renew car insurance",
                           "due_date": "2026-11-30", "amount_paise": 1_420_000],
                          ["id": "Payment:4:2026-12-01", "kind": "Payment", "title": "Electricity",
                           "due_date": "2026-12-01", "amount_paise": 180_000],
                          ["id": "Receipt:5:2026-12-01", "kind": "Receipt", "title": "Pension",
                           "due_date": "2026-12-01", "amount_paise": 4_200_000],
                          ["id": "Reminder:3:2026-12-20", "kind": "Reminder", "title": "Renew driving licence",
                           "due_date": "2026-12-20"]],
            "inbox_status": [[String: Any]](), "history": history, "expense_by_account": spend,
        ]
        return (try? JSONSerialization.data(withJSONObject: json)).flatMap { try? Snapshot.decode($0) }
    }

    @MainActor static func fill(_ context: ModelContext) {
        context.insert(OutboxItem(uuid: "demo-1", json: Data(), createdAt: now, title: "Vegetables", amountPaise: 45000))
        let posted = OutboxItem(uuid: "demo-2", json: Data(), createdAt: now.addingTimeInterval(-3600),
                                title: "Petrol", amountPaise: 100_000, state: "sent")
        posted.number = "PMT/2026-27/00042"
        context.insert(posted)
    }
}
