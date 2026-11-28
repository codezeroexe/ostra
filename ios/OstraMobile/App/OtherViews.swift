import SwiftUI

/// Placeholders: these two screens have no approved mock-up yet.
struct DueView: View {
    var body: some View {
        Page {
            Text("Due").font(.system(size: 24, weight: .semibold))
            Text("This screen is not designed yet.").caption().card()
        }
    }
}

struct SettingsView: View {
    @Environment(Store.self) private var store

    var body: some View {
        Page {
            Text("Settings").font(.system(size: 24, weight: .semibold))
            Text("This screen is not designed yet.").caption().card()
            Button("Pair with the computer again") { store.restartOnboarding() }
                .buttonStyle(PrimaryStyle())
        }
    }
}
