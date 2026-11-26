# Varavu (വരവ്)

A personal double-entry accounting app.

- `desktop/` — the ledger app for the PC: C# targeting .NET 8, Avalonia 12.1 with the Semi.Avalonia theme and Semi DataGrid (compiled bindings only, nullable on, warnings as errors), SQLite via Microsoft.Data.Sqlite, ClosedXML for Excel and QuestPDF for PDFs (from Phase 2). Runs on macOS for development, ships as a Windows `.exe`.
- `android/` — the capture app: Kotlin, Jetpack Compose, Room. Sideloaded APK, not on any store.
- `docs/` — the spec. Start with [docs/SPEC.md](docs/SPEC.md).
- `assets/logo/` — logo files.

Sync runs through Google Sign-In and the Google Drive `appDataFolder`. The phone only adds entries; the PC owns the ledger.

## Desktop app

Needs the .NET 10 SDK: https://dotnet.microsoft.com/download/dotnet/10.0 (macOS Arm64 installer on an Apple Silicon Mac). The code targets .NET 8, but Avalonia 12's build tools need the newer compiler; `desktop/global.json` pins the SDK.

```sh
cd desktop
dotnet test Varavu.sln                      # all tests
dotnet run --project src/Varavu.Desktop     # run the app (Mac or Windows)
dotnet run --project src/Varavu.Desktop -- --db /tmp/try.db   # use a throwaway ledger
```

Windows `.exe` (one self-contained file, no installer, works from a Mac too):

```sh
dotnet publish src/Varavu.Desktop -c Release -r win-x64 --self-contained \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

The `desktop` GitHub Actions workflow runs the tests and attaches `Varavu.exe` to each run.

Screenshots of every screen: `VARAVU_SCREENSHOTS=/tmp/shots dotnet test tests/Varavu.Desktop.Tests`.

| Project | What it holds |
|---|---|
| `src/Varavu.Core` | Money, fiscal years, dates, chart of accounts, vouchers, opening balances, ledger balances, SQLite schema. No UI. |
| `src/Varavu.ViewModels` | Screen logic (CommunityToolkit.Mvvm). No UI types, so it is unit-tested. |
| `src/Varavu.Desktop` | Avalonia windows and views. Placeholder layouts for Zero to redesign. |
| `tests/*` | xUnit tests for each, plus a headless render of every screen. |

The ledger file lives at `%LOCALAPPDATA%\Varavu\varavu.db` on Windows and `~/Library/Application Support/Varavu/varavu.db` on a Mac.

## Status

Phase 1 (accounting foundation) in progress: chart of accounts, opening balances, voucher entry with debit = credit check, numbering, edit / delete / duplicate, ledger balances. No login yet (see spec §9).
