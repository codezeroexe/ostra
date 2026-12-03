<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/media/header-dark.svg">
  <img src="docs/media/header-light.svg" alt="Ostra" width="100%">
</picture>

Personal double-entry accounting for Windows. The books are kept on your computer.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/media/features-dark.svg">
  <img src="docs/media/features-light.svg" alt="Double-entry books, reports to Excel and PDF, bills and reminders, budgets, backups, phone inbox" width="100%">
</picture>

<picture>
  <source media="(prefers-reduced-motion: reduce)" srcset="docs/media/tour.png">
  <img src="docs/media/tour.webp" alt="Tour of Ostra's screens in the light theme, then the dark theme" width="100%">
</picture>

[Install](#install) · [Features](#features) · [Data and backups](#data-and-backups) · [Phone sync](#phone-sync) · [Build from source](#build-from-source) · [Docs](#docs)

## Install

1. Download `Ostra-Setup-1.0.0.exe` from [Releases](../../releases).
2. Run it. It installs for your Windows account only and needs no administrator password.
3. The installer is not signed, so Windows SmartScreen may warn. If you trust where the file came from, choose **More info**, then **Run anyway**.

To check the download, compare this with the `.sha256` file on the release:

```powershell
Get-FileHash .\Ostra-Setup-1.0.0.exe -Algorithm SHA256
```

To remove Ostra, use **Settings > Apps** in Windows. Your books, backups and logs are kept.

## Features

The screenshots use sample data.

### Dashboard

Cash and bank balances, income, expenses and surplus for the year, and what needs attention.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/media/dashboard-dark.webp">
  <img src="docs/media/dashboard-light.webp" alt="Ostra Dashboard screen" width="100%">
</picture>

### Entries

Search and filter entries, then edit, duplicate or cancel one. A cancelled entry is kept. Entries can also be imported from an Excel sheet.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/media/entries-dark.webp">
  <img src="docs/media/entries-light.webp" alt="Ostra Entries screen" width="100%">
</picture>

### New entry

Money out, money in, transfer or adjustment. F2 shows the debit and credit grid.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/media/new-entry-dark.webp">
  <img src="docs/media/new-entry-light.webp" alt="Ostra New entry screen" width="100%">
</picture>

### Accounts

The places money is kept, owed, earned or spent.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/media/accounts-dark.webp">
  <img src="docs/media/accounts-light.webp" alt="Ostra Accounts screen" width="100%">
</picture>

### Categories

Groups of accounts.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/media/categories-dark.webp">
  <img src="docs/media/categories-light.webp" alt="Ostra Categories screen" width="100%">
</picture>

### Starting balances

What each account held on the day the books start.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/media/starting-balances-dark.webp">
  <img src="docs/media/starting-balances-light.webp" alt="Ostra Starting balances screen" width="100%">
</picture>

### Reports

Trial balance, ledger, income and expenditure, assets and liabilities, and ledger enquiry, each exportable to Excel and PDF. The trial balance is shown.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/media/trial-balance-dark.webp">
  <img src="docs/media/trial-balance-light.webp" alt="Ostra Reports screen" width="100%">
</picture>

### Budgets

A limit for a category or account, for a year or a month. Bills, reminders, loans, recurring payments and credit cards have their own page.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/media/budgets-dark.webp">
  <img src="docs/media/budgets-light.webp" alt="Ostra Budgets screen" width="100%">
</picture>

### Backup and restore

Back up to one file, or go back to an older copy.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/media/backup-dark.webp">
  <img src="docs/media/backup-light.webp" alt="Ostra Backup and restore screen" width="100%">
</picture>

### Close the year

Moves income and expense into Capital, carries balances forward and locks the year. A closed year can be reopened with a reason.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/media/close-year-dark.webp">
  <img src="docs/media/close-year-light.webp" alt="Ostra Close the year screen" width="100%">
</picture>

### PIN lock

An optional 4 to 8 digit PIN. It locks the screen only; the books file is not encrypted.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/media/pin-lock-dark.webp">
  <img src="docs/media/pin-lock-light.webp" alt="Ostra PIN lock screen" width="100%">
</picture>

## Data and backups

| What | Where on Windows |
| --- | --- |
| Books | `%LOCALAPPDATA%\Ostra\ostra.db` |
| Automatic backups, one a day, newest 14 | `%LOCALAPPDATA%\Ostra\backups` |
| Error logs, newest 10 days | `%LOCALAPPDATA%\Ostra\logs` |
| Copy made before an upgrade changes the books | `%LOCALAPPDATA%\Ostra\ostra-before-upgrade-*.db` |
| Copy made before a restore | `%LOCALAPPDATA%\Ostra\ostra-before-restore-*.db` |

Automatic backups are on the same drive as the books. Keep a copy elsewhere with **Backup and restore > Back up now**. Books and backups are not encrypted.

## Phone sync

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/media/phone-sync-dark.webp">
  <img src="docs/media/phone-sync-light.webp" alt="Ostra Connect a phone screen with a pairing code" width="100%">
</picture>

Entries sent from a paired phone wait in **Phone inbox** until you post or reject them. The computer and phone must be on the same Wi-Fi, and Ostra must be running to receive.

1. **Phone inbox > Connect a phone**.
2. Set a sync password of at least 6 characters.
3. Scan the code with the phone app. A code works once and expires in 5 minutes.

Windows Firewall may ask whether to allow Ostra on the network: allow it on **Private networks**. Ostra uses TCP port 47615, or another free port if that one is taken.

The phone app is not part of this repository's main branch or of release 1.0.0.

## Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0); `desktop/global.json` pins it. The app also runs on macOS for development.

```sh
cd desktop
dotnet test Ostra.sln
dotnet run --project src/Ostra.Desktop
dotnet run --project src/Ostra.Desktop -- --db /tmp/try.db   # throwaway books
```

Building the Windows installer is described in [RELEASING.md](RELEASING.md). `desktop/build-mac.sh` builds a Mac app, signed ad hoc and not notarised.

| Project | What it holds |
| --- | --- |
| `desktop/src/Ostra.Core` | Money, accounts, vouchers, reports, SQLite storage. No UI. |
| `desktop/src/Ostra.ViewModels` | Screen logic, unit tested. |
| `desktop/src/Ostra.Desktop` | Avalonia windows and views. |
| `desktop/tests` | xUnit tests and a headless render of the screens. |

Screenshots of every screen: `OSTRA_SCREENSHOTS=/tmp/shots dotnet test tests/Ostra.Desktop.Tests`.

## Docs

- [User guide](docs/USER-GUIDE.md)
- [Releasing](RELEASING.md)
- [Changelog](CHANGELOG.md)
- [Specification](docs/SPEC.md)
- [UI guidelines](docs/UI-GUIDELINES.md)
