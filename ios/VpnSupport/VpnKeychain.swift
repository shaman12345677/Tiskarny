import Foundation
import Security

enum VpnKeychain {
    enum KeychainError: LocalizedError {
        case status(OSStatus)

        var errorDescription: String? {
            switch self {
            case .status(let status):
                let msg = SecCopyErrorMessageString(status, nil) as String? ?? "OSStatus \(status)"
                return "Keychain: \(msg)"
            }
        }
    }

    /// Access group must match entitlements (`$(AppIdentifierPrefix)group…`).
    private static var accessGroup: String? {
        if let seed = bundleSeedID() {
            return "\(seed).\(AppGroupConstants.id)"
        }
        return AppGroupConstants.id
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

    static func saveConfig(_ value: String, account: String = "tunnel") throws -> Data {
        deleteConfig(account: account)
        let data = Data(value.utf8)
        var query: [CFString: Any] = [
            kSecClass: kSecClassGenericPassword,
            kSecAttrService: AppGroupConstants.keychainService,
            kSecAttrAccount: account,
            kSecAttrAccessible: kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly,
            kSecValueData: data,
            kSecReturnPersistentRef: true
        ]
        if let accessGroup {
            query[kSecAttrAccessGroup] = accessGroup
        }

        var result: CFTypeRef?
        var status = SecItemAdd(query as CFDictionary, &result)
        if status == errSecMissingEntitlement || status == errSecParam {
            query.removeValue(forKey: kSecAttrAccessGroup)
            status = SecItemAdd(query as CFDictionary, &result)
        }
        guard status == errSecSuccess, let ref = result as? Data else {
            throw KeychainError.status(status)
        }
        return ref
    }

    static func load(persistentRef: Data) -> String? {
        var result: CFTypeRef?
        let status = SecItemCopyMatching([
            kSecValuePersistentRef: persistentRef,
            kSecReturnData: true
        ] as CFDictionary, &result)
        guard status == errSecSuccess, let data = result as? Data else { return nil }
        return String(data: data, encoding: .utf8)
    }

    static func loadConfig(account: String = "tunnel") -> String? {
        var query: [CFString: Any] = [
            kSecClass: kSecClassGenericPassword,
            kSecAttrService: AppGroupConstants.keychainService,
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

    static func deleteConfig(account: String = "tunnel") {
        var query: [CFString: Any] = [
            kSecClass: kSecClassGenericPassword,
            kSecAttrService: AppGroupConstants.keychainService,
            kSecAttrAccount: account
        ]
        if let accessGroup {
            query[kSecAttrAccessGroup] = accessGroup
        }
        SecItemDelete(query as CFDictionary)
        query.removeValue(forKey: kSecAttrAccessGroup)
        SecItemDelete(query as CFDictionary)
    }
}
