import Foundation

/// Money is integer paise everywhere; it is only formatted on screen.
public enum Money {
    /// "₹1,23,456.00" (Indian grouping: last three digits, then twos).
    public static func format(_ paise: Int, decimals: Bool = true) -> String {
        let abs = paise.magnitude
        let rupees = decimals ? abs / 100 : (abs + 50) / 100
        var out = "₹" + group(String(rupees))
        if decimals { out += String(format: ".%02d", Int(abs % 100)) }
        return paise < 0 && (decimals ? abs : rupees) > 0 ? "-" + out : out
    }

    static func group(_ digits: String) -> String {
        guard digits.count > 3 else { return digits }
        var head = String(digits.dropLast(3))
        var parts = [String(digits.suffix(3))]
        while head.count > 2 {
            parts.insert(String(head.suffix(2)), at: 0)
            head = String(head.dropLast(2))
        }
        parts.insert(head, at: 0)
        return parts.joined(separator: ",")
    }
}

/// What the keypad has typed so far: up to 7 rupee digits and 2 paise digits.
public struct AmountInput: Equatable {
    public private(set) var text = ""
    public init() {}

    /// From a text field: replays what was typed through the same rules, "," counting as the point.
    public init(typed: String) {
        for key in typed.replacingOccurrences(of: ",", with: ".") where "0123456789.".contains(key) {
            press(String(key))
        }
    }

    public mutating func press(_ key: String) {
        if key == "⌫" {
            if !text.isEmpty { text.removeLast() }
            return
        }
        let parts = text.split(separator: ".", omittingEmptySubsequences: false)
        if key == "." {
            if parts.count == 1 { text = text.isEmpty ? "0." : text + "." }
        } else if parts.count == 2 {
            if parts[1].count < 2 { text += key }
        } else if text == "0" {
            text = key
        } else if text.count < 7 {
            text += key
        }
    }

    public var paise: Int {
        let parts = text.split(separator: ".", omittingEmptySubsequences: false)
        let rupees = Int(parts.first ?? "") ?? 0
        let fraction = parts.count == 2 ? String(parts[1]).padding(toLength: 2, withPad: "0", startingAt: 0) : "00"
        return rupees * 100 + (Int(fraction) ?? 0)
    }

    /// Grouped, keeping whatever is typed after the point.
    public var display: String {
        let parts = text.split(separator: ".", omittingEmptySubsequences: false)
        let head = "₹" + Money.group(String(Int(parts.first ?? "") ?? 0))
        return parts.count == 2 ? head + "." + parts[1] : head
    }
}
