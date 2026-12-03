# Ostra: progress

A new session reads this file and carries on from the first unticked item.
Branch: `claude/project-thread-l9w6fh`, made from `claude/project-thread-invx41` (PR 5).

## State on 28 Nov 2026

- Codex work: none found on the Mac (clean checkout, no stash, no unpushed commits, no other clone). Nothing carried over or discarded.
- `docs/requirements.docx` does not exist, so `docs/SPEC.md` is the reference.
- Plan approved; .NET 10 SDK installed in `~/.dotnet` (set `DOTNET_ROOT` and `PATH`). PR 5 had 2 failing backup tests on a Mac, fixed.

## 1. Gaps
- [x] Trial balance "Show closing entries" toggle; all five reports exported to PDF and Excel and checked
- [x] Edit credit-card statements
- [x] Reminders open a voucher draft
- [x] Undo a paid loan instalment from the screen
- [x] "Copy last year's budgets"
- [x] Remove stale year-end comment in `DashboardViewModel.Refresh`
- [x] Universal Mac build; `Watermark` to `PlaceholderText`; app launched on this Mac (arm64; the Intel half is untested)

## 2. Desktop features
- [x] Excel import (template, preview, one-transaction post, re-import skips rows; drag and drop and the file pickers are untested by hand)
- [x] PIN lock: one user, optional PIN, no roles (owner, 28 Nov: single-user app; replaces "Login and roles") (screenshots sent, waiting for the owner)
- [x] Audit trail screen (filters, before and after, Excel and PDF export; screenshots sent, waiting for the owner)
- [x] Home Wi-Fi phone sync (docs/SPEC.md §4 to §6): server, pairing, mDNS, Inbox page, snapshot. Replaces Google Drive (owner, 28 Nov); backups stay local (screens waiting for the owner; untested: Windows, a real phone, the QR scan, mDNS on a real network)

- [x] Restyle Starting balances, Close the year, Backup and restore and the New entry dialog to match the accepted screens: plain words, no Dr/Cr outside the full entry grid; light and dark screenshots to the owner (owner, 28 Nov; do after Excel import) (done, waiting for the owner to confirm the screenshots)

- Snapshot carries `history[]` and `expense_by_account[]` for the phone Insights screen (mock-up approved by the owner).
- [x] Settings page behind a gear icon, light and dark toggle (dark by default), and hints that point at the controls (owner, 28 Nov; hints replace a setup wizard) (screenshots sent, waiting for the owner; untested: Windows)

## 3. App icon
- [x] Vector layers, PNGs, generator script, `ICON-COMPOSER.md`
- [x] `build-mac.sh`: `.icon` via `actool`, else `.icns` (Xcode 27.2 `actool` accepts `.icon`; tested with a throwaway one, `Ostra.icon` itself is still to be made by hand)
- [x] Windows icon (`Assets/ostra.ico`, window and .exe); Windows is the real target. Not yet seen on a Windows PC

## 4. Phone apps

Moved to a separate thread, "Build the Ostra phone app". Not tracked here. It depends on the snapshot, outbox and Inbox work in section 2.

## 5. Windows release (3 Dec 2026, branch `claude/project-thread-vc24c3`, not pushed)

- [x] Audit of 33ca7e7: build 0 warnings; tests 184 + 79 + 15 passed; no vulnerable packages
- [x] Screen review: side panels no longer clip (Categories, Budgets); audit trail list is wider with a tooltip; confirm wording
- [ ] Dr/Cr still shows in Reports (trial balance); owner to decide
- [x] Crash log, version 1.0.0 (shown in Settings), automatic backup (newest 14), logs (newest 10 days)
- [x] Sync errors logged; certificate restricted to the Windows user (untested on Windows)
- [x] PIN wait after 3 wrong tries (resets on restart); idle lock, off by default
- [x] Muted text meets WCAG AA (test); dark copies of screenshots; v1 backup restore test; icon buttons already had names
- [x] `Ostra-Setup-1.0.0.exe` built on the Mac, never run on Windows; `RELEASING.md`, `CHANGELOG.md`
- [x] `docs/USER-GUIDE.md` (updated)

## Decisions made along the way

- Excel import: Type is part of the grouping key as well as date, narration and reference. Imported rows are remembered by hash (table `import_rows`), so fixing a bad row and importing the sheet again posts only that row. A voided imported entry is not posted again by re-importing.
- Sync API and snapshot format are in docs/SPEC.md §4 to §6, shared with the phone thread. Change it only after telling that thread.
- A reminder's draft is a payment with the amount filled in and the category left blank.
- "Copy last year's budgets" never replaces a budget already set in the target year.
- Universal build: `lipo` alone cannot merge .NET's per-processor libraries, so both builds sit in `Resources/` behind a `lipo`-merged launcher.
- PIN lock is a screen lock, not encryption: anyone with `ostra.db` or a backup can open it with another SQLite tool. The PIN travels with backups, so restoring brings back that backup's PIN (or none). There is no reset for a forgotten PIN. No idle auto-lock and no attempt limit.
- Audit trail: no user column (single user). Rows that recorded only the new values are compared with the previous row for the same item. Mark done and delete of a reminder record no field values. The detail panel is 300px (mock-up 380) so the list still fits beside the settings list at the smallest window, 1090×600.
- Phone sync: two new NuGet/framework dependencies (QRCoder for the QR code, ASP.NET Core for the HTTPS server). The sync password is at least 6 characters. Opening Connect a phone makes a new code. The PIN lock does not stop receiving. mDNS is a small built-in responder, so no extra package.
- Settings and hints: the sidebar keeps daily pages only. The theme and "hints seen" are stored in the settings table without audit rows (display preferences, not books). Hints start on first launch, after the PIN unlock if there is one. The smallest window grew from 960 to 1090 wide so setup screens fit beside the settings list.
