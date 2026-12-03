import Charts
import SwiftUI
import OstraCore

struct InsightsView: View {
    @Environment(Store.self) private var store
    @State private var picked: String?
    @State private var angle: Int?

    private struct Slice: Identifiable {
        var name: String
        var paise: Int
        var color: Color
        var id: String { name }
    }

    var body: some View {
        Page {
            if let s = store.snapshot {
                // The computer may send an empty history.
                let months = s.history.flatMap { $0.isEmpty ? nil : Array($0.suffix(6)) } ?? [s.month]
                bars(months)
                if let spend = s.expenseByAccount {
                    whereItWent(s, spend)
                    compared(s, spend)
                }
                savings(s, months)
            } else {
                Section { Text("Insights appear after the first sync with your computer.").caption() }
            }
        }
        .navigationTitle("Insights")
        .toolbar {
            if #available(iOS 26.0, *) {
                ToolbarItem(placement: .topBarLeading) { LogoMark(size: 34) }
                    .sharedBackgroundVisibility(.hidden)
            } else {
                ToolbarItem(placement: .topBarLeading) { LogoMark(size: 28) }
            }
        }
    }

    private func bars(_ months: [Snapshot.Month]) -> some View {
        let labels = months.map { name($0.period, .abbreviated) }
        let chosen = months.first { name($0.period, .abbreviated) == picked } ?? months[months.count - 1]
        return Section("Income and expense") {
            Text("\(name(chosen.period, .abbreviated)): in \(Money.format(chosen.incomePaise, decimals: false)) (blue), out \(Money.format(chosen.expensePaise, decimals: false)) (amber)")
                .caption()
            Chart(months, id: \.period) { month in
                let x = PlottableValue.value("Month", name(month.period, .abbreviated))
                ForEach([("Income", month.incomePaise), ("Expense", month.expensePaise)], id: \.0) { kind, paise in
                    let y = PlottableValue.value("Rupees", paise / 100)
                    AreaMark(x: x, y: y, stacking: .unstacked)
                        .foregroundStyle(by: .value("Kind", kind))
                        .interpolationMethod(.monotone)
                        .opacity(0.25)
                    LineMark(x: x, y: y)
                        .foregroundStyle(by: .value("Kind", kind))
                        .interpolationMethod(.monotone)
                        .lineStyle(StrokeStyle(lineWidth: 4, lineCap: .round, lineJoin: .round))
                    // The dots mark the month the caption is about.
                    if month.period == chosen.period {
                        PointMark(x: x, y: y)
                            .foregroundStyle(by: .value("Kind", kind))
                            .symbolSize(140)
                    }
                }
            }
            .chartForegroundStyleScale(["Income": Theme.c1, "Expense": Theme.c3])
            .chartXScale(domain: labels)
            .chartXSelection(value: $picked.sticky)
            .chartYAxis(.hidden)
            .chartLegend(.hidden)
            .frame(height: 190)
        }
        .sensoryFeedback(.selection, trigger: chosen.period)
    }

    private func whereItWent(_ s: Snapshot, _ spend: [Snapshot.AccountSpend]) -> some View {
        let rows = spend.filter { $0.period == s.month.period && $0.amountPaise > 0 }
            .sorted { $0.amountPaise > $1.amountPaise }
        var slices = zip(rows.prefix(4), [Theme.c1, Theme.c2, Theme.c3, Theme.c4])
            .map { Slice(name: $0.name, paise: $0.amountPaise, color: $1) }
        let rest = rows.dropFirst(4).reduce(0) { $0 + $1.amountPaise }
        if rest > 0 { slices.append(Slice(name: "Everything else", paise: rest, color: Theme.c7)) }
        // The chart reports a tap as a running total around the ring.
        var running = 0
        let tapped = angle.flatMap { value in
            slices.first { running += $0.paise; return value <= running }
        }
        let total = max(1, slices.reduce(0) { $0 + $1.paise })
        return Section("Where \(name(s.month.period, .wide)) went") {
            LabeledContent("Spent") { Text(Money.format(s.month.expensePaise, decimals: false)).font(.num(15)) }
            Chart(slices) { slice in
                SectorMark(angle: .value("Rupees", slice.paise), innerRadius: .ratio(0.66), angularInset: 1.5)
                    .foregroundStyle(slice.color)
                    .cornerRadius(5)
                    .opacity(tapped == nil || tapped?.id == slice.id ? 1 : 0.35)
            }
            .chartAngleSelection(value: $angle.sticky)
            .chartBackground { _ in
                VStack(spacing: 2) {
                    Text(Money.format(tapped?.paise ?? s.month.expensePaise, decimals: false))
                        .font(.num(20, true, rel: .title3))
                        .contentTransition(.numericText())
                    Text(tapped.map { "\($0.name) \(Int((Double($0.paise) / Double(total) * 100).rounded()))%" } ?? "Tap a slice")
                        .caption()
                }
                .multilineTextAlignment(.center)
                .frame(maxWidth: 140)
            }
            .frame(height: 240)
            .padding(.vertical, 8)
            .animation(Motion.spring, value: tapped?.id)
            .sensoryFeedback(.selection, trigger: tapped?.id)
            ForEach(slices) { slice in
                LabeledContent {
                    Text(Money.format(slice.paise, decimals: false)).font(.num(14))
                } label: {
                    Label { Text(slice.name) } icon: {
                        Image(systemName: icon(for: slice.name)).foregroundStyle(slice.color)
                    }
                }
            }
        }
    }

    @ViewBuilder
    private func compared(_ s: Snapshot, _ spend: [Snapshot.AccountSpend]) -> some View {
        let history = s.history ?? []
        if history.count >= 2, let before = history.dropLast().last, before.expensePaise > 0 {
            let difference = s.month.expensePaise - before.expensePaise
            let percent = Int((Double(abs(difference)) / Double(before.expensePaise) * 100).rounded())
            // The account that grew the most since last month.
            let old = Dictionary(spend.filter { $0.period == before.period }.map { ($0.code, $0.amountPaise) },
                                 uniquingKeysWith: +)
            let rise = spend.filter { $0.period == s.month.period }
                .map { ($0.name, $0.amountPaise - (old[$0.code] ?? 0)) }
                .filter { $0.1 > 0 }
                .max { $0.1 < $1.1 }
            Section("Compared with \(name(before.period, .wide))") {
                VStack(alignment: .leading, spacing: 4) {
                    Text(Money.format(abs(difference), decimals: false) + (difference <= 0 ? " less" : " more"))
                        .font(.num(28, true, rel: .title)).tracking(-1)
                        .foregroundStyle(difference <= 0 ? Theme.pos : Theme.neg)
                    Text("Spending is \(difference <= 0 ? "down" : "up") \(percent)%."
                         + (rise.map { " \($0.0) is up \(Money.format($0.1, decimals: false))." } ?? ""))
                        .caption()
                }
            }
        }
    }

    private func savings(_ s: Snapshot, _ months: [Snapshot.Month]) -> some View {
        let rates = months.compactMap(rate)
        let average = rates.reduce(0, +) / max(1, rates.count)
        return Section("Savings rate") {
            VStack(alignment: .leading, spacing: 4) {
                Text(rate(s.month).map { "\($0)%" } ?? "No income yet")
                    .font(.num(28, true, rel: .title)).tracking(-1)
                if months.count > 1 {
                    Text("\(months.count == 6 ? "Six" : "\(months.count)")-month average is \(average)%.").caption()
                }
            }
        }
    }

    /// Account names are the user's own, so match on words and fall back to a tag.
    private func icon(for account: String) -> String {
        let icons = [("grocer", "cart.fill"), ("household", "house.fill"), ("electric", "bolt.fill"),
                     ("power", "bolt.fill"), ("water", "drop.fill"), ("phone", "phone.fill"),
                     ("internet", "wifi"), ("fuel", "fuelpump.fill"), ("medic", "cross.case.fill"),
                     ("insurance", "shield.fill"), ("interest", "percent"), ("bank", "building.columns.fill"),
                     ("everything else", "ellipsis.circle.fill")]
        let name = account.lowercased()
        return icons.first { name.contains($0.0) }?.1 ?? "tag.fill"
    }

    private func rate(_ month: Snapshot.Month) -> Int? {
        guard month.incomePaise > 0 else { return nil }
        return Int((Double(month.incomePaise - month.expensePaise) / Double(month.incomePaise) * 100).rounded())
    }

    private func name(_ period: String, _ style: Date.FormatStyle.Symbol.Month) -> String {
        Day.date(period + "-01")?.formatted(.dateTime.month(style)) ?? period
    }
}

private protocol Pickable { var isEmpty: Bool { get } }
extension Optional: Pickable { var isEmpty: Bool { self == nil } }

private extension Binding where Value: Pickable {
    /// Keep the last tapped value when the finger lifts.
    var sticky: Binding<Value> {
        Binding(get: { wrappedValue }, set: { if !$0.isEmpty { wrappedValue = $0 } })
    }
}
