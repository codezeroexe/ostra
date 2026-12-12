# Changelog

## 1.0.1 (unreleased)

An update over 1.0.0: run the new installer over the old one. The books in `%LOCALAPPDATA%\Ostra` stay as they are; nothing in them changes format.

- Entries can be made in any earlier fiscal year. A warning names the year. Dates more than a year ahead are still refused.
- A start date part-way through a year only blocks earlier days in that same year.
- "Cancel entry" is now "Delete entry", and a reason is optional. A deleted entry keeps its number and can be shown again with Show deleted.
- Any category can be deleted, built-in ones too. Its accounts move up to the category above it, with all their entries; its sub-categories move up a level; budgets set on it are removed.
  - Deleting Cash and bank or Credit cards hands that role to the category that takes its accounts (Assets or Liabilities by default), so payments keep working.
  - Capital can be deleted once there is another capital category for the Capital account to move to.
- GL template on the Accounts page: a sheet of common household accounts to trim, then Add from file adds them all at once, with any new categories. Rows already in the books are skipped.
- An unused account with a budget can be deleted.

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
