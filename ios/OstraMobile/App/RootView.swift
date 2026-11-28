import SwiftUI

enum Tab: String, CaseIterable { case home = "Home", insights = "Insights", due = "Due", settings = "Settings" }

struct RootView: View {
    @Environment(Store.self) private var store
    @State private var tab = RootView.startTab
    @State private var adding = ProcessInfo.processInfo.arguments.contains("-add")
    @Namespace private var pill

    private static var startTab: Tab {
        Tab(rawValue: UserDefaults.standard.string(forKey: "tab") ?? "") ?? .home
    }

    var body: some View {
        if store.onboarded {
            ZStack(alignment: .bottom) {
                Theme.page.ignoresSafeArea()
                Group {
                    switch tab {
                    case .home: HomeView()
                    case .insights: InsightsView()
                    case .due: DueView()
                    case .settings: SettingsView()
                    }
                }
                .transition(.opacity)
                dock
            }
            .fullScreenCover(isPresented: $adding) { AddExpenseView() }
        } else {
            OnboardingView()
        }
    }

    private var dock: some View {
        HStack(spacing: 10) {
            HStack(spacing: 0) {
                ForEach(Tab.allCases, id: \.self) { item in
                    Button {
                        withAnimation(Motion.spring) { tab = item }
                    } label: {
                        Text(item.rawValue)
                            .font(.system(size: 12, weight: tab == item ? .semibold : .regular))
                            .foregroundStyle(tab == item ? Theme.tint : Theme.fg)
                            .frame(maxWidth: .infinity, minHeight: 46)
                            .background {
                                if tab == item { Capsule().fill(Theme.soft).matchedGeometryEffect(id: "tab", in: pill) }
                            }
                            .contentShape(Capsule())
                    }
                    .buttonStyle(PressStyle())
                    .accessibilityAddTraits(tab == item ? .isSelected : [])
                }
            }
            .padding(5)
            .background(.ultraThinMaterial, in: Capsule())
            .overlay(Capsule().strokeBorder(Theme.line))
            .shadow(color: .black.opacity(0.12), radius: 11, y: 8)

            Button { adding = true } label: {
                Image(systemName: "plus")
                    .font(.system(size: 24, weight: .regular))
                    .foregroundStyle(.white)
                    .frame(width: 58, height: 58)
                    .background(Theme.tint, in: Circle())
                    .shadow(color: Theme.tint.opacity(0.35), radius: 10, y: 8)
            }
            .buttonStyle(PressStyle())
            .accessibilityLabel("Add expense")
        }
        .padding(.horizontal, 16)
        .padding(.bottom, 4)
        .sensoryFeedback(.selection, trigger: tab)
    }
}

/// Scrolling tab page with room for the dock.
struct Page<Content: View>: View {
    @Environment(Store.self) private var store
    @ViewBuilder var content: Content

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 12) { content }
                .padding(.horizontal, 18)
                .padding(.top, 12)
                .padding(.bottom, 100)
        }
        .scrollIndicators(.hidden)
        .refreshable { await store.sync() }
    }
}
