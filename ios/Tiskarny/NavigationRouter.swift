import Foundation

enum AppTab: Int, Hashable {
    case printers = 0
    case alerts = 1
    case settings = 2
}

@MainActor
final class NavigationRouter: ObservableObject {
    static let shared = NavigationRouter()

    @Published var selectedTab: AppTab = .printers
    @Published var printerPath: [UUID] = []

    func openPrinter(_ id: UUID) {
        selectedTab = .printers
        printerPath = [id]
    }

    func openAlerts() {
        selectedTab = .alerts
        printerPath = []
    }

    func handlePushUserInfo(_ userInfo: [AnyHashable: Any]) {
        guard let root = userInfo["tiskarny"] as? [String: Any] else { return }
        let screen = (root["screen"] as? String)?.lowercased()
        if let idString = root["printerId"] as? String, let id = UUID(uuidString: idString) {
            openPrinter(id)
            return
        }
        if let problems = root["problems"] as? [[String: Any]],
           let first = problems.first,
           let idString = first["id"] as? String,
           let id = UUID(uuidString: idString),
           screen != "alerts" {
            openPrinter(id)
            return
        }
        if screen == "alerts" {
            openAlerts()
        }
    }

    func handleOpenURL(_ url: URL) {
        guard url.scheme == "tiskarny" else { return }
        let host = (url.host ?? "").lowercased()
        let path = url.path.trimmingCharacters(in: CharacterSet(charactersIn: "/"))
        if host == "printer" || host == "tiskarna" {
            if let id = UUID(uuidString: path) {
                openPrinter(id)
            }
            return
        }
        if host == "alerts" || host == "udalosti" {
            openAlerts()
            return
        }
        if host == "home" || host.isEmpty {
            selectedTab = .printers
            printerPath = []
        }
    }
}
