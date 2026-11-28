import SwiftUI

@main
struct TiskarnyApp: App {
    @UIApplicationDelegateAdaptor(AppDelegate.self) private var appDelegate
    @StateObject private var session = SessionStore()
    @StateObject private var router = NavigationRouter.shared
    @Environment(\.scenePhase) private var scenePhase

    var body: some Scene {
        WindowGroup {
            RootView()
                .environmentObject(session)
                .environmentObject(router)
                .task {
                    if session.isLoggedIn {
                        await PushRegistration.shared.requestAuthorizationAndRegister()
                        await PushRegistration.shared.syncWithServerIfPossible()
                    }
                }
                .onOpenURL { url in
                    router.handleOpenURL(url)
                }
                .onChange(of: scenePhase) { _, phase in
                    guard phase == .active, session.isLoggedIn else { return }
                    Task {
                        await PushRegistration.shared.syncWithServerIfPossible()
                    }
                }
        }
    }
}

struct RootView: View {
    @EnvironmentObject private var session: SessionStore
    @EnvironmentObject private var router: NavigationRouter

    var body: some View {
        Group {
            if session.isLoggedIn {
                MainTabView()
            } else {
                LoginView()
            }
        }
        .onReceive(NotificationCenter.default.publisher(for: .tiskarnyVpnStatusChanged)) { notice in
            let connected = notice.userInfo?["connected"] as? Bool ?? false
            guard connected, session.isLoggedIn else { return }
            Task {
                await session.refreshAll()
                await PushRegistration.shared.syncWithServerIfPossible()
            }
        }
    }
}

struct MainTabView: View {
    @EnvironmentObject private var session: SessionStore
    @EnvironmentObject private var router: NavigationRouter

    /// Stejně jako web: jen nepřečtené varování/kritické, ne počet problémových tiskáren.
    private var alertsBadge: Int? {
        let unread = session.alerts.filter {
            !$0.isRead && ($0.severity == "warning" || $0.severity == "critical")
        }.count
        return unread > 0 ? unread : nil
    }

    var body: some View {
        TabView(selection: $router.selectedTab) {
            PrinterListView()
                .tabItem { Label("Tiskárny", systemImage: "printer.fill") }
                .tag(AppTab.printers)

            AlertsView()
                .tabItem { Label("Události", systemImage: "bell.fill") }
                .badge(alertsBadge ?? 0)
                .tag(AppTab.alerts)

            SettingsView()
                .tabItem { Label("Nastavení", systemImage: "gearshape.fill") }
                .tag(AppTab.settings)
        }
    }
}
