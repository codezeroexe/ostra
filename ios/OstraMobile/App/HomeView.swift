import SwiftData
import SwiftUI
import OstraCore

struct HomeView: View {
    @Environment(Store.self) private var store
    @Query(sort: \OutboxItem.createdAt, order: .reverse) private var sent: [OutboxItem]

    var body: some View {
        Page {
            HStack {
                Brand()
                Spacer()
                Text(store.syncedText).caption()
            }
            .rise(0)

            if let snapshot = store.snapshot {
                hero(snapshot).rise(1)
                if let next = snapshot.dueSorted.first { nextDue(next).rise(2) }
                if !snapshot.attention.isEmpty { attention(snapshot.attention).rise(3) }
            } else {
                Text("Balances appear after the first sync with your computer.")
                    .caption()
                    .card()
                    .rise(1)
            }

            if !shown.isEmpty {
                Text("Sent from this phone").font(.system(size: 15, weight: .semibold)).rise(4)
                VStack(spacing: 0) {
                    ForEach(Array(shown.enumerated()), id: \.element.uuid) { index, item in
                        if index > 0 { Divider().overlay(Theme.line) }
                        row(item)
                    }
                }
                .padding(.horizontal, 14)
                .background(Theme.card, in: RoundedRectangle(cornerRadius: 14))
                .overlay(RoundedRectangle(cornerRadius: 14).strokeBorder(Theme.line))
                .rise(4)
            }
        }
    }

    /// Everything waiting or rejected, however old, plus the ten latest the computer has taken.
    private var shown: [OutboxItem] {
        let recent = Set(sent.filter { $0.state == "sent" }.prefix(10).map(\.uuid))
        return sent.filter { $0.state != "sent" || recent.contains($0.uuid) }
    }

    private func hero(_ s: Snapshot) -> some View {
        let month = Day.date(s.month.period + "-01")?.formatted(.dateTime.month(.wide)) ?? "month"
        return VStack(alignment: .leading, spacing: 6) {
            Text("Left to spend this \(month)").caption()
            Text(Money.format(s.leftPaise))
                .font(.num(38, true, rel: .largeTitle)).tracking(-1.5)
                .foregroundStyle(s.leftPaise < 0 ? Theme.neg : Theme.fg)
                .lineLimit(1).minimumScaleFactor(0.6)
                .contentTransition(.numericText())
            Track(fraction: s.spentFraction, color: s.leftPaise < 0 ? Theme.neg : Theme.tint, height: 12)
            HStack {
                Text("Spent ") + Text(Money.format(s.month.expensePaise, decimals: false)).font(.num(12, true))
                Spacer()
                Text("of income ") + Text(Money.format(s.month.incomePaise, decimals: false)).font(.num(12, true))
            }
            .caption()
            Divider().overlay(Theme.line).padding(.vertical, 6)
            HStack(alignment: .top) {
                figure("Cash", Money.format(s.total(kind: "cash")))
                Spacer(minLength: 6)
                figure("Bank", Money.format(s.total(kind: "bank")))
                Spacer(minLength: 6)
                // Whole rupees, rounded down: never suggest more than is left.
                figure("Per day left", s.perDayPaise(now: store.now)
                    .map { Money.format($0 / 100 * 100, decimals: false) } ?? "-")
            }
        }
        .card(padding: 18)
    }

    private func figure(_ label: String, _ value: String) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(label).caption()
            Text(value).font(.num(14)).lineLimit(1).minimumScaleFactor(0.7)
        }
    }

    private func nextDue(_ item: Snapshot.Reminder) -> some View {
        VStack(spacing: 8) {
            HStack {
                Text("Next due").font(.system(size: 15, weight: .semibold))
                Spacer()
                Text(store.dueIn(item.dueDate)).caption()
            }
            HStack {
                Text("\(item.title), \(shortDate(item.dueDate))")
                Spacer()
                if let amount = item.amountPaise { Text(Money.format(amount)).font(.num(15)) }
            }
        }
        .card()
    }

    private func attention(_ budgets: [Snapshot.Budget]) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Needs attention").font(.system(size: 15, weight: .semibold))
            ForEach(budgets, id: \.name) { budget in
                let over = budget.state == "over"
                let used = budget.budgetPaise > 0 ? Double(budget.actualPaise) / Double(budget.budgetPaise) : 1
                VStack(spacing: 6) {
                    HStack {
                        Text("\(budget.name) budget")
                        Spacer()
                        Text(over ? Money.format(budget.actualPaise - budget.budgetPaise, decimals: false) + " over"
                                  : "\(Int(used * 100))%")
                            .font(.num(14))
                            .foregroundStyle(over ? Theme.neg : Theme.warn)
                    }
                    Track(fraction: min(1, max(0, used)), color: over ? Theme.neg : Theme.c3)
                }
            }
        }
        .card()
    }

    private func row(_ item: OutboxItem) -> some View {
        let status = store.status(of: item)
        return HStack {
            VStack(alignment: .leading, spacing: 2) {
                Text(item.title)
                Text(Money.format(item.amountPaise)).font(.num(12)).foregroundStyle(Theme.muted)
            }
            Spacer()
            Text(status.text)
                .font(.caption)
                .foregroundStyle(status.color)
                .multilineTextAlignment(.trailing)
        }
        .frame(minHeight: 52)
    }
}
