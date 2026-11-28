import SwiftUI
import OstraCore

struct AddExpenseView: View {
    @Environment(Store.self) private var store
    @Environment(\.dismiss) private var dismiss
    @State private var amount = AmountInput()
    @State private var account: String?
    @State private var paidFrom: String?
    @State private var mode: Entry.Mode?
    @State private var note = ""
    @State private var saved = false
    @State private var presses = 0
    @FocusState private var typingNote: Bool
    @Namespace private var segment

    private var accounts: [Snapshot.Account] { store.snapshot?.expenseAccounts ?? [] }
    private var sources: [Snapshot.Account] { store.snapshot?.paidFromAccounts ?? [] }
    private var chosenAccount: Snapshot.Account? { accounts.first { $0.code == account } ?? accounts.first }
    private var chosenSource: Snapshot.Account? { sources.first { $0.code == paidFrom } ?? sources.first }
    private var chosenMode: Entry.Mode { mode ?? (chosenSource?.kind == "bank" ? .upi : .cash) }

    /// The three most used, plus whatever was picked from "All".
    private var chips: [Snapshot.Account] {
        var shown = Array(accounts.prefix(3))
        if let chosenAccount, !shown.contains(chosenAccount) { shown.insert(chosenAccount, at: 0) }
        return shown
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Text("Add expense").font(.system(size: 24, weight: .semibold))
                Spacer()
                Text("Today, \(store.now.formatted(.dateTime.day().month(.abbreviated)))").caption()
                Button { dismiss() } label: {
                    Image(systemName: "xmark").font(.system(size: 14, weight: .semibold))
                        .frame(width: 44, height: 44).background(Theme.tile, in: Circle())
                }
                .buttonStyle(PressStyle())
                .accessibilityLabel("Close")
            }

            Text(amount.display)
                .font(.num(48, true, rel: .largeTitle)).tracking(-1.5)
                .foregroundStyle(amount.paise == 0 ? Theme.muted : Theme.fg)
                .contentTransition(.numericText())
                .lineLimit(1).minimumScaleFactor(0.5)
                .frame(maxWidth: .infinity)
                .padding(.vertical, 8)

            if accounts.isEmpty {
                Text("No accounts yet. The computer fills them in when you review the entry.").caption()
            } else {
                Text("Account").caption()
                ScrollView(.horizontal) {
                    HStack(spacing: 8) {
                        ForEach(chips) { item in chip(item.name, on: item == chosenAccount) { account = item.code } }
                        if accounts.count > 3 {
                            Menu {
                                ForEach(accounts) { item in Button(item.name) { account = item.code } }
                            } label: { chipLabel("All", on: false) }
                        }
                    }
                    .padding(.vertical, 2)
                }
                .scrollIndicators(.hidden)

                Text("Paid from").caption()
                ScrollView(.horizontal) {
                    HStack(spacing: 8) {
                        ForEach(sources) { item in
                            chip(item.name, on: item == chosenSource) { paidFrom = item.code; mode = nil }
                        }
                    }
                    .padding(.vertical, 2)
                }
                .scrollIndicators(.hidden)
            }

            HStack(spacing: 0) {
                ForEach(Entry.Mode.allCases, id: \.self) { item in
                    Button {
                        withAnimation(Motion.spring) { mode = item }
                    } label: {
                        Text(item == .upi ? "UPI" : item.rawValue.capitalized)
                            .fontWeight(chosenMode == item ? .semibold : .regular)
                            .frame(maxWidth: .infinity, minHeight: 38)
                            .background {
                                if chosenMode == item {
                                    Capsule().fill(Theme.card).matchedGeometryEffect(id: "mode", in: segment)
                                }
                            }
                            .contentShape(Capsule())
                    }
                    .buttonStyle(PressStyle())
                }
            }
            .padding(3)
            .background(Theme.tile, in: Capsule())

            TextField("Note (optional)", text: $note)
                .focused($typingNote)
                .submitLabel(.done)
                // The computer refuses entries over 64 KB.
                .onChange(of: note) { _, new in if new.count > 200 { note = String(new.prefix(200)) } }
                .card(padding: 12)

            Spacer(minLength: 0)
            if !typingNote { keypad }

            Button(saved ? "Saved. Sends at home" : "Save expense", action: save)
                .buttonStyle(PrimaryStyle())
                .disabled(amount.paise == 0)
        }
        .padding(.horizontal, 18)
        .padding(.top, 8)
        .padding(.bottom, 8)
        .background(Theme.page.ignoresSafeArea())
        .animation(Motion.spring, value: typingNote)
        .sensoryFeedback(.impact(weight: .light), trigger: presses)
        .sensoryFeedback(.success, trigger: saved) { _, new in new }
    }

    private var keypad: some View {
        LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 4), count: 3), spacing: 4) {
            ForEach(["1", "2", "3", "4", "5", "6", "7", "8", "9", ".", "0", "⌫"], id: \.self) { key in
                Button {
                    presses += 1
                    saved = false
                    withAnimation(Motion.spring) { amount.press(key) }
                } label: {
                    Text(key).font(.num(26)).frame(maxWidth: .infinity, minHeight: 56).contentShape(Capsule())
                }
                .buttonStyle(KeyStyle())
                .accessibilityLabel(key == "⌫" ? "Delete" : key)
            }
        }
    }

    private func chip(_ text: String, on: Bool, action: @escaping () -> Void) -> some View {
        Button { withAnimation(Motion.spring) { action() } } label: { chipLabel(text, on: on) }
            .buttonStyle(PressStyle())
            .accessibilityAddTraits(on ? .isSelected : [])
    }

    private func chipLabel(_ text: String, on: Bool) -> some View {
        Text(text)
            .foregroundStyle(on ? .white : Theme.fg)
            .padding(.horizontal, 14)
            .frame(minHeight: 40)
            .background(on ? Theme.tint : Theme.card, in: Capsule())
            .overlay(Capsule().strokeBorder(on ? Theme.tint : Theme.line))
    }

    private func save() {
        store.addExpense(amountPaise: amount.paise, account: chosenAccount, paidFrom: chosenSource,
                         mode: chosenMode, note: note.trimmingCharacters(in: .whitespacesAndNewlines))
        withAnimation(Motion.bouncy) { saved = true; amount = AmountInput() }
        note = ""
        typingNote = false
        Task {
            try? await Task.sleep(for: .seconds(1.2))
            withAnimation { saved = false }
        }
    }
}

private struct KeyStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .background(configuration.isPressed ? Theme.tile : .clear, in: Capsule())
            .scaleEffect(configuration.isPressed ? 0.94 : 1)
            .animation(Motion.bouncy, value: configuration.isPressed)
    }
}
