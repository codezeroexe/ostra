import Foundation

/// What the PC sends back (docs/SPEC.md §6). `history` and `expenseByAccount` are asked for
/// but not in the spec yet, so they are optional.
public struct Snapshot: Codable, Equatable, Sendable {
    public struct Account: Codable, Equatable, Sendable, Identifiable {
        public var code, name, group, nature, kind: String
        public var uses: Int
        public var id: String { code }
    }
    public struct Balance: Codable, Equatable, Sendable {
        public var code, name: String
        public var balancePaise: Int
        public var side: String
    }
    public struct Month: Codable, Equatable, Sendable {
        public var period: String
        public var incomePaise, expensePaise: Int
    }
    public struct Budget: Codable, Equatable, Sendable {
        public var name, period: String
        public var budgetPaise, actualPaise: Int
        public var state: String
    }
    public struct Reminder: Codable, Equatable, Sendable, Identifiable {
        public var id, kind, title, dueDate: String
        public var amountPaise: Int?
    }
    public struct InboxStatus: Codable, Equatable, Sendable {
        public var uuid, status: String
        public var number, reason: String?
    }
    public struct AccountSpend: Codable, Equatable, Sendable {
        public var period, code, name: String
        public var amountPaise: Int
    }

    public var schemaVersion: Int
    public var generatedAt, fy: String
    public var accounts: [Account]
    public var balances: [Balance]
    public var month: Month
    public var budgets: [Budget]
    public var reminders: [Reminder]
    public var inboxStatus: [InboxStatus]
    public var history: [Month]?
    public var expenseByAccount: [AccountSpend]?

    public static func decode(_ data: Data) throws -> Snapshot {
        let decoder = JSONDecoder()
        decoder.keyDecodingStrategy = .convertFromSnakeCase
        return try decoder.decode(Snapshot.self, from: data)
    }

    // MARK: What the screens show

    public var leftPaise: Int { month.incomePaise - month.expensePaise }

    /// Share of income already spent, 0...1.
    public var spentFraction: Double {
        guard month.incomePaise > 0 else { return month.expensePaise > 0 ? 1 : 0 }
        return min(1, max(0, Double(month.expensePaise) / Double(month.incomePaise)))
    }

    /// What is left, spread over the days remaining in the month, today included.
    /// Nil once the month has rolled over since the last sync.
    public func perDayPaise(now: Date, calendar: Calendar = .current) -> Int? {
        let g = Day.gregorian(calendar)
        guard Day.string(now, calendar: g).hasPrefix(month.period),
              let days = g.range(of: .day, in: .month, for: now)?.count else { return nil }
        return max(0, leftPaise) / (days - g.component(.day, from: now) + 1)
    }

    /// Cash or bank total; a credit balance counts against it.
    public func total(kind: String) -> Int {
        let codes = Set(accounts.filter { $0.kind == kind }.map(\.code))
        return balances.filter { codes.contains($0.code) }
            .reduce(0) { $0 + ($1.side == "Cr" ? -$1.balancePaise : $1.balancePaise) }
    }

    public var expenseAccounts: [Account] { sorted { $0.kind == "expense" } }
    public var paidFromAccounts: [Account] { sorted { $0.kind == "cash" || $0.kind == "bank" } }

    private func sorted(_ include: (Account) -> Bool) -> [Account] {
        accounts.filter(include).sorted { ($1.uses, $0.name) < ($0.uses, $1.name) }
    }

    public var attention: [Budget] {
        budgets.filter { $0.state != "ok" }
            .sorted { ($0.state == "over" ? 0 : 1) < ($1.state == "over" ? 0 : 1) }
    }

    public var dueSorted: [Reminder] { reminders.sorted { ($0.dueDate, $0.id) < ($1.dueDate, $1.id) } }
}
