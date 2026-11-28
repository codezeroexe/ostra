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
- [ ] Excel import
- [ ] PIN lock: one user, optional PIN, no roles (owner, 28 Nov: single-user app; replaces "Login and roles")
- [ ] Audit trail screen
- [ ] Home Wi-Fi phone sync (docs/SPEC.md §4 to §6): server, pairing, Inbox page, snapshot. Replaces Google Drive (owner, 28 Nov); backups stay local

- Pending (phone Insights screen, not final until the owner OKs its mock-up): snapshot may add `history[]` (6 months incl. current: `period, income_paise, expense_paise`) and `expense_by_account[]` (current and previous month: `period, code, name, amount_paise`). Same rules as `month`; leave closing vouchers out.

## 3. App icon
- [ ] Vector layers, PNGs, generator script, `ICON-COMPOSER.md`
- [ ] `build-mac.sh`: `.icon` via `actool`, else `.icns`

## 4. Phone apps

Moved to a separate thread, "Build the Ostra phone app". Not tracked here. It depends on the snapshot, outbox and Inbox work in section 2.

## Decisions made along the way

- Sync API and snapshot format are in docs/SPEC.md §4 to §6, shared with the phone thread. Change it only after telling that thread.
- A reminder's draft is a payment with the amount filled in and the category left blank.
- "Copy last year's budgets" never replaces a budget already set in the target year.
- Universal build: `lipo` alone cannot merge .NET's per-processor libraries, so both builds sit in `Resources/` behind a `lipo`-merged launcher.
