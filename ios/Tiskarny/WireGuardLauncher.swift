import UIKit

enum WireGuardLauncher {
    static let shortcutNameKey = "wireguardShortcutName"
    /// Musí sedět s názvem zkratky ve Spoustovači (u vás „Wireguard“).
    static let defaultShortcutName = "Wireguard"

    static var shortcutName: String {
        get {
            let stored = AppGroup.defaults.string(forKey: shortcutNameKey)?
                .trimmingCharacters(in: .whitespacesAndNewlines)
            if let stored, !stored.isEmpty { return stored }
            return defaultShortcutName
        }
        set {
            AppGroup.defaults.set(newValue.trimmingCharacters(in: .whitespacesAndNewlines), forKey: shortcutNameKey)
        }
    }

    /// Spustí zkratku ve Spoustovači. VPN přímo přepnout jiná app nemůže.
    @MainActor
    static func open(completion: ((String) -> Void)? = nil) {
        let urls = shortcutURLs()
        openFirst(urls) { opened in
            if opened {
                completion?(
                    "Spouštím zkratku „\(shortcutName)“. Pokud se VPN nepřipojí, otevřete Spoustovače na iPhonu, zkratku spusťte ručně a u akce VPN znovu vyberte tunel „skola wire“."
                )
            } else {
                openVPNFallback(completion: completion)
            }
        }
    }

    @MainActor
    private static func openVPNFallback(completion: ((String) -> Void)?) {
        // App-prefs na novém iOS často nic neudělá — raději Spoustovače / WireGuard v App Store.
        let fallbacks = [
            URL(string: "shortcuts://"),
            URL(string: "https://apps.apple.com/app/wireguard/id1441195209")
        ].compactMap { $0 }

        openFirst(fallbacks) { opened in
            if opened {
                completion?(
                    "Nepodařilo se spustit zkratku „\(shortcutName)“. Ověřte název ve Spoustovačích a že je zkratka na iPhonu (iCloud)."
                )
            } else {
                completion?("Nepodařilo se otevřít Spoustovače ani App Store.")
            }
        }
    }

    private static func shortcutURLs() -> [URL] {
        let raw = shortcutName
        let encoded = raw.addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed) ?? raw
        return [
            URL(string: "shortcuts://x-callback-url/run-shortcut?name=\(encoded)"),
            URL(string: "shortcuts://run-shortcut?name=\(encoded)")
        ].compactMap { $0 }
    }

    @MainActor
    private static func openFirst(_ urls: [URL], done: @escaping (Bool) -> Void) {
        guard let first = urls.first else {
            done(false)
            return
        }
        // canOpenURL nepoužívat jako podmínku — na iOS často lže a přeskočí Spoustovač.
        UIApplication.shared.open(first, options: [.universalLinksOnly: false]) { ok in
            if ok {
                done(true)
            } else {
                openFirst(Array(urls.dropFirst()), done: done)
            }
        }
    }
}
