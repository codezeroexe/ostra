# Changelog

## 1.0.0 (2026-12-03, pre-release)

- Windows installer, per user. Uninstalling keeps the books.
- .NET 10.
- The books are copied before an upgrade changes them. The copy made before a restore keeps writes still in the journal.
- 22pt page titles, money in the interface font, neutral summary cards, keyboard focus ring.
- Automatic dated backup on start and exit; the newest 14 are kept.
- Errors are logged in `%LOCALAPPDATA%\Ostra\logs`; the newest 10 days are kept. Phone sync errors are logged too.
- PIN: a wait after three wrong tries; optional lock when not used.
- Version shown in Settings.
- Phone sync certificate readable only by your Windows account.
- Darker muted text in the light theme.
- Side panels in Categories and Budgets no longer cut off.
