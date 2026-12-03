import Foundation

/// One local notification to schedule on the phone.
public struct PlannedNotification: Equatable, Sendable {
    public var id: String
    public var title, body: String
    public var fire: DateComponents
}

/// Turns the snapshot's due list into notifications: 9:00 three days before and 9:00 on the day.
public enum ReminderPlan {
    public static let prefix = "ostra.due."
    /// iOS keeps only 64 pending notifications, so only the nearest 30 due items are scheduled.
    public static let itemLimit = 30

    public static func notifications(for reminders: [Snapshot.Reminder], now: Date,
                                     calendar: Calendar = .current) -> [PlannedNotification] {
        var cal = Calendar(identifier: .gregorian)
        cal.timeZone = calendar.timeZone
        var planned: [PlannedNotification] = []
        var items = 0
        for item in reminders.sorted(by: { ($0.dueDate, $0.id) < ($1.dueDate, $1.id) }) {
            guard items < itemLimit, let due = Day.date(item.dueDate, calendar: cal) else { continue }
            var added = false
            for (suffix, offset, when) in [("before", -3, "in 3 days"), ("due", 0, "today")] {
                guard let day = cal.date(byAdding: .day, value: offset, to: due),
                      let fire = cal.date(bySettingHour: 9, minute: 0, second: 0, of: day),
                      fire > now else { continue }
                var components = cal.dateComponents([.year, .month, .day, .hour, .minute], from: fire)
                // Without this the trigger reads the numbers in the phone's own calendar.
                components.calendar = cal
                let amount = item.amountPaise.map { Money.format($0) + ", " } ?? ""
                planned.append(PlannedNotification(
                    id: "\(prefix)\(item.id).\(suffix)",
                    title: "\(item.title) due \(when)",
                    body: amount + due.formatted(.dateTime.day().month(.abbreviated)),
                    fire: components))
                added = true
            }
            if added { items += 1 }
        }
        return planned
    }

    /// Pending ids of ours that are no longer wanted (paid, removed or already replaced).
    public static func stale(pending: [String], planned: [PlannedNotification]) -> [String] {
        let wanted = Set(planned.map(\.id))
        return pending.filter { $0.hasPrefix(prefix) && !wanted.contains($0) }
    }
}
