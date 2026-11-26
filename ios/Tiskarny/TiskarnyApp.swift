import SwiftUI

@main
struct TiskarnyApp: App {
    @StateObject private var session = SessionStore()

    var body: some Scene {
        WindowGroup {
            RootView()
                .environmentObject(session)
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
