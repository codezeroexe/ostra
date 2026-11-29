# Ostra mobile progress

Mock-up: docs/mobile-mockup.html (approved 2026-11-28). iOS first, Android after it is confirmed.

- [x] Core logic package with tests: entry JSON, snapshot parsing, keypad, ₹ grouping, notification plan (`swift test` in ios/OstraMobile/OstraCore)
- [x] App shell, theme, Home
- [x] Insights, Add expense, onboarding
- [x] Offline outbox, pairing, Wi-Fi sync (checked against a stand-in server on the simulator), local notifications
- [x] Simulator screenshots in light and dark; waiting for Zero to confirm they match
- [ ] Due and Settings screens (need a mock-up first)
- [ ] Android port: started in android/ (2026-11-29), all six screens including Due and Settings. Shared logic tested; app not yet compiled or run on a phone. See android/README.md.

Run: `cd ios/OstraMobile && xcodegen generate`, then build the OstraMobile scheme. Launch with `-demo` for the mock-up's sample figures.

Not verified: real iPhone, camera QR scan, Bonjour discovery against the real desktop app, notification delivery, background refresh timing.

## Native controls (2026-11-28)

Zero asked for iOS primitives: system TabView with an Add expense accessory, inset grouped Lists, ProgressView, Form with the system decimal keyboard and Pickers, Swift Charts (bars and donut). The mock-up (docs/mobile-mockup.html) still shows the old custom controls. Waiting for Zero to confirm the screens.
