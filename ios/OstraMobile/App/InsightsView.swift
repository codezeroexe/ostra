import SwiftUI
import OstraCore

struct InsightsView: View {
    @Environment(Store.self) private var store
    @State private var picked: String?
    @State private var grown = false

    var body: some View {
        Page {
            HStack {
                Text("Insights").font(.system(size: 24, weight: .semibold))
                Spacer()
                LogoMark(size: 42)
            }
            .rise(0)

            if let s = store.snapshot {
                // The computer may send an empty history.
                let months = s.history.flatMap { $0.isEmpty ? nil : Array($0.suffix(6)) } ?? [s.month]
                bars(months, picked: months.first { $0.period == picked } ?? months.last!).rise(1)
                if let spend = s.expenseByAccount {
                    whereItWent(s, spend).rise(2)
                    compared(s, spend).rise(3)
                }
                savings(s, months).rise(4)
            } else {
                Text("Insights appear after the first sync with your computer.").caption().card().rise(1)
            }
        }
    }

    private func bars(_ months: [Snapshot.Month], picked: Snapshot.Month) -> some View {
        let top = max(1, months.map { max($0.incomePaise, $0.expensePaise) }.max() ?? 1)
        return VStack(alignment: .leading, spacing: 4) {
            Text("Income and expense").font(.system(size: 15, weight: .semibold))
            Text("\(name(picked.period, .abbreviated)): in \(Money.format(picked.incomePaise, decimals: false)) (blue), out \(Money.format(picked.expensePaise, decimals: false)) (amber)")
                .caption()
            HStack(alignment: .bottom, spacing: 10) {
                ForEach(months, id: \.period) { month in
                    Button {
                        withAnimation(Motion.spring) { self.picked = month.period }
                    } label: {
                        VStack(spacing: 4) {
                            HStack(alignment: .bottom, spacing: 3) {
                                bar(month.incomePaise, top, Theme.c1)
                                bar(month.expensePaise, top, Theme.c3)
                            }
                            .frame(height: 108, alignment: .bottom)
                            .opacity(month.period == picked.period ? 1 : 0.45)
                            Text(name(month.period, .abbreviated)).caption()
                        }
                        .frame(maxWidth: .infinity)
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(PressStyle())
                    .accessibilityLabel("\(name(month.period, .wide)), income \(Money.format(month.incomePaise)), expense \(Money.format(month.expensePaise))")
                }
            }
            .padding(.top, 8)
        }
        .card()
        .sensoryFeedback(.selection, trigger: picked.period)
        .onAppear { withAnimation(Motion.bouncy.delay(0.1)) { grown = true } }
    }

    private func bar(_ value: Int, _ top: Int, _ color: Color) -> some View {
        UnevenRoundedRectangle(topLeadingRadius: 4, topTrailingRadius: 4)
            .fill(color)
            .frame(width: 11, height: grown ? 108 * CGFloat(max(0, value)) / CGFloat(top) : 0)
    }

    private func whereItWent(_ s: Snapshot, _ spend: [Snapshot.AccountSpend]) -> some View {
        let rows = spend.filter { $0.period == s.month.period && $0.amountPaise > 0 }
            .sorted { $0.amountPaise > $1.amountPaise }
        var parts = rows.prefix(4).map { ($0.name, $0.amountPaise) }
        let rest = rows.dropFirst(4).reduce(0) { $0 + $1.amountPaise }
        if rest > 0 { parts.append(("Everything else", rest)) }
        let total = max(1, parts.reduce(0) { $0 + $1.1 })
        let colors = parts.indices.map { index in
            parts[index].0 == "Everything else" ? Theme.c7 : [Theme.c1, Theme.c2, Theme.c3, Theme.c4][index]
        }
        return VStack(spacing: 0) {
            HStack {
                Text("Where \(name(s.month.period, .wide)) went").font(.system(size: 15, weight: .semibold))
                Spacer()
                Text(Money.format(s.month.expensePaise, decimals: false)).font(.num(15))
            }
            GeometryReader { geo in
                HStack(spacing: 2) {
                    ForEach(parts.indices, id: \.self) { index in
                        colors[index].frame(width: max(0, (geo.size.width - CGFloat(parts.count - 1) * 2)
                            * CGFloat(parts[index].1) / CGFloat(total)))
                    }
                }
                .frame(width: grown ? geo.size.width : 0, alignment: .leading)
                .clipShape(Capsule())
            }
            .frame(height: 14)
            .padding(.vertical, 12)
            ForEach(parts.indices, id: \.self) { index in
                HStack(spacing: 8) {
                    RoundedRectangle(cornerRadius: 3).fill(colors[index]).frame(width: 9, height: 9)
                    Text(parts[index].0)
                    Spacer()
                    Text(Money.format(parts[index].1, decimals: false)).font(.num(14))
                }
                .frame(minHeight: 32)
            }
        }
        .card()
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
            VStack(alignment: .leading, spacing: 4) {
                Text("Compared with \(name(before.period, .wide))").font(.system(size: 15, weight: .semibold))
                Text(Money.format(abs(difference), decimals: false) + (difference <= 0 ? " less" : " more"))
                    .font(.num(28, true, rel: .title)).tracking(-1)
                    .foregroundStyle(difference <= 0 ? Theme.pos : Theme.neg)
                Text("Spending is \(difference <= 0 ? "down" : "up") \(percent)%."
                     + (rise.map { " \($0.0) is up \(Money.format($0.1, decimals: false))." } ?? ""))
                    .caption()
            }
            .card()
        }
    }

    private func savings(_ s: Snapshot, _ months: [Snapshot.Month]) -> some View {
        let average = months.compactMap(rate).reduce(0, +) / max(1, months.compactMap(rate).count)
        return VStack(alignment: .leading, spacing: 4) {
            Text("Savings rate").font(.system(size: 15, weight: .semibold))
            Text(rate(s.month).map { "\($0)%" } ?? "No income yet")
                .font(.num(28, true, rel: .title)).tracking(-1)
            if months.count > 1 { Text("\(months.count == 6 ? "Six" : "\(months.count)")-month average is \(average)%.").caption() }
        }
        .card()
    }

    private func rate(_ month: Snapshot.Month) -> Int? {
        guard month.incomePaise > 0 else { return nil }
        return Int((Double(month.incomePaise - month.expensePaise) / Double(month.incomePaise) * 100).rounded())
    }

    private func name(_ period: String, _ style: Date.FormatStyle.Symbol.Month) -> String {
        Day.date(period + "-01")?.formatted(.dateTime.month(style)) ?? period
    }
}
