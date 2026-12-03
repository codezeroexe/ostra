import SwiftUI

/// Placeholders: these two screens have no approved mock-up yet.
struct DueView: View {
    var body: some View {
        ContentUnavailableView("Due", systemImage: "calendar", description: Text("This screen is not designed yet."))
            .background(Theme.page)
            .navigationTitle("Due")
    }
}

struct SettingsView: View {
    @Environment(Store.self) private var store

    var body: some View {
        Page {
            Section {
                Button("Pair with the computer again") { store.restartOnboarding() }
            } footer: {
                Text("The rest of this screen is not designed yet.")
            }
        }
        .navigationTitle("Settings")
    }
}
