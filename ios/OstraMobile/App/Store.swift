import BackgroundTasks
import SwiftData
import SwiftUI
import UserNotifications
import OstraCore

/// An entry saved on the phone, kept until the computer confirms it.
@Model
final class OutboxItem {
    @Attribute(.unique) var uuid: String
    var json: Data
    var createdAt: Date
    var title: String
    var amountPaise: Int
    /// waiting, sent or rejected
    var state: String
    var reason: String?
    var number: String?

    init(uuid: String, json: Data, createdAt: Date, title: String, amountPaise: Int, state: String = "waiting") {
        self.uuid = uuid
        self.json = json
        self.createdAt = createdAt
        self.title = title
        self.amountPaise = amountPaise
        self.state = state
    }
}

enum Refresh {
    static let id = "ostra.refresh"

    /// Best effort: iOS decides when, if ever, this runs.
    @MainActor static func schedule() {
        let request = BGAppRefreshTaskRequest(identifier: id)
        request.earliestBeginDate = .now.addingTimeInterval(60 * 60)
        try? BGTaskScheduler.shared.submit(request)
    }
}

@MainActor @Observable
final class Store {
    private(set) var snapshot: Snapshot?
    private(set) var syncedAt: Date?
    private(set) var onboarded: Bool
    private var syncing = false
    private var syncAgain = false
    private var needsPairing = false
    private let context: ModelContext
    private let demo: Bool

    /// Fixed in demo mode so screenshots match the mock-up.
    var now: Date { demo ? Demo.now : .now }

    private static var file: URL { URL.applicationSupportDirectory.appending(path: "snapshot.json") }

    let deviceId: String = {
        if let id = UserDefaults.standard.string(forKey: "deviceId") { return id }
        let id = "iphone-" + UUID().uuidString.prefix(8).lowercased()
        UserDefaults.standard.set(id, forKey: "deviceId")
        return id
    }()

    init(context: ModelContext, demo: Bool) {
        self.context = context
        self.demo = demo
        let onboarding = ProcessInfo.processInfo.arguments.contains("-onboarding")
        onboarded = !onboarding && (demo || UserDefaults.standard.bool(forKey: "onboarded"))
        if demo {
            snapshot = Demo.snapshot
            syncedAt = Demo.now
            Demo.fill(context)
        } else if let data = try? Data(contentsOf: Self.file) {
            snapshot = try? Snapshot.decode(data)
            syncedAt = UserDefaults.standard.object(forKey: "syncedAt") as? Date
        }
    }

    #if DEBUG
    /// Lets a test run pair without a camera: OSTRA_PAIR (the QR text), OSTRA_PASSWORD, OSTRA_ADD.
    func debugPair() async {
        let env = ProcessInfo.processInfo.environment
        guard let text = env["OSTRA_PAIR"], let code = PairingCode(text) else { return }
        do {
            try await pair(code, password: env["OSTRA_PASSWORD"] ?? "")
            finishOnboarding()
            if env["OSTRA_ADD"] != nil {
                addExpense(amountPaise: 45000, account: snapshot?.expenseAccounts.first,
                           paidFrom: snapshot?.paidFromAccounts.first, mode: .upi, note: "Test vegetables")
            }
            await sync()
        } catch {
            NSLog("debug pair failed: %@", "\(error)")
        }
    }
    #endif

    // MARK: Text for the screens

    var syncedText: String {
        if needsPairing { return "Pair again" }
        guard let syncedAt else { return "Not synced yet" }
        let sameDay = Calendar.current.isDate(syncedAt, inSameDayAs: now)
        return "Synced " + syncedAt.formatted(sameDay ? .dateTime.hour().minute() : .dateTime.day().month(.abbreviated))
    }

    func dueIn(_ day: String) -> String {
        let calendar = Calendar.current
        guard let date = Day.date(day),
              let days = calendar.dateComponents([.day], from: calendar.startOfDay(for: now), to: date).day
        else { return "" }
        switch days {
        case ..<0: return "overdue"
        case 0: return "today"
        case 1: return "tomorrow"
        default: return "in \(days) days"
        }
    }

    func status(of item: OutboxItem) -> (text: String, color: Color) {
        if let number = item.number { return (number, Theme.pos) }
        switch item.state {
        case "rejected": return ("Rejected: " + (item.reason ?? "no reason given"), Theme.neg)
        case "sent": return ("Received", Theme.muted)
        default: return ("Waiting", Theme.warn)
        }
    }

    // MARK: Actions

    func addExpense(amountPaise: Int, account: Snapshot.Account?, paidFrom: Snapshot.Account?,
                    mode: Entry.Mode, note: String) {
        let entry = Entry.expense(amountPaise: amountPaise, accountCode: account?.code ?? "",
                                  paidFromCode: paidFrom?.code ?? "", mode: mode, narration: note,
                                  deviceId: deviceId, now: now)
        guard let json = try? entry.json() else { return }
        let title = note.isEmpty ? (account?.name ?? "Expense") : note
        context.insert(OutboxItem(uuid: entry.uuid, json: json, createdAt: now, title: title, amountPaise: amountPaise))
        try? context.save()
        Task { await sync() }
    }

    func pair(_ code: PairingCode, password: String) async throws {
        try await SyncClient.pair(code, password: password, deviceId: deviceId, deviceName: UIDevice.current.name)
        needsPairing = false
    }

    func finishOnboarding() {
        UserDefaults.standard.set(true, forKey: "onboarded")
        withAnimation(Motion.spring) { onboarded = true }
        Task { await sync() }
    }

    func restartOnboarding() {
        withAnimation(Motion.spring) { onboarded = false }
    }

    /// One shot: send what is waiting, fetch the snapshot, stop.
    func sync() async {
        guard !demo, Pairing.load() != nil else { return }
        // An entry saved while a sync is running gets its own pass afterwards.
        if syncing { syncAgain = true; return }
        syncing = true
        defer { syncing = false }
        repeat {
            syncAgain = false
            // Read each pass: the phone may have been paired again meanwhile.
            guard let pairing = Pairing.load() else { return }
            do {
                let (client, probed) = try await SyncClient.connect(pairing)
                defer { client.close() }
                let waiting = try context.fetch(FetchDescriptor<OutboxItem>(predicate: #Predicate { $0.state == "waiting" },
                                                                            sortBy: [SortDescriptor(\.createdAt)]))
                for item in waiting {
                    do {
                        let rejected = try await client.send(item.json)
                        item.state = rejected == nil ? "sent" : "rejected"
                        item.reason = rejected
                        try context.save()
                    } catch SyncError.failed {
                        continue  // one entry the computer cannot take must not hold back the rest
                    }
                }
                // Ask again only if something was sent since the probe.
                if waiting.isEmpty, let probed {
                    try await apply(probed)
                } else {
                    try await apply(try await client.snapshot())
                }
                needsPairing = false
            } catch SyncError.unpaired {
                needsPairing = true
                return
            } catch {
                return  // not at home or the computer is off: entries stay waiting
            }
        } while syncAgain
    }

    private func apply(_ data: Data) async throws {
        let new = try Snapshot.decode(data)
        try FileManager.default.createDirectory(at: .applicationSupportDirectory, withIntermediateDirectories: true)
        try data.write(to: Self.file, options: .atomic)
        let all = try context.fetch(FetchDescriptor<OutboxItem>())
        for status in new.inboxStatus {
            guard let item = all.first(where: { $0.uuid == status.uuid }) else { continue }
            item.number = status.number
            if status.status == "rejected" { item.state = "rejected"; item.reason = status.reason }
        }
        try context.save()
        withAnimation(Motion.spring) {
            snapshot = new
            syncedAt = .now
        }
        UserDefaults.standard.set(Date.now, forKey: "syncedAt")
        // Awaited, so a background run does not end before the notifications are in place.
        await schedule(new.reminders)
    }

    /// Replace this phone's due notifications with what the snapshot says now.
    private func schedule(_ reminders: [Snapshot.Reminder]) async {
        let center = UNUserNotificationCenter.current()
        let planned = ReminderPlan.notifications(for: reminders, now: .now)
        let pending = await center.pendingNotificationRequests().map(\.identifier)
        center.removePendingNotificationRequests(withIdentifiers: ReminderPlan.stale(pending: pending, planned: planned))
        for item in planned {
            let content = UNMutableNotificationContent()
            content.title = item.title
            content.body = item.body
            content.sound = .default
            // The same id replaces the earlier request.
            try? await center.add(UNNotificationRequest(identifier: item.id, content: content,
                trigger: UNCalendarNotificationTrigger(dateMatching: item.fire, repeats: false)))
        }
    }
}
