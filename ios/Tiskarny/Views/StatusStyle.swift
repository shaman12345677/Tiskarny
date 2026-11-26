import SwiftUI

enum StatusStyle {
    static func color(for status: String) -> Color {
        switch status {
        case "error": return .red
        case "warning": return .orange
        case "offline": return .purple
        case "disabled": return .secondary
        case "printing", "warmup": return .blue
        case "ready": return .green
        default: return .gray
        }
    }

    static func severityColor(_ severity: String) -> Color {
        switch severity {
        case "critical": return .red
        case "warning": return .orange
        default: return .secondary
        }
    }
}
