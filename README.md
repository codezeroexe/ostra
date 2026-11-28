# Ostra

A personal double-entry accounting app.

- `desktop/` — the ledger app for the PC: C# targeting .NET 8, Avalonia 12.1 with the Semi.Avalonia theme and Semi DataGrid (compiled bindings only, nullable on, warnings as errors), SQLite via Microsoft.Data.Sqlite, ClosedXML for Excel and QuestPDF for PDFs (from Phase 2). Runs on macOS for development, ships as a Windows `.exe`.
- `android/` — the capture app: Kotlin, Jetpack Compose, Room. Sideloaded APK, not on any store.
- `docs/` — the spec. Start with [docs/SPEC.md](docs/SPEC.md).
- `assets/logo/` — logo files.

Sync runs over the home Wi-Fi between a paired phone and the open desktop app, with no cloud account (docs/SPEC.md §4). The phone only adds entries; the PC owns the ledger.

## Desktop app

Needs the .NET 10 SDK: https://dotnet.microsoft.com/download/dotnet/10.0 (macOS Arm64 installer on an Apple Silicon Mac). The code targets .NET 8, but Avalonia 12's build tools need the newer compiler; `desktop/global.json` pins the SDK.

```sh
cd desktop
dotnet test Ostra.sln                       # all tests
dotnet run --project src/Ostra.Desktop      # run the app (Mac or Windows)
dotnet run --project src/Ostra.Desktop -- --db /tmp/try.db   # use a throwaway ledger
```

Mac app (`Ostra.app`, self-contained, no .NET needed to run it). On the Mac, with the .NET 10 SDK installed:

```sh
cd desktop
./build-mac.sh                 # builds publish/mac/Ostra.app for this Mac
open publish/mac/Ostra.app     # or drag it into Applications
```

`./build-mac.sh osx-x64` builds for an Intel Mac. `./build-mac.sh universal` builds one app for both (about twice the size). The app is signed ad hoc, not notarised: the first time, right-click it, choose Open, then Open again. The icon comes from `assets/icon/Ostra.icon` if you have made it (see `assets/icon/ICON-COMPOSER.md`), otherwise from `assets/logo/ostra-1024.png`.

Windows `.exe` (one self-contained file, no installer, works from a Mac too):

```sh
dotnet publish src/Ostra.Desktop -c Release -r win-x64 --self-contained \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

The `desktop` GitHub Actions workflow runs the tests and attaches `Ostra.exe` to each run.

Screenshots of every screen: `OSTRA_SCREENSHOTS=/tmp/shots dotnet test tests/Ostra.Desktop.Tests`.

| Project | What it holds |
|---|---|
| `src/Ostra.Core` | Money, fiscal years, dates, chart of accounts, vouchers, opening balances, ledger balances, SQLite schema. No UI. |
| `src/Ostra.ViewModels` | Screen logic (CommunityToolkit.Mvvm). No UI types, so it is unit-tested. |
| `src/Ostra.Desktop` | Avalonia windows and views. |
| `tests/*` | xUnit tests for each, plus a headless render of every screen. |

The ledger file lives at `%LOCALAPPDATA%\Ostra\ostra.db` on Windows and `~/Library/Application Support/Ostra/ostra.db` on a Mac. Books kept under the app's earlier name (`Varavu/varavu.db`) are moved there the first time the app starts.

## Status

Phase 1 (accounting foundation): chart of accounts, opening balances, voucher entry with debit = credit check, numbering, edit / delete / duplicate, ledger balances, year-end close, backup and restore. Entries can also be imported from an Excel sheet (Entries, Import from Excel).

Phase 2: reports (trial balance, ledger extract, ledger enquiry across accounts and years, income and expenditure with last year's figures, assets and liabilities), each exportable to PDF and Excel; bills and reminders (reminders, loan EMIs, recurring payments and receipts, credit-card statements), each of which can be marked paid or turned into a voucher; monthly and yearly budgets with over and near-limit warnings; a Needs attention panel on the dashboard.

Phone sync: set a sync password under Phone inbox, Connect a phone, then scan the QR code with the phone app while both are on the same home Wi-Fi. Entries wait in the Phone inbox until you post or reject them. The computer receives only while Ostra is open, also when the PIN lock is on. The first time, Windows asks whether to let Ostra through the firewall: allow it on private networks. Restoring an older backup can drop phones paired since then, so pair them again.

Not built yet: the phone apps (see spec).

The PIN lock is optional. It locks the screen only: the books file and its backups are not encrypted, a restore brings back that backup's PIN, and a forgotten PIN cannot be reset in the app.
