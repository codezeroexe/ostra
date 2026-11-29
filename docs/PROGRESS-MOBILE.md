# Ostra mobile progress

Mock-up: docs/mobile-mockup.html (approved 2026-11-28). iOS first, Android after it is confirmed.

- [x] Core logic package with tests: entry JSON, snapshot parsing, keypad, ₹ grouping, notification plan (`swift test` in ios/OstraMobile/OstraCore)
- [x] App shell, theme, Home
- [x] Insights, Add expense, onboarding
- [x] Offline outbox, pairing, Wi-Fi sync (checked against a stand-in server on the simulator), local notifications
- [x] Simulator screenshots in light and dark; waiting for Zero to confirm they match
- [x] Due and Settings screens, built without a mock-up on Zero's go-ahead (2026-11-29). Not compiled yet: no Xcode where they were written.
- [ ] Android port

Run: `cd ios/OstraMobile && xcodegen generate`, then build the OstraMobile scheme. Launch with `-demo` for the mock-up's sample figures.

Not verified: real iPhone, camera QR scan, Bonjour discovery against the real desktop app, notification delivery, background refresh timing.

## Native controls (2026-11-28)

Zero asked for iOS primitives: system TabView with an Add expense accessory, inset grouped Lists, ProgressView, Form with the system decimal keyboard and Pickers, Swift Charts (bars and donut). The mock-up (docs/mobile-mockup.html) still shows the old custom controls. Waiting for Zero to confirm the screens.

## Due and Settings (2026-11-29)

- **Due:** what the computer's snapshot lists for the next 60 days, grouped Overdue, This week (today and the next 6 days) and Later, nearest first. Each group header shows the money going out (money-in items are left out of it). Read only: bills are marked paid on the computer. Grouping lives in OstraCore (`DueList`, tested in `testDueGroups`).
- **Settings:** sync status, entries waiting to send, Sync now; bill reminder permission with a way to turn it on; phone name and Pair again (asks first); app version.
- `-demo` now has six due items so both screens can be checked against the screenshots.
