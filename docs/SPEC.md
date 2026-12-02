# Ostra spec (draft for review)

Status: draft. Each section lists the options, then the recommendation. Mark anything you want changed. Phase 1 code follows the recommendations; deviations are listed in §10.

## 0. Shape of the system

- **PC (Windows)** is the ledger. The desktop app is built with Avalonia, so it also runs on macOS for development and design review; it ships to the PC as a single `Ostra.exe`. It owns the database, posts vouchers, assigns voucher numbers, runs reports and year-end.
- **Phone (Android)** only captures. It never edits or deletes the ledger. It writes new entries to Drive and reads a snapshot the PC leaves for it.
- **Google Drive `appDataFolder`** is the mailbox between them. It is a hidden, app-private folder in the user's own Drive. No server of ours.

```
Phone ──writes──> appDataFolder/outbox/<uuid>.json ──PC imports──> sync_inbox ──review──> vouchers
Phone <──reads─── appDataFolder/snapshot.json      <──PC writes───  balances, reminders, accounts
```

---

## 1. Money and IDs

| Option | Notes |
|---|---|
| **A. INTEGER paise (recommended)** | ₹125.50 is stored as `12550`. Exact, no rounding errors, SQLite-native. Format only on screen. |
| B. TEXT decimal ("125.50") | Exact but every sum needs parsing. Easy to get wrong. |
| C. REAL (float) | Rounding errors. Never use for money. |

Primary keys: `INTEGER PRIMARY KEY` inside the PC database. Anything that travels between devices (vouchers, phone entries) also carries a `uuid TEXT UNIQUE` (UUID v4) so it can be matched across devices.

Dates: `TEXT` in ISO format (`2026-11-25`, timestamps `2026-11-25T16:38:26Z`, always UTC for timestamps). Sorts correctly as text.

---

## 2. Database tables (PC SQLite)

### Options

| Option | Notes |
|---|---|
| **A. Classic voucher + voucher_lines (recommended)** | Every transaction is one voucher with 2+ lines. Each line debits or credits one account. This is how Tally and every Indian accounting book works, so reports and your dad's mental model match. |
| B. Single "transactions" table with from/to account | Simpler, but cannot represent a split (one payment covering three expenses) without hacks. |
| C. Event-sourced log | Powerful, overkill for one household. |

### Recommended tables

Money columns are INTEGER paise. `created_at` / `updated_at` exist on every table and are left out below for space.

**Chart of accounts**

| Table | Fields |
|---|---|
| `account_groups` | id, name, parent_id (nullable, for nesting), nature (`asset` / `liability` / `income` / `expense` / `equity`), sort_order |
| `accounts` | id, code (UNIQUE, e.g. `1001`), name, group_id → account_groups, nature (`Dr` / `Cr`, its normal balance side), is_active (0/1), is_system (0/1, e.g. Capital, cannot be deleted) |

**Years and vouchers**

| Table | Fields |
|---|---|
| `fiscal_years` | id, label (`2026-27`), start_date, end_date, is_closed (0/1). Indian FY: 1 April to 31 March. |
| `vouchers` | id, uuid (UNIQUE), fy_id → fiscal_years, type (`PMT` payment, `RCT` receipt, `JNL` journal, `CTR` contra, `OPN` opening, `CLS` closing), serial (INTEGER), number (TEXT, e.g. `PMT/2026-27/00042`, UNIQUE), date, narration, status (`posted` / `void`), source (`pc` / `phone`), void_reason (nullable), inbox_id → sync_inbox (nullable) |
| `voucher_lines` | id, voucher_id → vouchers, line_no, account_id → accounts, debit (INTEGER ≥ 0), credit (INTEGER ≥ 0), payment_mode (`cash` / `upi` / `card` / `bank` / `cheque` / null), ref (cheque no., UPI ref, etc.), memo |
| `voucher_counters` | fy_id, type, last_serial. PRIMARY KEY (fy_id, type). Used to hand out the next serial. |
| `opening_balances` | id, account_id, fy_id, amount, side (`Dr` / `Cr`). UNIQUE (account_id, fy_id). Posted as one `OPN` voucher so the ledger stays the single source of truth. |

**Planning and tracking**

| Table | Fields |
|---|---|
| `budgets` | id, fy_id, account_id, period (`month` / `year`), period_start, amount |
| `loans` | id, name, lender, account_id (the liability account), principal, annual_rate_bp (rate in basis points, 9.5% = 950), start_date, tenure_months, emi_amount, emi_day |
| `loan_schedule` | id, loan_id, due_date, emi, principal_part, interest_part, voucher_id (nullable, set when paid) |
| `recurring_items` | id, name, template_json (the voucher lines to create), frequency (`monthly` / `quarterly` / `yearly`), day_of_period, next_due, is_active |
| `credit_cards` | id, name, account_id (liability account), statement_day, due_day, credit_limit |
| `cc_statements` | id, card_id, period_start, period_end, statement_date, due_date, total_due, min_due, paid_voucher_id (nullable) |
| `reminders` | id, title, due_date, kind (`emi` / `cc_due` / `recurring` / `custom`), source_id (nullable), is_done |

**People and history**

| Table | Fields |
|---|---|
| `users` | id, name, role (`admin` / `viewer`), pin_hash (nullable). Probably just one or two people. |
| `audit_log` | id, entity (table name), entity_id, action (`create` / `update` / `void` / `post`), before_json, after_json, user_id, at |
| `sync_inbox` | id, uuid (UNIQUE), device_id, kind, payload_json, received_at, status (`pending` / `posted` / `rejected`), voucher_id (nullable), note |

### Rules the database enforces

- Each line has exactly one side: `CHECK ((debit > 0 AND credit = 0) OR (credit > 0 AND debit = 0))`.
- A voucher can only become `posted` when its total debits equal total credits and it has at least two lines. This is checked in the posting code inside one transaction, and a trigger blocks `status = 'posted'` if the totals differ.
- Posted vouchers are never edited or deleted. A mistake is fixed by voiding (status `void`, reason kept) and posting a corrected voucher. Every change writes an `audit_log` row.
- No posting into a closed fiscal year.
- Foreign keys on (`PRAGMA foreign_keys = ON`).

---

## 3. File format the phone writes

| Option | Notes |
|---|---|
| **A. One JSON file per entry (recommended)** | `outbox/<uuid>.json`. Each file is written once and never touched again. Two phones, a retry, or a half-finished upload cannot corrupt anything else. Easy to read, easy to debug. |
| B. One growing JSON/CSV file | Every write rewrites the whole file. Drive has no locking, so two writers lose data. |
| C. A SQLite file on Drive | Corrupts if both sides touch it; Drive syncs whole files. |
| D. Protobuf or other binary | Smaller, but harder to inspect and the volume here is tiny. |

### Recommended entry file

```json
{
  "schema_version": 1,
  "uuid": "6f1c2a9e-3b7d-4e1a-9c55-0d2f8e7a1b34",
  "device_id": "pixel-7-dad",
  "created_at": "2026-11-25T16:38:26Z",
  "kind": "expense",
  "payload": {
    "date": "2026-11-25",
    "amount_paise": 45000,
    "account_code": "5102",
    "paid_from_code": "1001",
    "payment_mode": "upi",
    "ref": "UPI 4321...",
    "narration": "Vegetables, Saturday market"
  }
}
```

- `kind` values for v1: `expense`, `income`, `transfer`, `note` (free text the PC turns into a voucher by hand).
- `account_code` values come from the snapshot's account list, so the phone shows real accounts in its pickers. If the phone is offline and has no snapshot yet, it may leave codes empty and the PC fills them in at review.
- The phone keeps its own copy in Room with a `uploaded` flag, and retries uploads until Drive confirms.
- `schema_version` lets the PC read old files after the format changes.

---

## 4. How the phone writes to Drive

| Option | Notes |
|---|---|
| **A. Write locally first, upload in the background (recommended)** | Save to Room instantly (works offline), then a WorkManager job uploads pending files when online. The entry is never lost if the network drops. |
| B. Upload directly on save | Fails offline; the user would see errors at the market. |

Details:
- Auth: Google Sign-In with only the `drive.appdata` scope. That scope sees nothing else in the Drive.
- Upload as `outbox/<uuid>.json`. Before uploading, check whether a file with that name already exists (a retry after a lost response), and skip if so.
- Mark the Room row uploaded only after Drive returns success.

---

## 5. How the PC reads

| Option | Notes |
|---|---|
| **A. Poll on open + a "Sync now" button + every 15 minutes while open (recommended)** | Simple and enough for a household. |
| B. Drive push notifications | Needs a public webhook server. Not worth it. |

Steps for each sync:
1. List `outbox/` in appDataFolder.
2. For each file: download, validate against `schema_version`, then `INSERT INTO sync_inbox` with its `uuid`. The UNIQUE constraint means a file already imported is skipped quietly.
3. Only after the insert commits, move the file to `processed/` (in Drive, change its parent). If the PC crashes between step 2 and 3, the next sync re-reads the file, the insert is skipped by the uuid, and the move happens then. Nothing is imported twice.
4. Files that fail validation go to `rejected/` with the reason logged, so nothing vanishes silently.
5. The Inbox screen shows `pending` items. Dad reviews, edits accounts if needed, and posts. Posting creates the voucher, assigns its number, and sets the inbox row to `posted`.
6. Optionally delete `processed/` files older than 90 days to keep Drive tidy.

---

## 6. PC → phone snapshot

| Option | Notes |
|---|---|
| **A. One `snapshot.json`, replaced each sync (recommended)** | The phone only ever needs the latest view. Small file. |
| B. Per-account files | More requests, no benefit. |

Contents:

```json
{
  "schema_version": 1,
  "generated_at": "2026-11-25T17:00:00Z",
  "fy": "2026-27",
  "accounts": [ { "code": "5102", "name": "Groceries", "group": "Household", "nature": "Dr", "kind": "expense" } ],
  "balances": [ { "code": "1001", "name": "Cash in hand", "balance_paise": 1234500, "side": "Dr" } ],
  "reminders": [ { "title": "Home loan EMI", "due_date": "2026-12-05", "amount_paise": 2345600 } ],
  "inbox_status": [ { "uuid": "6f1c...", "status": "posted", "number": "PMT/2026-27/00042" } ]
}
```

`inbox_status` lets the phone show "posted as PMT/2026-27/00042" next to an entry it sent. The PC writes to a temporary name and renames, so the phone never reads a half-written snapshot.

---

## 7. Voucher numbering

| Option | Notes |
|---|---|
| **A. `<TYPE>/<FY>/<serial>`, e.g. `PMT/2026-27/00042` (recommended)** | Matches Indian practice. Serial restarts each fiscal year, per type. |
| B. One global running number | Simpler, but harder to read and does not restart per year. |

- Assigned by the PC only, at the moment of posting, inside the same database transaction as the post (from `voucher_counters`). Phone entries have a uuid but no number until posted.
- A number is never reused. Deleting means voiding: the voucher stays, marked `void`, its number kept, and it drops out of reports.

---

## 8. Year-end close

| Option | Notes |
|---|---|
| **A. Closing voucher + opening voucher, with preview (recommended)** | Fully visible in the ledger, reversible by voiding both. |
| B. Compute opening balances on the fly, no vouchers | Less clutter, but the books never show the close and auditing is harder. |

Steps:
1. **Preview**: show each income and expense account's balance, the net surplus or deficit, and the new capital balance. Nothing is written yet.
2. **Confirm**: on confirm, in one transaction:
   - Post a `CLS` voucher dated 31 March that zeroes every income and expense account against the Capital account.
   - Post an `OPN` voucher dated 1 April of the new year carrying forward every asset, liability and capital balance.
   - Mark the old fiscal year `is_closed = 1`.
3. **Reopen** (admin only): void both vouchers and set `is_closed = 0`. Logged in `audit_log`.

---

## 9. Open questions for you

1. Two users (you and Dad) or one? This decides whether `users` and PINs are needed in v1.
2. Should the phone also capture photos of bills? That would add an `attachments/` folder on Drive and a table on the PC.
3. Is GST tracking needed, or is this purely household? (Assumed household, no GST.)

---

## 10. Desktop app: decisions made in Phase 1

UI framework: **Avalonia 12.1** instead of WinUI 3, because WinUI only builds and runs on Windows and the UI is designed on a Mac. Theme: **Semi.Avalonia** with **Semi.Avalonia.DataGrid** for tables. Build needs the .NET 10 SDK; the projects target .NET 10 (LTS), since .NET 8 support ended in November 2026. Compiled bindings only (`AvaloniaUseCompiledBindingsByDefault`, `x:DataType` on every view and template). Nullable on, warnings as errors, for every project.

Layers: `Ostra.Core` (domain + SQLite, no UI) → `Ostra.ViewModels` (screen logic, no UI types) → `Ostra.Desktop` (Avalonia views). Core and view models are unit-tested; every view is rendered headless in a test.

How the requirements' "edit" and "delete" (§6.2 of the requirements) map onto "posted vouchers are never edited" (§2 above):

- **Delete** = void. The voucher keeps its number, shows as void with the reason, and drops out of balances.
- **Edit** = void the original and post the corrected voucher in one transaction. The corrected voucher gets the next number; the original records `replaced_by_id` and the reason. A failed edit leaves the original untouched.
- **Duplicate** = a new draft with the same type, narration and lines, today's date and a new uuid.
- Every post, void, edit and master change writes an `audit_log` row in the same transaction.

Database guards added beyond §2: vouchers are inserted as `draft` and only then set to `posted` (the balance trigger runs at that moment); triggers block changing or deleting posted vouchers and their lines, and inserting into a closed year. Schema version is tracked with `PRAGMA user_version`.

Double-posting guard: each draft carries its uuid from the moment the screen opens. Posting the same uuid again returns the voucher already posted.

Opening balances: typed per account into a draft, then posted once with "Post opening balances" as one `OPN` voucher. Posting again (only if something changed) voids the previous `OPN` and posts a new one, so the number moves on only when the figures really changed. Deactivated accounts keep their opening balance editable. **"Balances as on" date:** books may begin part-way through a year (stored in `settings`); the `OPN` voucher is dated that day and no voucher may be dated earlier. Income and expense openings are accepted only when books begin mid-year; for a 1 April start they must be zero ("start the year at zero"). **Assumption:** the difference between entered debits and credits goes to Capital (3001), since net worth is assets minus liabilities; Capital's own opening is not typed in.

Voucher entry (Phase 1 additions after the banker review):
- Payments and receipts use quick entry (pick cash/bank once, then accounts and amounts); journals and contras, or any voucher with lines on both sides, use the full Dr/Cr grid.
- Keyboard: Enter moves to the next field, Tab or Enter past the last line adds a line, Ctrl+Enter posts (after a confirmation), Ctrl+B fills the difference, Esc cancels the confirmation.
- Dates accept `5`, `5/11`, `05-11-2026`, `5.11.26`, `2026-11-05`. Two-digit years use the window current year −79 to +20 (so `62` means 1962, flagged by the warning below). **Soft warnings** (never block, shown at confirmation as "Post anyway"): date in another FY or more than 30 days ahead; payment not paid from cash/bank/card; receipt not into cash/bank; cash or bank going into credit.
- Amounts: `450/-` accepted; wrong comma grouping is rejected with a message naming the cell.
- Register search matches narration, voucher number (`pmt/2026-27/1` works), account name or code, and amount; filter by type and dates. "Void" replaces "Delete"; voided vouchers link to their replacement.
- Account type cannot be changed once an account has entries. Account groups can be added and renamed on their own page.
- Backup: `Books.Backup(path)` writes a consistent copy (SQLite `VACUUM INTO`). No screen for it yet.

Round-2 changes:
- **Year-end close (built, §8 option A):** Year-end close page previews income/expense, surplus or deficit and new capital, then one confirmation posts the `CLS` voucher (31 March, zeroes income and expense against Capital 3001), posts an `OPN` voucher dated 1 April of the next year (`Brought forward from …`), and locks the year. A year can be closed only after it has ended, only after the earlier year is closed, and only if the next year has no opening balances of its own. Reopening needs a reason, voids both vouchers, unlocks the year, and is audited. While the close stands, the next year's opening balances cannot be edited. Reports (Phase 4) must leave `CLS` vouchers out of the profit and loss.
- The first posted opening sets the books-begin date (nothing can be dated earlier). Dates more than one financial year from today are refused (not just warned). Cash/bank-into-credit warns once, when the entry tips the account over, and checks the balance on the voucher's own date.
- Backup and restore page: dated file name, asks before replacing a file, restore checks the file (integrity and Ostra tables), keeps the current books beside them as `ostra-before-restore-<timestamp>.db`, then asks to close and reopen the app.
- Round 3: restore and backup refuse the live file; a restore that fails after the books closed asks to close and reopen; reopening warns when the next year already has entries and the dashboard reminds while a year stays reopened; Edit and Void are off for vouchers in a closed year (with the reason shown) and a date in a closed year is flagged as soon as it is typed.
- Voucher numbering stays fixed as `TYPE/FY/serial` (decided, F21 closed).

Default chart: an Indian household chart is seeded on first run (codes 1xxx assets, 2xxx liabilities, 3001 Capital, 4xxx income, 5xxx expenses). Capital is a system account: it cannot be deleted, deactivated or recoded. Accounts with history cannot be deleted, only deactivated; deactivated accounts cannot be posted to.

Not in Phase 1 yet: login and roles (open question 1), year-end close (§8), reports and export (Phase 2). Phone sync is in §11.

---

## 11. Phone sync over home Wi-Fi (replaces the Drive mailbox of §4–6)

The iPhone app (PR 6) talks to the computer directly on the home Wi-Fi instead of through Google Drive. No internet service is involved. Sync works only while Ostra is open on the computer and both devices are on the same network. The entry file of §3 and the review step of §5 stay the same.

**Settings on the computer (Phone page):** a sync password (PBKDF2-SHA256, 210,000 rounds, stored as a hash), sync on or off (remembered, started when Ostra opens), the pairing code, and the list of paired phones with Remove.

**Identity:** a self-signed ECDSA P-256 certificate, created once and kept beside the books as `sync-identity.pfx` (owner-only permissions). The phone pins its SHA-256 (of the DER certificate) from the QR code, so no certificate authority is needed.

**Pairing QR code** (JSON): `{v:1, server_id, name, hosts[], port, cert_sha256, pair_code}`. `hosts` lists the computer's private IPv4 addresses; `port` defaults to 47823. A pair code works once, for 10 minutes, and dies after 5 wrong passwords. It lives only in memory.

**Discovery:** Bonjour `_ostra._tcp` with TXT `id=<server_id>` (macOS, through `dns-sd`). Elsewhere the phone uses the QR `hosts`.

**HTTPS API** (HTTP/1.1 over TLS, one request per connection, JSON bodies up to 64 KB):

| Call | Answer |
|---|---|
| `POST /v1/pair` `{pair_code, password, device_id, device_name}` | 200 `{token, server_id}`; 403 wrong password; 410 code gone or used |
| `GET /v1/snapshot` (Bearer token) | 200 snapshot; 401 unknown token |
| `POST /v1/entries` (Bearer token) body = §3 entry | 200 `{status: received or duplicate}`; 422 `{reason}`; 401 |

Only a SHA-256 of each token is stored (`sync_devices`). Removing a phone revokes its token.

**Entries:** checked on arrival (schema 1, expense or income only; transfer and note are refused for now; amount above zero and at most ₹1 crore; date `yyyy-MM-dd`). Accepted entries wait in `sync_inbox` (migration v4) and never touch the books until someone posts them on the Phone inbox page, where the accounts and date can be corrected. An expense posts as `PMT` (Dr spent-on, Cr paid-from), income as `RCT`. The voucher keeps the phone's uuid, so a resend is a duplicate. Rejecting needs a reason, which the phone shows; a rejection can be restored.

**Snapshot** (snake_case JSON): `schema_version, generated_at, fy, accounts{code,name,group,nature,kind,uses}, balances{code,name,balance_paise,side}, month{period,income_paise,expense_paise}, budgets{name,period,budget_paise,actual_paise,state}, reminders{id,kind,title,due_date,amount_paise?}, inbox_status{uuid,status,number?,reason?}, history, expense_by_account{period,code,name,amount_paise}`. `inbox_status` covers that phone's entries from the last 120 days, so the phone can show "Posted as PMT/…" or the rejection reason.

**Not verified yet:** a real iPhone against a real computer; the Windows firewall prompt; Bonjour on Windows (not built).
