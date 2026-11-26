import Foundation
import Security

enum VpnKeychain {
    static func saveConfig(_ value: String, account: String = "tunnel") -> Data? {
        deleteConfig(account: account)
        let data = Data(value.utf8)
        let query: [CFString: Any] = [
            kSecClass: kSecClassGenericPassword,
            kSecAttrService: AppGroupConstants.keychainService,
            kSecAttrAccount: account,
            kSecAttrAccessGroup: AppGroupConstants.id,
            kSecAttrAccessible: kSecAttrAccessibleAfterFirstUnlock,
            kSecValueData: data,
            kSecReturnPersistentRef: true
        ]
        var result: CFTypeRef?
        let status = SecItemAdd(query as CFDictionary, &result)
        guard status == errSecSuccess else { return nil }
        return result as? Data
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
        var result: CFTypeRef?
        let status = SecItemCopyMatching([
            kSecClass: kSecClassGenericPassword,
            kSecAttrService: AppGroupConstants.keychainService,
            kSecAttrAccount: account,
            kSecAttrAccessGroup: AppGroupConstants.id,
            kSecReturnData: true,
            kSecMatchLimit: kSecMatchLimitOne
        ] as CFDictionary, &result)
        guard status == errSecSuccess, let data = result as? Data else { return nil }
        return String(data: data, encoding: .utf8)
    }

    static func deleteConfig(account: String = "tunnel") {
        SecItemDelete([
            kSecClass: kSecClassGenericPassword,
            kSecAttrService: AppGroupConstants.keychainService,
            kSecAttrAccount: account,
            kSecAttrAccessGroup: AppGroupConstants.id
        ] as CFDictionary)
    }
}
