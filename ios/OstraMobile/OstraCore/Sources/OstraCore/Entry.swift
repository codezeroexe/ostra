import Foundation

/// One entry the phone writes: the body of `POST /v1/entries` (docs/SPEC.md §3).
public struct Entry: Codable, Equatable, Sendable {
    public enum Kind: String, Codable, Sendable { case expense, income, transfer, note }
    public enum Mode: String, Codable, CaseIterable, Sendable { case cash, upi, card, bank }

    public struct Payload: Codable, Equatable, Sendable {
        public var date: String
        public var amountPaise: Int
        public var accountCode: String
        public var paidFromCode: String
        public var paymentMode: Mode
        public var ref: String
        public var narration: String

        enum CodingKeys: String, CodingKey {
            case date, ref, narration
            case amountPaise = "amount_paise", accountCode = "account_code"
            case paidFromCode = "paid_from_code", paymentMode = "payment_mode"
        }
    }

    public var schemaVersion = 1
    public var uuid: String
    public var deviceId: String
    public var createdAt: String
    public var kind: Kind
    public var payload: Payload

    enum CodingKeys: String, CodingKey {
        case uuid, kind, payload
        case schemaVersion = "schema_version", deviceId = "device_id", createdAt = "created_at"
    }

    public static func expense(amountPaise: Int, accountCode: String, paidFromCode: String, mode: Mode,
                               narration: String, deviceId: String, now: Date = .now,
                               calendar: Calendar = .current, uuid: UUID = UUID()) -> Entry {
        Entry(uuid: uuid.uuidString.lowercased(), deviceId: deviceId,
              createdAt: now.formatted(.iso8601), kind: .expense,
              payload: Payload(date: Day.string(now, calendar: calendar), amountPaise: amountPaise,
                               accountCode: accountCode, paidFromCode: paidFromCode, paymentMode: mode,
                               ref: "", narration: narration))
    }

    public func json() throws -> Data {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.sortedKeys]
        return try encoder.encode(self)
    }
}

/// "yyyy-MM-dd" dates in the phone's own time zone.
public enum Day {
    public static func string(_ date: Date, calendar: Calendar = .current) -> String {
        let c = gregorian(calendar).dateComponents([.year, .month, .day], from: date)
        return String(format: "%04d-%02d-%02d", c.year!, c.month!, c.day!)
    }

    public static func date(_ string: String, calendar: Calendar = .current) -> Date? {
        let p = string.split(separator: "-").compactMap { Int($0) }
        guard p.count == 3 else { return nil }
        return gregorian(calendar).date(from: DateComponents(year: p[0], month: p[1], day: p[2]))
    }

    /// The phone may use another calendar; the books are Gregorian.
    static func gregorian(_ calendar: Calendar) -> Calendar {
        var g = Calendar(identifier: .gregorian)
        g.timeZone = calendar.timeZone
        return g
    }
}
