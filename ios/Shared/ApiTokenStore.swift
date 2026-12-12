import Foundation
import Security

/// API Bearer token v Keychain (sdílená access group s widgetem), s migrací z UserDefaults.
enum ApiTokenStore {
    private static let service = "cz.samek.tiskarny.api"
    private static let account = "bearer"

    private static var accessGroup: String? {
        if let seed = bundleSeedID() {
            return "\(seed).\(AppGroup.id)"
        }
        return AppGroup.id
    }

    private static func bundleSeedID() -> String? {
        let query: [CFString: Any] = [
            kSecClass: kSecClassGenericPassword,
            kSecAttrAccount: "bundleSeedID",
            kSecAttrService: "",
            kSecReturnAttributes: true
        ]
        var result: CFTypeRef?
        var status = SecItemCopyMatching(query as CFDictionary, &result)
        if status == errSecItemNotFound {
            status = SecItemAdd(query as CFDictionary, &result)
        }
        guard status == errSecSuccess,
              let dict = result as? [CFString: Any],
              let accessGroup = dict[kSecAttrAccessGroup] as? String,
              let seed = accessGroup.split(separator: ".").first else {
            return nil
        }
        return String(seed)
    }

    static func load() -> String? {
        if let fromKeychain = readKeychain(), !fromKeychain.isEmpty {
            return fromKeychain
        }
        // Migrace ze staršího UserDefaults.
        if let legacy = AppGroup.defaults.string(forKey: AppGroup.tokenKey), !legacy.isEmpty {
            save(legacy)
            AppGroup.defaults.removeObject(forKey: AppGroup.tokenKey)
            return legacy
        }
        return nil
    }

    static func save(_ token: String?) {
        delete()
        guard let token, !token.isEmpty, let data = token.data(using: .utf8) else { return }
        var query: [CFString: Any] = [
            kSecClass: kSecClassGenericPassword,
            kSecAttrService: service,
            kSecAttrAccount: account,
            kSecAttrAccessible: kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly,
            kSecValueData: data
        ]
        if let accessGroup {
            query[kSecAttrAccessGroup] = accessGroup
        }
        var status = SecItemAdd(query as CFDictionary, nil)
        if status == errSecMissingEntitlement || status == errSecParam {
            query.removeValue(forKey: kSecAttrAccessGroup)
            status = SecItemAdd(query as CFDictionary, nil)
        }
        // Záloha do App Group jen pokud Keychain selže (nemělo by).
        if status != errSecSuccess {
            AppGroup.defaults.set(token, forKey: AppGroup.tokenKey)
        } else {
            AppGroup.defaults.removeObject(forKey: AppGroup.tokenKey)
        }
    }

    static func delete() {
        var query: [CFString: Any] = [
            kSecClass: kSecClassGenericPassword,
            kSecAttrService: service,
            kSecAttrAccount: account
        ]
        if let accessGroup {
            query[kSecAttrAccessGroup] = accessGroup
        }
        SecItemDelete(query as CFDictionary)
        query.removeValue(forKey: kSecAttrAccessGroup)
        SecItemDelete(query as CFDictionary)
        AppGroup.defaults.removeObject(forKey: AppGroup.tokenKey)
    }

    private static func readKeychain() -> String? {
        var query: [CFString: Any] = [
            kSecClass: kSecClassGenericPassword,
            kSecAttrService: service,
            kSecAttrAccount: account,
            kSecReturnData: true,
            kSecMatchLimit: kSecMatchLimitOne
        ]
        if let accessGroup {
            query[kSecAttrAccessGroup] = accessGroup
        }
        var result: CFTypeRef?
        var status = SecItemCopyMatching(query as CFDictionary, &result)
        if status != errSecSuccess {
            query.removeValue(forKey: kSecAttrAccessGroup)
            status = SecItemCopyMatching(query as CFDictionary, &result)
        }
        guard status == errSecSuccess, let data = result as? Data else { return nil }
        return String(data: data, encoding: .utf8)
    }
}
