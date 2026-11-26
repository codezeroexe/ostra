# Varavu (വരവ്)

A personal double-entry accounting app.

- `windows/` — the ledger app: C# .NET 8, WinUI 3 (x:Bind only, nullable on, warnings as errors), SQLite via Microsoft.Data.Sqlite, ClosedXML for Excel, QuestPDF for PDFs.
- `android/` — the capture app: Kotlin, Jetpack Compose, Room. Sideloaded APK, not on any store.
- `docs/` — the spec. Start with [docs/SPEC.md](docs/SPEC.md).
- `assets/logo/` — logo files.

Sync runs through Google Sign-In and the Google Drive `appDataFolder`. The phone only adds entries; the PC owns the ledger.

## Build limitation

WinUI 3 apps build only on Windows (Visual Studio 2022 with the Windows App SDK workload). The Windows app can be edited on a Mac but not compiled or run there. The Android app builds on either.

## Status

Spec under review. No app code yet.
