import SwiftData
import SwiftUI
import UserNotifications

@main
struct OstraApp: App {
    private let container: ModelContainer
    @State private var store: Store
    @Environment(\.scenePhase) private var phase

    init() {
        let demo = ProcessInfo.processInfo.arguments.contains("-demo")
        let container = try! ModelContainer(for: OutboxItem.self,
                                            configurations: ModelConfiguration(isStoredInMemoryOnly: demo))
        self.container = container
        _store = State(initialValue: Store(context: container.mainContext, demo: demo))
        UNUserNotificationCenter.current().delegate = Banner.shared
    }

    var body: some Scene {
        WindowGroup {
            RootView()
                .environment(store)
                .tint(Theme.tint)
                .foregroundStyle(Theme.fg)
                #if DEBUG
                .task { await store.debugPair() }
                #endif
        }
        .modelContainer(container)
        .onChange(of: phase) { _, new in
            if new == .active { Task { await store.sync() } }
            if new == .background { Refresh.schedule() }
        }
        .backgroundTask(.appRefresh(Refresh.id)) {
            await Refresh.schedule()
            await store.sync()
        }
    }
}

/// Show due reminders even while Ostra is open.
final class Banner: NSObject, UNUserNotificationCenterDelegate {
    static let shared = Banner()
    func userNotificationCenter(_ center: UNUserNotificationCenter,
                                willPresent notification: UNNotification) async -> UNNotificationPresentationOptions {
        [.banner, .sound]
    }
}
