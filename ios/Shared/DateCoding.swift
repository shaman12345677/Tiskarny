import Foundation

enum DateCoding {
    /// ASP.NET `Results.Json` často posílá `2024-11-26T12:00:00` bez `Z` / offsetu.
    nonisolated static func decodeISO8601(_ decoder: Decoder) throws -> Date {
        let container = try decoder.singleValueContainer()
        let raw = try container.decode(String.self)
        if let date = parse(raw) {
            return date
        }
        throw DecodingError.dataCorruptedError(in: container, debugDescription: "Bad date \(raw)")
    }

    nonisolated static func parse(_ raw: String) -> Date? {
        let text = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !text.isEmpty else { return nil }

        let withFraction = ISO8601DateFormatter()
        withFraction.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        let plain = ISO8601DateFormatter()
        plain.formatOptions = [.withInternetDateTime]
        if let date = withFraction.date(from: text) ?? plain.date(from: text) {
            return date
        }

        // Bez časové zóny → ber jako UTC
        let normalized: String = {
            if text.contains("T") {
                if text.hasSuffix("Z") || text.contains("+") || timezoneOffsetPresent(text) {
                    return text
                }
                return text + "Z"
            }
            return text + "T00:00:00Z"
        }()

        if let date = withFraction.date(from: normalized) ?? plain.date(from: normalized) {
            return date
        }

        let fallbacks = [
            "yyyy-MM-dd'T'HH:mm:ss.SSSSSS",
            "yyyy-MM-dd'T'HH:mm:ss.SSS",
            "yyyy-MM-dd'T'HH:mm:ss",
            "yyyy-MM-dd HH:mm:ss",
            "yyyy-MM-dd"
        ]
        let df = DateFormatter()
        df.locale = Locale(identifier: "en_US_POSIX")
        df.timeZone = TimeZone(secondsFromGMT: 0)
        for format in fallbacks {
            df.dateFormat = format
            if let date = df.date(from: text) {
                return date
            }
        }
        return nil
    }

    /// `-05:00` / `+01:00` za časem (ne minus uvnitř data).
    private nonisolated static func timezoneOffsetPresent(_ text: String) -> Bool {
        guard let tIndex = text.firstIndex(of: "T") else { return false }
        let afterT = text[tIndex...]
        return afterT.range(of: #"[+-]\d{2}:\d{2}$"#, options: .regularExpression) != nil
    }
}

extension JSONDecoder {
    static var iso8601: JSONDecoder {
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .custom { @Sendable decoder in
            try DateCoding.decodeISO8601(decoder)
        }
        return decoder
    }
}

extension JSONEncoder {
    static var iso8601: JSONEncoder {
        let encoder = JSONEncoder()
        encoder.dateEncodingStrategy = .iso8601
        return encoder
    }
}
