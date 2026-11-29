import Foundation

/// The Due screen's list: what the computer says is due, grouped by how soon.
public enum DueList {
    public struct Group: Equatable, Sendable {
        public var title: String
        public var items: [Snapshot.Reminder]
        /// Money going out in this group; receipts (money coming in) are left out.
        public var outPaise: Int
    }

    /// Overdue, This week (today and the next 6 days), Later. Empty groups are left out.
    public static func groups(_ reminders: [Snapshot.Reminder], now: Date, calendar: Calendar = .current) -> [Group] {
        let g = Day.gregorian(calendar)
        let today = g.startOfDay(for: now)
        var overdue: [Snapshot.Reminder] = [], week: [Snapshot.Reminder] = [], later: [Snapshot.Reminder] = []
        for item in reminders.sorted(by: { ($0.dueDate, $0.id) < ($1.dueDate, $1.id) }) {
            guard let due = Day.date(item.dueDate, calendar: g),
                  let days = g.dateComponents([.day], from: today, to: due).day else { continue }
            switch days {
            case ..<0: overdue.append(item)
            case 0...6: week.append(item)
            default: later.append(item)
            }
        }
        return [("Overdue", overdue), ("This week", week), ("Later", later)]
            .filter { !$0.1.isEmpty }
            .map { Group(title: $0.0, items: $0.1, outPaise: $0.1.filter(isOut).reduce(0) { $0 + ($1.amountPaise ?? 0) }) }
    }

    /// Everything but a receipt is money going out.
    public static func isOut(_ item: Snapshot.Reminder) -> Bool { item.kind != "Receipt" }

    /// The kind as a person would say it.
    public static func label(_ kind: String) -> String {
        switch kind {
        case "EMI": "Loan EMI"
        case "Card": "Card bill"
        case "Payment": "Regular payment"
        case "Receipt": "Money in"
        default: "Reminder"
        }
    }
}
