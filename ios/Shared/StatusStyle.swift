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

    /// SNMP / server: black, cyan, magenta, yellow, …
    static func supplyColor(for color: String) -> Color {
        switch color.lowercased() {
        case "black", "k":
            return Color(red: 0.15, green: 0.15, blue: 0.15)
        case "cyan", "c":
            return Color(red: 0.0, green: 0.72, blue: 0.83)
        case "magenta", "m":
            return Color(red: 0.85, green: 0.12, blue: 0.55)
        case "yellow", "y":
            return Color(red: 0.95, green: 0.8, blue: 0.05)
        case "blue":
            return .blue
        case "red":
            return .red
        case "green":
            return .green
        case "white":
            return Color(white: 0.92)
        default:
            return .secondary
        }
    }

    static func tonerLevelColor(_ percent: Int) -> Color {
        if percent <= 5 { return .red }
        if percent <= 15 { return .orange }
        return .primary
    }
}

struct StatusBadge: View {
    let status: String
    let label: String
    var compact: Bool = false

    var body: some View {
        Text(label)
            .font(compact ? .caption2.weight(.semibold) : .caption.weight(.semibold))
            .padding(.horizontal, compact ? 6 : 8)
            .padding(.vertical, compact ? 2 : 3)
            .foregroundStyle(StatusStyle.color(for: status))
            .background(StatusStyle.color(for: status).opacity(0.15), in: Capsule())
            .lineLimit(1)
    }
}
