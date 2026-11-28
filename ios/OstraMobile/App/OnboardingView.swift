import SwiftUI
import UserNotifications
import VisionKit

struct OnboardingView: View {
    @Environment(Store.self) private var store
    @State private var step = UserDefaults.standard.integer(forKey: "step")
    @State private var code: PairingCode?
    @State private var password = ""
    @State private var problem: String?
    @State private var busy = false
    @State private var scanning = false
    @State private var pasted = ""

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Brand()
            HStack(spacing: 12) {
                Button("Back") { go(step - 1) }
                    .font(.caption).foregroundStyle(Theme.muted)
                    .frame(minHeight: 44)
                    .opacity(step > 0 ? 1 : 0)
                    .disabled(step == 0)
                Track(fraction: Double(step + 1) / 4, color: Theme.tint, height: 5)
                    .id(step)
                Text("\(step + 1) of 4").caption()
            }
            ScrollView {
                VStack(alignment: .leading, spacing: 12) { content }
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
            .scrollBounceBehavior(.basedOnSize)
            .id(step)
            .transition(.opacity)
            if let problem { Text(problem).font(.callout).foregroundStyle(Theme.neg) }
            Button(action: next) {
                if busy { ProgressView().tint(.white) } else { Text(["Get started", "Scan code", "Pair", "Allow reminders"][step]) }
            }
            .buttonStyle(PrimaryStyle())
            .disabled(busy || (step == 2 && password.isEmpty))
            if step > 0 {
                Button(step == 3 ? "Not now" : "Skip for now") { step == 3 ? store.finishOnboarding() : go(3) }
                    .font(.callout).foregroundStyle(Theme.muted)
                    .frame(maxWidth: .infinity, minHeight: 44)
            }
        }
        .padding(18)
        .background(Theme.page.ignoresSafeArea())
        .sheet(isPresented: $scanning) {
            Scanner { text in
                scanning = false
                read(text)
            }
            .ignoresSafeArea()
        }
    }

    @ViewBuilder
    private var content: some View {
        switch step {
        case 0:
            LogoMark(size: 164).frame(maxWidth: .infinity).padding(.top, 30).padding(.bottom, 10).rise(0)
            Text("Your household books, on your phone")
                .font(.system(size: 24, weight: .semibold)).multilineTextAlignment(.center)
                .frame(maxWidth: .infinity).rise(1)
            Text("Add spends in seconds and see where the money goes.")
                .font(.system(size: 15)).foregroundStyle(Theme.muted).multilineTextAlignment(.center)
                .frame(maxWidth: .infinity).rise(2)
            VStack(spacing: 0) {
                Text("No account, no cloud").frame(maxWidth: .infinity, minHeight: 52, alignment: .leading)
                Divider().overlay(Theme.line)
                Text("Syncs only on your home Wi-Fi").frame(maxWidth: .infinity, minHeight: 52, alignment: .leading)
            }
            .padding(.horizontal, 14)
            .background(Theme.card, in: RoundedRectangle(cornerRadius: 14))
            .overlay(RoundedRectangle(cornerRadius: 14).strokeBorder(Theme.line))
            .rise(3)
        case 1:
            title("Scan the code on your computer", "In Ostra on the computer, open Settings, then Pair a phone.")
            ScanFrame().frame(maxWidth: .infinity).padding(.vertical, 30).rise(2)
            if !DataScannerViewController.isSupported {
                TextField("Paste the code (no camera here)", text: $pasted).card(padding: 12)
            }
        case 2:
            title("Enter your Ostra password", "The one set on the computer. Asked once.")
            SecureField("Password", text: $password).font(.num(15)).card().rise(2)
        default:
            title("Never miss a due date", "3 days before, and at 9:00 on the day.")
            sample("Home loan EMI in 3 days", "₹23,456.00, 5 Dec").rise(3)
            sample("Credit card due today", "₹8,140.00, 9:00 AM").rise(6)
        }
    }

    @ViewBuilder
    private func title(_ head: String, _ sub: String) -> some View {
        Text(head).font(.system(size: 24, weight: .semibold)).rise(0)
        Text(sub).font(.system(size: 15)).foregroundStyle(Theme.muted).rise(1)
    }

    private func sample(_ head: String, _ sub: String) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(head)
            Text(sub).font(.num(12)).foregroundStyle(Theme.muted)
        }
        .card()
    }

    private func go(_ to: Int) {
        problem = nil
        withAnimation(Motion.spring) { step = max(0, min(3, to)) }
    }

    private func read(_ text: String) {
        if let parsed = PairingCode(text) {
            code = parsed
            go(2)
        } else {
            problem = "That is not an Ostra pairing code."
        }
    }

    private func next() {
        problem = nil
        switch step {
        case 0:
            go(1)
        case 1:
            if DataScannerViewController.isSupported { scanning = true } else { read(pasted) }
        case 2:
            guard let code else { return go(1) }
            busy = true
            Task {
                defer { busy = false }
                do {
                    try await store.pair(code, password: password)
                    go(3)
                } catch {
                    problem = (error as? SyncError)?.message ?? error.localizedDescription
                }
            }
        default:
            Task {
                _ = try? await UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound, .badge])
                store.finishOnboarding()
                await store.sync()
            }
        }
    }
}

private struct ScanFrame: View {
    @State private var down = false
    @Environment(\.accessibilityReduceMotion) private var reduce

    var body: some View {
        RoundedRectangle(cornerRadius: 24)
            .strokeBorder(Theme.tint, lineWidth: 2)
            .frame(width: 210, height: 210)
            .overlay(alignment: .top) {
                Rectangle().fill(Theme.tint).frame(height: 2).padding(.horizontal, 14).offset(y: down ? 188 : 18)
            }
            .onAppear {
                guard !reduce else { return }
                withAnimation(.easeInOut(duration: 2).repeatForever(autoreverses: true)) { down = true }
            }
            .accessibilityHidden(true)
    }
}

/// The system QR scanner.
private struct Scanner: UIViewControllerRepresentable {
    var found: (String) -> Void

    func makeUIViewController(context: Context) -> DataScannerViewController {
        let scanner = DataScannerViewController(recognizedDataTypes: [.barcode(symbologies: [.qr])],
                                                isHighlightingEnabled: true)
        scanner.delegate = context.coordinator
        try? scanner.startScanning()
        return scanner
    }

    func updateUIViewController(_ scanner: DataScannerViewController, context: Context) {}

    func makeCoordinator() -> Coordinator { Coordinator(found: found) }

    final class Coordinator: NSObject, DataScannerViewControllerDelegate {
        var found: (String) -> Void
        var done = false
        init(found: @escaping (String) -> Void) { self.found = found }

        func dataScanner(_ scanner: DataScannerViewController, didAdd items: [RecognizedItem], allItems: [RecognizedItem]) {
            guard !done, case let .barcode(code) = items.first, let text = code.payloadStringValue else { return }
            done = true
            scanner.stopScanning()
            found(text)
        }
    }
}
