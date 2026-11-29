import SwiftData
import SwiftUI
import UIKit
import UserNotifications
import OstraCore

/// Bills, EMIs and reminders the computer says are due in the next 60 days, nearest first.
/// Read only: they are marked paid on the computer, and the next sync takes them off here.
struct DueView: View {
    @Environment(Store.self) private var store

    var body: some View {
        Group {
            if let snapshot = store.snapshot {
                let groups = DueList.groups(snapshot.reminders, now: store.now)
                if groups.isEmpty {
                    ContentUnavailableView("Nothing due", systemImage: "checkmark.circle",
                                           description: Text("Nothing is due in the next 60 days."))
                        .background(Theme.page)
                } else {
                    list(groups)
                }
            } else {
                ContentUnavailableView("Nothing yet", systemImage: "calendar",
                                       description: Text("Bills and EMIs appear after the first sync with your computer."))
                    .background(Theme.page)
            }
        }
        .navigationTitle("Due")
    }

    private func list(_ groups: [DueList.Group]) -> some View {
        Page {
            ForEach(groups, id: \.title) { group in
                Section {
                    ForEach(group.items) { row($0, overdue: group.title == "Overdue") }
                } header: {
                    HStack {
                        Text(group.title)
                        Spacer()
                        if group.outPaise > 0 {
                            Text(Money.format(group.outPaise, decimals: false)).font(.num(12))
                        }
                    }
                } footer: {
                    if group.title == groups.last?.title {
                        Text("Mark a bill paid on the computer. \(store.syncedText).")
                    }
                }
            }
        }
    }

    private func row(_ item: Snapshot.Reminder, overdue: Bool) -> some View {
        LabeledContent {
            if let amount = item.amountPaise {
                Text(Money.format(amount))
                    .font(.num(15))
                    .foregroundStyle(DueList.isOut(item) ? Theme.fg : Theme.pos)
            }
        } label: {
            Text(item.title)
            Text("\(DueList.label(item.kind)), \(shortDate(item.dueDate)), \(store.dueIn(item.dueDate))")
                .foregroundStyle(overdue ? Theme.neg : Theme.muted)
        }
        .accessibilityElement(children: .combine)
    }
}

/// Sync, reminders and pairing. Everything about the books themselves is changed on the computer.
struct SettingsView: View {
    @Environment(Store.self) private var store
    @Environment(\.openURL) private var openURL
    @Environment(\.scenePhase) private var scenePhase
    @Query(filter: #Predicate<OutboxItem> { $0.state == "waiting" }) private var waiting: [OutboxItem]
    @State private var syncing = false
    @State private var confirmPair = false
    @State private var notifications: UNAuthorizationStatus?

    var body: some View {
        Page {
            Section {
                LabeledContent("Status", value: store.syncedText)
                LabeledContent("Waiting to send", value: waiting.isEmpty ? "Nothing" : "\(waiting.count)")
                Button {
                    syncing = true
                    Task {
                        await store.sync()
                        syncing = false
                    }
                } label: {
                    HStack {
                        Text("Sync now")
                        Spacer()
                        if syncing { ProgressView() }
                    }
                }
                .disabled(syncing)
            } header: {
                Text("Computer")
            } footer: {
                Text("Syncs over your home Wi-Fi while Ostra is open on the computer. Entries made away from home wait on this phone.")
            }

            Section {
                LabeledContent("Bill reminders", value: notificationText)
                if notifications == .denied {
                    Button("Turn on in Settings") {
                        if let url = URL(string: UIApplication.openNotificationSettingsURLString) { openURL(url) }
                    }
                } else if notifications == .notDetermined {
                    Button("Allow reminders") {
                        Task {
                            _ = try? await UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound])
                            await readNotifications()
                            await store.sync()
                        }
                    }
                }
            } header: {
                Text("Reminders")
            } footer: {
                Text("9 AM three days before a bill is due, and 9 AM on the day.")
            }

            Section {
                LabeledContent("Phone name", value: UIDevice.current.name)
                Button("Pair with the computer again") { confirmPair = true }
            } header: {
                Text("This phone")
            } footer: {
                Text("Pair again after a new computer, a new sync password, or if this phone was removed on the computer. Entries waiting here are kept.")
            }

            Section {
                LabeledContent("Version", value: version)
            }
        }
        .navigationTitle("Settings")
        .confirmationDialog("Pair with the computer again?", isPresented: $confirmPair, titleVisibility: .visible) {
            Button("Pair again") { store.restartOnboarding() }
        } message: {
            Text("You'll scan a new code on the computer and enter the sync password.")
        }
        .task { await readNotifications() }
        .onChange(of: scenePhase) { _, phase in
            if phase == .active { Task { await readNotifications() } }
        }
    }

    private var notificationText: String {
        switch notifications {
        case .authorized, .provisional, .ephemeral: "On"
        case .denied: "Off"
        case .notDetermined: "Not asked yet"
        default: ""
        }
    }

    private var version: String {
        let info = Bundle.main.infoDictionary
        let short = info?["CFBundleShortVersionString"] as? String ?? "?"
        let build = info?["CFBundleVersion"] as? String ?? "?"
        return "\(short) (\(build))"
    }

    private func readNotifications() async {
        notifications = await UNUserNotificationCenter.current().notificationSettings().authorizationStatus
    }
}
