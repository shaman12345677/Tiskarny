import Foundation

enum APIClientError: LocalizedError {
    case notConfigured
    case invalidURL
    case http(Int, String?)
    case decoding
    case transport(String)

    var errorDescription: String? {
        switch self {
        case .notConfigured:
            return "Nejdřív zadejte adresu serveru a heslo."
        case .invalidURL:
            return "Adresa serveru není platná."
        case .http(401, _):
            return "Neplatné přihlášení. Přihlaste se znovu."
        case .http(_, let message):
            return message ?? "Server odpověděl chybou."
        case .decoding:
            return "Nepodařilo se přečíst odpověď ze serveru."
        case .transport:
            return "Nelze spojit se serverem. Je zapnutý WireGuard?"
        }
    }
}

struct APIClient: Sendable {
    var baseURL: URL
    var token: String?

    private static let decoder = JSONDecoder.iso8601

    private static let encoder: JSONEncoder = {
        let encoder = JSONEncoder()
        encoder.keyEncodingStrategy = .useDefaultKeys
        return encoder
    }()

    static func normalizedBaseURL(from text: String) throws -> URL {
        var value = text.trimmingCharacters(in: .whitespacesAndNewlines)
        if value.isEmpty { throw APIClientError.invalidURL }
        if !value.contains("://") {
            value = "http://" + value
        }
        while value.hasSuffix("/") {
            value.removeLast()
        }
        guard let url = URL(string: value), url.host != nil else {
            throw APIClientError.invalidURL
        }
        return url
    }

    func login(password: String) async throws -> LoginResponse {
        struct Body: Encodable { let password: String }
        return try await request(path: "/api/login", method: "POST", body: Body(password: password), authorized: false)
    }

    func logout() async throws {
        struct Ok: Decodable { let ok: Bool? }
        _ = try await request(path: "/api/logout", method: "POST", body: Optional<String>.none as String?, authorized: true) as Ok
    }

    func summary() async throws -> SummaryDto {
        try await request(path: "/api/summary", method: "GET", body: Optional<String>.none as String?, authorized: true)
    }

    func printers() async throws -> [PrinterListItemDto] {
        try await request(path: "/api/printers", method: "GET", body: Optional<String>.none as String?, authorized: true)
    }

    func printer(id: UUID) async throws -> PrinterDetailDto {
        try await request(path: "/api/printers/\(id.uuidString)", method: "GET", body: Optional<String>.none as String?, authorized: true)
    }

    func alerts(limit: Int = 50) async throws -> [AlertDto] {
        try await request(path: "/api/alerts?limit=\(limit)", method: "GET", body: Optional<String>.none as String?, authorized: true)
    }

    func registerDevice(token: String, production: Bool) async throws {
        struct Body: Encodable {
            let token: String
            let production: Bool
        }
        struct Ok: Decodable { let ok: Bool? }
        _ = try await request(
            path: "/api/devices",
            method: "POST",
            body: Body(token: token, production: production),
            authorized: true) as Ok
    }

    func unregisterDevice(token: String) async throws {
        struct Body: Encodable { let token: String }
        struct Ok: Decodable { let ok: Bool? }
        _ = try await request(path: "/api/devices", method: "DELETE", body: Body(token: token), authorized: true) as Ok
    }

    private func request<T: Decodable, B: Encodable>(
        path: String,
        method: String,
        body: B?,
        authorized: Bool
    ) async throws -> T {
        guard let url = URL(string: path, relativeTo: baseURL)?.absoluteURL else {
            throw APIClientError.invalidURL
        }
        var request = URLRequest(url: url)
        request.httpMethod = method
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        request.timeoutInterval = 20
        if authorized {
            guard let token, !token.isEmpty else { throw APIClientError.notConfigured }
            request.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        }
        if let body {
            request.setValue("application/json", forHTTPHeaderField: "Content-Type")
            request.httpBody = try Self.encoder.encode(body)
        }

        let data: Data
        let response: URLResponse
        do {
            (data, response) = try await URLSession.shared.data(for: request)
        } catch {
            throw APIClientError.transport(error.localizedDescription)
        }

        guard let http = response as? HTTPURLResponse else {
            throw APIClientError.transport("Neplatná odpověď")
        }
        guard (200..<300).contains(http.statusCode) else {
            let message = (try? Self.decoder.decode(APIErrorBody.self, from: data))?.error
            throw APIClientError.http(http.statusCode, message)
        }
        do {
            return try Self.decoder.decode(T.self, from: data)
        } catch {
            #if DEBUG
            print("API decode \(path): \(error)")
            #endif
            throw APIClientError.decoding
        }
    }
}
