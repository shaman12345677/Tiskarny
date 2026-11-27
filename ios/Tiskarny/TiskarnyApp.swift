import SwiftUI

@main
struct TiskarnyApp: App {
    @UIApplicationDelegateAdaptor(AppDelegate.self) private var appDelegate
    @StateObject private var session = SessionStore()

    var body: some Scene {
        WindowGroup {
            RootView()
                .environmentObject(session)
                .task {
                    if session.isLoggedIn {
                        await PushRegistration.shared.requestAuthorizationAndRegister()
                        await PushRegistration.shared.syncWithServerIfPossible()
                    }
                }
        }
    }
}

struct RootView: View {
    @EnvironmentObject private var session: SessionStore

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
    var body: some View {
        TabView {
            PrinterListView()
                .tabItem { Label("Tiskárny", systemImage: "printer.fill") }
            AlertsView()
                .tabItem { Label("Události", systemImage: "bell.fill") }
            SettingsView()
                .tabItem { Label("Nastavení", systemImage: "gearshape.fill") }
        }
    }
}
