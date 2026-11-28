import Foundation
import WidgetKit

@MainActor
final class SessionStore: ObservableObject {
    @Published var baseURLText: String
    @Published private(set) var isLoggedIn: Bool
    @Published var summary: SummaryDto?
    @Published var printers: [PrinterListItemDto] = []
    @Published var alerts: [AlertDto] = []
    @Published var loginError: String?
    @Published var refreshError: String?
    @Published var isLoading = false
    @Published private(set) var isStale = false
    @Published private(set) var lastUpdated: Date?

    private var token: String?

    /// Kompatibilita se staršími view — chyba obnovení dat.
    var errorMessage: String? {
        get { refreshError ?? loginError }
        set { refreshError = newValue }
    }

    var staleBannerText: String {
        if let lastUpdated {
            let when = lastUpdated.formatted(date: .omitted, time: .shortened)
            return "Offline · data z \(when). Zapněte WireGuard pro obnovení."
        }
        return "Offline · poslední známá data. Zapněte WireGuard pro obnovení."
    }

    init() {
        let defaults = AppGroup.defaults
        let storedURL = defaults.string(forKey: AppGroup.baseURLKey) ?? ""
        let storedToken = defaults.string(forKey: AppGroup.tokenKey)
        baseURLText = storedURL
        token = storedToken
        isLoggedIn = !(storedToken ?? "").isEmpty && !storedURL.isEmpty
        lastUpdated = AppGroup.cacheUpdatedAt
        if lastUpdated != nil {
            isStale = true
        }
        if let data = defaults.data(forKey: AppGroup.summaryKey),
           let cached = try? JSONDecoder.iso8601.decode(SummaryDto.self, from: data) {
            summary = cached
        }
        if let data = defaults.data(forKey: AppGroup.printersKey),
           let cached = try? JSONDecoder.iso8601.decode([PrinterListItemDto].self, from: data) {
            printers = cached
        }
        if let data = defaults.data(forKey: AppGroup.alertsKey),
           let cached = try? JSONDecoder.iso8601.decode([AlertDto].self, from: data) {
            alerts = cached
        }
    }

    func login(password: String) async {
        loginError = nil
        refreshError = nil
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
            loginError = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription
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
        isStale = false
        lastUpdated = nil
        loginError = nil
        refreshError = nil
        let defaults = AppGroup.defaults
        defaults.removeObject(forKey: AppGroup.tokenKey)
        defaults.removeObject(forKey: AppGroup.summaryKey)
        defaults.removeObject(forKey: AppGroup.printersKey)
        defaults.removeObject(forKey: AppGroup.problemsKey)
        defaults.removeObject(forKey: AppGroup.alertsKey)
        defaults.removeObject(forKey: AppGroup.cacheUpdatedAtKey)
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
        refreshError = nil
        isLoading = true
        defer { isLoading = false }
        do {
            let client = try makeClient()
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
                refreshError = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription
            }

            isStale = false
            lastUpdated = .now
            cacheForWidget()
            WidgetCenter.shared.reloadAllTimelines()
        } catch {
            // Ponechat cache — offline režim
            if summary != nil || !printers.isEmpty {
                isStale = true
            }
            refreshError = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription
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

    func cachedListItem(id: UUID) -> PrinterListItemDto? {
        printers.first { $0.id == id }
            ?? AppGroup.loadProblems().first { $0.id == id }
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
            let problems = printers.filter { ["error", "warning", "offline"].contains($0.status) }
            if let problemData = try? encoder.encode(problems) {
                defaults.set(problemData, forKey: AppGroup.problemsKey)
            }
        }
        if let data = try? encoder.encode(alerts) {
            defaults.set(data, forKey: AppGroup.alertsKey)
        }
        if let lastUpdated {
            AppGroup.setCacheUpdatedAt(lastUpdated)
        }
    }
}
