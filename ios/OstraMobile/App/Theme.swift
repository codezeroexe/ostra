import SwiftUI
import UIKit
import OstraCore

extension Color {
    init(light: UInt32, dark: UInt32) {
        self.init(uiColor: UIColor { traits in
            let v = traits.userInterfaceStyle == .dark ? dark : light
            return UIColor(red: CGFloat((v >> 16) & 0xFF) / 255, green: CGFloat((v >> 8) & 0xFF) / 255,
                           blue: CGFloat(v & 0xFF) / 255, alpha: 1)
        })
    }
}

/// The desktop app's colours, as in the mock-up.
enum Theme {
    static let page = Color(light: 0xEFEFF1, dark: 0x0B0B0D)
    static let card = Color(light: 0xFFFFFF, dark: 0x131315)
    static let tile = Color(light: 0xF1F1F3, dark: 0x202023)
    static let line = Color(light: 0xE6E6E9, dark: 0x2A2A2D)
    static let fg = Color(light: 0x131315, dark: 0xF2F2F4)
    static let muted = Color(light: 0x68686A, dark: 0x8C8C92)
    static let tint = Color(light: 0x2A47E0, dark: 0x4663F0)
    static let soft = Color(light: 0xE4E9FF, dark: 0x1A2347)
    static let pos = Color(light: 0x00703F, dark: 0x3FB97F)
    static let neg = Color(light: 0xB8140A, dark: 0xF0605D)
    static let warn = Color(light: 0xA14A00, dark: 0xF0A25E)
    static let c1 = Color(light: 0x5B7CFA, dark: 0x7B93FF)
    static let c2 = Color(light: 0x8B5CF6, dark: 0xA78BFA)
    static let c3 = Color(light: 0xF59E0B, dark: 0xFBBF24)
    static let c4 = Color(light: 0x0EA5E9, dark: 0x38BDF8)
    static let c7 = Color(light: 0x94A3B8, dark: 0x6B7280)
}

enum Motion {
    static let spring = Animation.spring(response: 0.42, dampingFraction: 0.78)
    static let bouncy = Animation.spring(response: 0.5, dampingFraction: 0.74)
}

extension Font {
    /// Geist Mono, for numbers and codes only.
    static func num(_ size: CGFloat, _ semibold: Bool = false, rel: Font.TextStyle = .body) -> Font {
        .custom(semibold ? "GeistMono-SemiBold" : "GeistMono-Medium", size: size, relativeTo: rel)
    }
}

/// The desktop app's mark, without the tile behind it.
struct LogoMark: View {
    var size: CGFloat

    var body: some View {
        Canvas { context, canvas in
            // Same coordinates as the SVG: viewBox 7 7 50 52.
            context.scaleBy(x: canvas.width / 50, y: canvas.height / 52)
            context.translateBy(x: -7, y: -7)
            var path = Path()
            path.addArc(center: CGPoint(x: 32, y: 31.155), radius: 19,
                        startAngle: .degrees(137.47), endAngle: .degrees(42.53), clockwise: false)
            path.move(to: CGPoint(x: 20, y: 54))
            path.addLine(to: CGPoint(x: 44, y: 54))
            context.stroke(path, with: .color(Theme.tint), style: StrokeStyle(lineWidth: 6, lineCap: .round))
        }
        .frame(width: size * 50 / 52, height: size)
        .accessibilityLabel("Ostra")
    }
}

struct Brand: View {
    var body: some View {
        HStack(spacing: 10) {
            LogoMark(size: 42)
            Text("Ostra").font(.system(size: 30, weight: .semibold)).tracking(-0.5)
        }
    }
}

extension View {
    /// Hairline card.
    func card(padding: CGFloat = 14) -> some View {
        self.padding(padding)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(Theme.card, in: RoundedRectangle(cornerRadius: 14))
            .overlay(RoundedRectangle(cornerRadius: 14).strokeBorder(Theme.line))
    }

    func caption() -> some View { font(.caption).foregroundStyle(Theme.muted) }

    /// Cards rise into place one after another.
    func rise(_ index: Int) -> some View { modifier(Rise(index: index)) }
}

private struct Rise: ViewModifier {
    let index: Int
    @State private var shown = false
    @Environment(\.accessibilityReduceMotion) private var reduce

    func body(content: Content) -> some View {
        content
            .opacity(shown ? 1 : 0)
            .offset(y: shown || reduce ? 0 : 16)
            .onAppear { withAnimation(Motion.spring.delay(Double(index) * 0.06)) { shown = true } }
    }
}

/// A bar that grows from zero when it appears.
struct Track: View {
    var fraction: Double
    var color: Color
    var height: CGFloat = 8
    @State private var shown = false

    var body: some View {
        GeometryReader { geo in
            Capsule().fill(color).frame(width: shown ? geo.size.width * fraction : 0)
        }
        .frame(height: height)
        .background(Theme.tile, in: Capsule())
        .onAppear { withAnimation(Motion.bouncy.delay(0.1)) { shown = true } }
        .accessibilityElement()
        .accessibilityValue("\(Int(fraction * 100)) percent")
    }
}

struct PressStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .scaleEffect(configuration.isPressed ? 0.94 : 1)
            .animation(Motion.bouncy, value: configuration.isPressed)
    }
}

struct PrimaryStyle: ButtonStyle {
    @Environment(\.isEnabled) private var enabled

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.system(size: 16, weight: .semibold))
            .foregroundStyle(.white)
            .frame(maxWidth: .infinity, minHeight: 54)
            .background(Theme.tint.opacity(enabled ? 1 : 0.4), in: Capsule())
            .scaleEffect(configuration.isPressed ? 0.96 : 1)
            .animation(Motion.bouncy, value: configuration.isPressed)
    }
}

func shortDate(_ day: String) -> String {
    Day.date(day)?.formatted(.dateTime.day().month(.abbreviated)) ?? day
}
