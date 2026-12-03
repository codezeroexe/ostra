import SwiftUI
import OstraCore

struct AddExpenseView: View {
    @Environment(Store.self) private var store
    @Environment(\.dismiss) private var dismiss
    @State private var text = ""
    @State private var account = ""
    @State private var paidFrom = ""
    @State private var mode: Entry.Mode?
    @State private var note = ""
    @State private var saved = 0
    @FocusState private var field: Field?

    private enum Field { case amount, note }

    private var accounts: [Snapshot.Account] { store.snapshot?.expenseAccounts ?? [] }
    private var sources: [Snapshot.Account] { store.snapshot?.paidFromAccounts ?? [] }
    private var chosenAccount: Snapshot.Account? { accounts.first { $0.code == account } ?? accounts.first }
    private var chosenSource: Snapshot.Account? { sources.first { $0.code == paidFrom } ?? sources.first }
    private var chosenMode: Entry.Mode { mode ?? (chosenSource?.kind == "bank" ? .upi : .cash) }
    private var paise: Int { AmountInput(typed: text).paise }

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    TextField("₹0", text: $text)
                        .keyboardType(.decimalPad)
                        .focused($field, equals: .amount)
                        .multilineTextAlignment(.center)
                        .font(.num(48, true, rel: .largeTitle))
                        .onChange(of: text) { _, new in
                            let clean = AmountInput(typed: new).text
                            if clean != new { text = clean }
                        }
                        .accessibilityLabel("Amount in rupees")
                }
                .listRowBackground(Color.clear)

                Section {
                    if accounts.isEmpty {
                        Text("No accounts yet. The computer fills them in when you review the entry.").caption()
                    } else {
                        // Most used first, so the usual one is already picked.
                        Picker("Account", selection: Binding(get: { chosenAccount?.code ?? "" }, set: { account = $0 })) {
                            ForEach(accounts) { Text($0.name).tag($0.code) }
                        }
                        Picker("Paid from", selection: Binding(get: { chosenSource?.code ?? "" },
                                                               set: { paidFrom = $0; mode = nil })) {
                            ForEach(sources) { Text($0.name).tag($0.code) }
                        }
                    }
                    Picker("Payment mode", selection: Binding(get: { chosenMode }, set: { mode = $0 })) {
                        ForEach(Entry.Mode.allCases, id: \.self) {
                            Text($0 == .upi ? "UPI" : $0.rawValue.capitalized).tag($0)
                        }
                    }
                    .pickerStyle(.segmented)
                    TextField("Note (optional)", text: $note)
                        .focused($field, equals: .note)
                        .submitLabel(.done)
                        // The computer refuses entries over 64 KB.
                        .onChange(of: note) { _, new in if new.count > 200 { note = String(new.prefix(200)) } }
                }
                .listRowBackground(Theme.card)
            }
            .scrollContentBackground(.hidden)
            .background(Theme.page)
            .navigationTitle("Add expense")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("Close") { dismiss() } }
            }
            .safeAreaInset(edge: .bottom) {
                Button(action: save) { Text("Save expense").frame(maxWidth: .infinity) }
                    .buttonStyle(.borderedProminent)
                    .controlSize(.large)
                    .disabled(paise == 0)
                    .padding(.horizontal)
                    .padding(.vertical, 8)
            }
            .onAppear { field = .amount }
        }
        .sensoryFeedback(.success, trigger: saved)
        .presentationDragIndicator(.visible)
    }

    private func save() {
        store.addExpense(amountPaise: paise, account: chosenAccount, paidFrom: chosenSource,
                         mode: chosenMode, note: note.trimmingCharacters(in: .whitespacesAndNewlines))
        saved += 1
        text = ""
        note = ""
        field = .amount
    }
}
