import Foundation
import WidgetKit

@MainActor
final class SessionStore: ObservableObject {
    @Published var baseURLText: String
    @Published private(set) var isLoggedIn: Bool
    @Published var summary: SummaryDto?
    @Published var printers: [PrinterListItemDto] = []
    @Published var alerts: [AlertDto] = []
    @Published var errorMessage: String?
    @Published var isLoading = false

    private var token: String?

    init() {
        let defaults = AppGroup.defaults
        let storedURL = defaults.string(forKey: AppGroup.baseURLKey) ?? ""
        let storedToken = defaults.string(forKey: AppGroup.tokenKey)
        baseURLText = storedURL
        token = storedToken
        isLoggedIn = !(storedToken ?? "").isEmpty && !storedURL.isEmpty
        if let data = defaults.data(forKey: AppGroup.summaryKey),
           let cached = try? JSONDecoder.iso8601.decode(SummaryDto.self, from: data) {
            summary = cached
        }
        if let data = defaults.data(forKey: AppGroup.printersKey),
           let cached = try? JSONDecoder.iso8601.decode([PrinterListItemDto].self, from: data) {
            printers = cached
        }
    }

    func login(password: String) async {
        errorMessage = nil
        isLoading = true
        defer { isLoading = false }
        do {
            let base = try APIClient.normalizedBaseURL(from: baseURLText)
            let client = APIClient(baseURL: base, token: nil)
            let response = try await client.login(password: password)
            token = response.token
            baseURLText = base.absoluteString
            persistCredentials()
            isLoggedIn = true
            await PushRegistration.shared.requestAuthorizationAndRegister()
            await PushRegistration.shared.syncWithServerIfPossible()
            await refreshAll()
        } catch {
            errorMessage = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription
            isLoggedIn = false
        }
    }

    func logout() async {
        await PushRegistration.shared.unregisterFromServer()
        if let client = try? makeClient() {
            _ = try? await client.logout()
        }
        token = nil
        isLoggedIn = false
        summary = nil
        printers = []
        alerts = []
        AppGroup.defaults.removeObject(forKey: AppGroup.tokenKey)
        AppGroup.defaults.removeObject(forKey: AppGroup.summaryKey)
        AppGroup.defaults.removeObject(forKey: AppGroup.printersKey)
        WidgetCenter.shared.reloadAllTimelines()
    }

    /// Pro registraci push tokenu z AppDelegate (stejné credentials).
    static func pushClient() throws -> APIClient {
        let defaults = AppGroup.defaults
        guard let token = defaults.string(forKey: AppGroup.tokenKey), !token.isEmpty else {
            throw APIClientError.notConfigured
        }
        let baseText = defaults.string(forKey: AppGroup.baseURLKey) ?? ""
        let base = try APIClient.normalizedBaseURL(from: baseText)
        return APIClient(baseURL: base, token: token)
    }

    func refreshAll() async {
        errorMessage = nil
        isLoading = true
        defer { isLoading = false }
        do {
            let client = try makeClient()
            // Odděleně: summary nemá datum → dřív prošlo i když seznam tiskáren padal na Date decode.
            async let summaryTask = Self.capture { try await client.summary() }
            async let printersTask = Self.capture { try await client.printers() }
            async let alertsTask = Self.capture { try await client.alerts() }
            let summaryResult = await summaryTask
            let printersResult = await printersTask
            let alertsResult = await alertsTask

            if case .success(let value) = summaryResult { summary = value }
            if case .success(let value) = printersResult { printers = value }
            if case .success(let value) = alertsResult { alerts = value }

            if case .failure(let error) = printersResult {
                throw error
            }
            if case .failure(let error) = summaryResult {
                throw error
            }
            if case .failure(let error) = alertsResult {
                errorMessage = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription
            }

            cacheForWidget()
            WidgetCenter.shared.reloadAllTimelines()
        } catch {
            errorMessage = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription
            if let apiError = error as? APIClientError, case .http(401, _) = apiError {
                token = nil
                isLoggedIn = false
                AppGroup.defaults.removeObject(forKey: AppGroup.tokenKey)
            }
        }
    }

    func loadPrinter(id: UUID) async throws -> PrinterDetailDto {
        try await makeClient().printer(id: id)
    }

    private func makeClient() throws -> APIClient {
        guard let token, !token.isEmpty else { throw APIClientError.notConfigured }
        let base = try APIClient.normalizedBaseURL(from: baseURLText)
        return APIClient(baseURL: base, token: token)
    }

    private static func capture<T>(_ work: () async throws -> T) async -> Result<T, Error> {
        do {
            return .success(try await work())
        } catch {
            return .failure(error)
        }
    }

    private func persistCredentials() {
        let defaults = AppGroup.defaults
        defaults.set(baseURLText, forKey: AppGroup.baseURLKey)
        defaults.set(token, forKey: AppGroup.tokenKey)
    }

    private func cacheForWidget() {
        let defaults = AppGroup.defaults
        let encoder = JSONEncoder.iso8601
        if let summary, let data = try? encoder.encode(summary) {
            defaults.set(data, forKey: AppGroup.summaryKey)
        }
        if let data = try? encoder.encode(printers) {
            defaults.set(data, forKey: AppGroup.printersKey)
        }
    }
}
