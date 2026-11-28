# Ostra: progress

A new session reads this file and carries on from the first unticked item.
Branch: `claude/project-thread-l9w6fh`, made from `claude/project-thread-invx41` (PR 5).

## State on 28 Nov 2026

- Codex work: none found on the Mac (clean checkout, no stash, no unpushed commits, no other clone). Nothing carried over or discarded.
- `docs/requirements.docx` does not exist, so `docs/SPEC.md` is the reference.
- Waiting for: owner's OK on the plan, and OK to install the .NET SDK (none on this Mac, so no tests have run here).

## 1. Gaps
- [ ] Trial balance "Show closing entries" toggle; export and open every report
- [ ] Edit credit-card statements
- [ ] Reminders open a voucher draft
- [ ] Undo a paid loan instalment from the screen
- [ ] "Copy last year's budgets"
- [ ] Remove stale year-end comment in `DashboardViewModel.Refresh`
- [ ] Universal Mac build (`lipo`); `Watermark` to `PlaceholderText`; run the app on this Mac

## 2. Desktop features
- [ ] Excel import
- [ ] Login and roles
- [ ] Audit trail screen
- [ ] Google Drive backup and phone sync

## 3. App icon
- [ ] Vector layers, PNGs, generator script, `ICON-COMPOSER.md`
- [ ] `build-mac.sh`: `.icon` via `actool`, else `.icns`

## 4. Phone apps
- [ ] iOS: quick add and offline outbox
- [ ] iOS: dashboard from `snapshot.json`
- [ ] iOS: notifications and background refresh, with tests
- [ ] Android port

## Decisions made along the way
