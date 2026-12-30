import AppKit
import CryptoKit
import SwiftUI

// Match ClawdKit's project_short_name and project_color_rgb without a HUD round trip.
enum ProjectColor {
    static func shortName(workspace: String?, workspacePath: String?) -> String {
        let name = workspace?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        let path = (name.isEmpty || name == "-" ? workspacePath ?? "" : name)
            .trimmingCharacters(in: .whitespacesAndNewlines)
            .replacingOccurrences(of: "\\", with: "/")
        guard !path.contains("://"), let leaf = path.split(separator: "/").last else { return "" }
        let label = leaf.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !["-", ".", ".."].contains(label),
              label.range(of: #"(?i)^(?:https?[-_](?:github|gitlab|www)[-_]|[a-z]:$)"#,
                          options: .regularExpression) == nil else { return "" }
        return label
    }

    private struct Swatch {
        let mark, label: Color

        init(_ light: (Double, Double, Double), _ dark: (Double, Double, Double)) {
            func adaptive(_ day: NSColor, _ night: NSColor) -> Color {
                Color(nsColor: NSColor(name: nil) { appearance in
                    appearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua ? night : day
                })
            }
            let day = NSColor(srgbRed: light.0, green: light.1, blue: light.2, alpha: 1)
            let night = NSColor(srgbRed: dark.0, green: dark.1, blue: dark.2, alpha: 1)
            mark = adaptive(day, night)
            // Give the small text more contrast on translucent, tinted cards.
            label = adaptive(day.blended(withFraction: 0.18, of: .black) ?? day,
                             night.blended(withFraction: 0.10, of: .white) ?? night)
        }
    }

    private static let palette = [
        Swatch((0.145, 0.455, 0.545), (0.450, 0.815, 0.900)),
        Swatch((0.510, 0.310, 0.620), (0.790, 0.630, 0.960)),
        Swatch((0.165, 0.490, 0.360), (0.450, 0.855, 0.675)),
        Swatch((0.690, 0.345, 0.165), (0.965, 0.640, 0.455)),
        Swatch((0.200, 0.390, 0.690), (0.550, 0.745, 0.985)),
        Swatch((0.610, 0.255, 0.415), (0.955, 0.585, 0.735)),
        Swatch((0.455, 0.435, 0.140), (0.880, 0.820, 0.460))
    ]

    static func slot(_ name: String) -> Int? {
        let key = name.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        guard !["", "-", "/", "session"].contains(key) else { return nil }
        // First eight hexadecimal digits in big-endian order, stable across launches.
        let digest = SHA256.hash(data: Data(key.utf8)).prefix(4)
        return digest.reduce(0) { ($0 << 8) | Int($1) } % palette.count
    }

    static func mark(_ name: String) -> Color { slot(name).map { palette[$0].mark } ?? .secondary }
    static func label(_ name: String) -> Color { slot(name).map { palette[$0].label } ?? .secondary }
}
