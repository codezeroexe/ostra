import SwiftUI

enum AppTab: String { case home = "Home", insights = "Insights", due = "Due", settings = "Settings" }

struct RootView: View {
    @Environment(Store.self) private var store
    @State private var tab = AppTab(rawValue: UserDefaults.standard.string(forKey: "tab") ?? "") ?? .home
    @State private var adding = ProcessInfo.processInfo.arguments.contains("-add")

    var body: some View {
        if store.onboarded {
            tabs
                .sheet(isPresented: $adding) { AddExpenseView() }
                .sensoryFeedback(.selection, trigger: tab)
        } else {
            OnboardingView()
        }
    }

    @ViewBuilder
    private var tabs: some View {
        let view = TabView(selection: $tab) {
            screen(.home, "house") { HomeView() }
            screen(.insights, "chart.bar") { InsightsView() }
            screen(.due, "calendar") { DueView() }
            screen(.settings, "gearshape") { SettingsView() }
        }
        // The bar above the tabs keeps the one main action under the thumb.
        if #available(iOS 26.0, *) {
            view.tabViewBottomAccessory {
                Button { adding = true } label: {
                    Label("Add expense", systemImage: "plus.circle.fill")
                        .font(.headline)
                        .foregroundStyle(.white)
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                        .background(Theme.tint, in: Capsule())
                        .contentShape(Capsule())
                }
            }
        } else {
            view
        }
    }

    private func screen(_ item: AppTab, _ icon: String, @ViewBuilder content: () -> some View) -> some View {
        NavigationStack {
            content()
                .toolbar {
                    // Before iOS 26 there is no bar above the tabs.
                    if #unavailable(iOS 26.0) {
                        ToolbarItem(placement: .primaryAction) {
                            Button("Add expense", systemImage: "plus") { adding = true }
                        }
                    }
                }
        }
        .tabItem { Label(item.rawValue, systemImage: icon) }
        .tag(item)
    }
}

/// A grouped list in the desktop app's colours, pull to sync.
struct Page<Content: View>: View {
    @Environment(Store.self) private var store
    @ViewBuilder var content: Content

    var body: some View {
        List {
            content.listRowBackground(Theme.card)
        }
        .listStyle(.insetGrouped)
        .listSectionSpacing(.compact)
        .scrollContentBackground(.hidden)
        .background(Theme.page)
        .refreshable { await store.sync() }
    }
}
