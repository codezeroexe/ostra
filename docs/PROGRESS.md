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

Moved to a separate thread, "Build the Ostra phone app". Not tracked here. It depends on the snapshot, outbox and Inbox work in section 2.

## Decisions made along the way

### snapshot.json contract (agreed with the phone thread, build it in item 11 and copy into SPEC §6)

schema_version stays 1; everything below is additive to SPEC §6. The outbox stays exactly SPEC §3.

- `accounts[]`: active accounts only. `kind` is one of `cash`, `bank`, `income`, `expense`, `asset`, `liability`, `equity`. In the "Cash and bank" group (and sub-groups), a name containing "cash" is `cash`, otherwise `bank`. `uses` = posted voucher lines, for most-used-first.
- `balances[]`: cash and bank accounts; `balance_paise` unsigned with `side` `Dr`/`Cr`.
- `reminders[]`: every `Trackers.Due(today + 60)` item, overdue included, unpaid only. `id` = `<Kind>:<SourceId>:<due_date>`, `kind` = `Reminder`, `EMI`, `Payment`, `Receipt` or `Card`, `title`, `due_date`, `amount_paise` (may be null). Loans and recurring items list only their next occurrence.
- `month`: `{ "period": "2026-11", "income_paise", "expense_paise" }` (either may be negative).
- `budgets[]`: `{ "name", "period": "month"|"year", "budget_paise", "actual_paise", "state": "ok"|"near"|"over" }` covering today.
- `inbox_status[]`: `{ "uuid", "status": "pending"|"posted"|"rejected", "number"?, "reason"? }`.
- If Drive holds several `snapshot.json` files, the reader takes the newest `modifiedTime`.
- Desktop and phone OAuth clients must be in the same Google Cloud project, or `appDataFolder` is not shared.
