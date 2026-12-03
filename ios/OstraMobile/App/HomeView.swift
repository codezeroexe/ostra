import SwiftData
import SwiftUI
import OstraCore

struct HomeView: View {
    @Environment(Store.self) private var store
    @Query(sort: \OutboxItem.createdAt, order: .reverse) private var sent: [OutboxItem]

    var body: some View {
        Page {
            Section {
                HStack {
                    Brand()
                    Spacer()
                    Text(store.syncedText).caption()
                }
                .listRowBackground(Color.clear)
                .listRowInsets(EdgeInsets())
            }

            if let snapshot = store.snapshot {
                Section { hero(snapshot) }
                if let next = snapshot.dueSorted.first { nextDue(next) }
                if !snapshot.attention.isEmpty { attention(snapshot.attention) }
            } else {
                Section { Text("Balances appear after the first sync with your computer.").caption() }
            }

            if !shown.isEmpty {
                Section("Sent from this phone") {
                    ForEach(shown, id: \.uuid, content: row)
                }
            }
        }
        .toolbar(.hidden, for: .navigationBar)
    }

    /// Everything waiting or rejected, however old, plus the ten latest the computer has taken.
    private var shown: [OutboxItem] {
        let recent = Set(sent.filter { $0.state == "sent" }.prefix(10).map(\.uuid))
        return sent.filter { $0.state != "sent" || recent.contains($0.uuid) }
    }

    private func hero(_ s: Snapshot) -> some View {
        let month = Day.date(s.month.period + "-01")?.formatted(.dateTime.month(.wide)) ?? "month"
        return VStack(alignment: .leading, spacing: 8) {
            Text("Left to spend this \(month)").caption()
            Text(Money.format(s.leftPaise))
                .font(.num(38, true, rel: .largeTitle)).tracking(-1.5)
                .foregroundStyle(s.leftPaise < 0 ? Theme.neg : Theme.fg)
                .lineLimit(1).minimumScaleFactor(0.6)
                .contentTransition(.numericText())
            ProgressView(value: s.spentFraction)
                .tint(s.leftPaise < 0 ? Theme.neg : Theme.tint)
                .accessibilityLabel("Share of income spent")
            HStack {
                Text("Spent ") + Text(Money.format(s.month.expensePaise, decimals: false)).font(.num(12, true))
                Spacer()
                Text("of income ") + Text(Money.format(s.month.incomePaise, decimals: false)).font(.num(12, true))
            }
            .caption()
            Divider().padding(.vertical, 4)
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
        .padding(.vertical, 6)
    }

    private func figure(_ label: String, _ value: String) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(label).caption()
            Text(value).font(.num(14)).lineLimit(1).minimumScaleFactor(0.7)
        }
    }

    private func nextDue(_ item: Snapshot.Reminder) -> some View {
        Section("Next due") {
            LabeledContent {
                if let amount = item.amountPaise { Text(Money.format(amount)).font(.num(15)) }
            } label: {
                Text(item.title)
                Text("\(shortDate(item.dueDate)), \(store.dueIn(item.dueDate))")
            }
        }
    }

    private func attention(_ budgets: [Snapshot.Budget]) -> some View {
        Section("Needs attention") {
            ForEach(budgets, id: \.name) { budget in
                let over = budget.state == "over"
                let used = budget.budgetPaise > 0 ? Double(budget.actualPaise) / Double(budget.budgetPaise) : 1
                ProgressView(value: min(1, max(0, used))) {
                    LabeledContent("\(budget.name) budget") {
                        Text(over ? Money.format(budget.actualPaise - budget.budgetPaise, decimals: false) + " over"
                                  : "\(Int(used * 100))%")
                            .font(.num(14))
                            .foregroundStyle(over ? Theme.neg : Theme.warn)
                    }
                }
                .tint(over ? Theme.neg : Theme.c3)
            }
        }
    }

    private func row(_ item: OutboxItem) -> some View {
        let status = store.status(of: item)
        return LabeledContent {
            Text(status.text).font(.caption).foregroundStyle(status.color).multilineTextAlignment(.trailing)
        } label: {
            Text(item.title)
            Text(Money.format(item.amountPaise)).font(.num(12))
        }
    }
}
