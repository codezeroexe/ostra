# Ostra user guide

For the Windows desktop app. Ostra keeps your books on this computer, in `%LOCALAPPDATA%\Ostra`.

## Install

Run `Ostra-Setup-1.0.0.exe`. It installs for your Windows account only, with Start menu and desktop shortcuts; no administrator password is needed. Nothing else needs to be installed.

The installer is not signed, so Windows SmartScreen may warn. Choose **More info**, then **Run anyway**, only if the file came from someone you trust.

To remove Ostra, use **Settings > Apps** in Windows. Your books, backups and logs in `%LOCALAPPDATA%\Ostra` are kept.

The version number is at the bottom of Ostra's **Settings** list.

## First run

Short hints point at the main controls. **Skip** closes them; **Settings > Show hints** brings them back.

1. Add your **Starting balances**.
2. Check **Accounts** and **Categories**.
3. Add entries.

**Ctrl+N** makes a new entry. **Ctrl+K** searches pages and commands. **Ctrl+B** shows or hides the sidebar. The year box at the top of the sidebar picks the financial year (April to March) you are looking at.

## Starting balances

Open **Starting balances**. Set the year and the date the books start. For each account type what it held on that date and check that it says **You have** or **You owe** (click to switch). Leave the others blank. Press **Post starting balances**.

## Entries

Press **New entry** and pick a type:

- **Money out**: paid from a cash or bank account to one or more others.
- **Money in**: received into a cash or bank account.
- **Transfer**: between your own accounts.
- **Adjustment**: anything else.

Give the date (dd/mm/yyyy), accounts, amounts and a note, then **Post** (Ctrl+Enter) and confirm. **Accounting grid (F2)** shows debit and credit columns.

On the **Entries** page you can search and filter. Select an entry to **Edit** (a reason is asked), **Duplicate** or **Cancel entry**. A cancelled entry is kept; **Show cancelled** lists it.

## Accounts and categories

**Accounts** lists the places money is kept, owed, earned or spent. Use **Add account**, or select one to rename it or change its category. An account can be deactivated, which hides it from pickers and keeps its history. **Categories** groups accounts; **Add category** makes a new one.

## Bills, reminders and budgets

**Bills and reminders** has what is due soon, reminders, loans and EMIs, recurring payments and credit cards. When you mark something paid, **Make entry** records it in the books and **Mark only** does not.

**Budgets** sets a limit for a category or account, for a year or a month. **Copy last year's budgets** never replaces one you have already set.

## Reports

**Reports** has Trial balance, Ledger, Income and expenditure, Assets and liabilities, and Ledger enquiry. Pick the dates, then **Export to Excel** or **Export to PDF**. In the trial balance, click an account to open its ledger.

**Settings > Audit trail** lists what was changed and when.

## Import from Excel

1. **Entries > Import from Excel > Download template**.
2. Fill one row per line: Date, Type, Account code, Paid from/into code, Amount, Payment mode, Reference, Narration. The template lists your account codes.
3. Save as .xlsx, then choose or drop the file.
4. Check the result beside each row and press **Post**.

Rows with the same date, note and reference become one entry. Rows with errors are left out. Rows imported before are skipped, so you can fix a sheet and import it again.

## Backup and restore

Open **Backup and restore** and press **Back up now**. **Change…** picks where to save, for example a USB drive. Keep a copy away from this computer.

Ostra also makes its own copy when it starts and when it closes, in `%LOCALAPPDATA%\Ostra\backups`, named `ostra-auto-<date>.db`. There is one per day and the newest 14 are kept. These are on the same drive as the books, so they do not help if the drive fails.

To go back, choose **Choose a backup file…**, then **Restore…**. This replaces everything with the backup. A safety copy of the current books is kept first. When a newer Ostra changes how the books are stored, it first keeps a copy named `ostra-before-upgrade-<version and time>.db`. Ostra then needs to be closed and opened again.

Backup files are not encrypted. Anyone with the file can read it.

## Close the year

Open **Close the year** and pick a year that has ended. It shows what will happen. **Close this year** moves income and expense into Capital, carries balances to the next year and locks the year. **Reopen this year** (a reason is asked) allows changes again; close it again afterwards.

## PIN lock

**Settings > PIN lock**. A PIN is 4 to 8 digits. Ostra asks for it at start and after you press **Lock**. **Lock when not used** can also lock it after 1, 5, 15 or 30 minutes without a key press or mouse move; it is off at first.

After three wrong tries Ostra makes you wait before the next one, from 5 seconds up to 5 minutes.

The PIN is a screen lock, not encryption: the books file can still be read with other tools. There is no way to reset a forgotten PIN. A restored backup brings back the PIN it had.

## Phone sync

The computer and phone must be on the same Wi-Fi.

1. **Phone inbox > Connect a phone**.
2. Set a sync password of at least 6 characters.
3. Scan the code with the phone app. A code works once and expires in 5 minutes; **New code** makes another.

Entries from the phone wait in **Phone inbox**. Check each one, then **Post** or **Reject with a reason**. Ostra must be running to receive. **Remove** disconnects a phone.

**Windows Firewall:** Windows may ask whether to allow Ostra on the network. Allow it on **Private networks**. Ostra uses TCP port 47615, or another free port if that one is taken.

## Troubleshooting

| Problem | What to do |
| --- | --- |
| "Your books could not be opened" | Close any other copy of Ostra and press **Try again**, or **Restore a backup**. The unreadable file is kept. |
| Phone connection could not start | Allow Ostra in Windows Firewall, check the computer is on Wi-Fi, then **Try again**. |
| Phone cannot connect | Same Wi-Fi for both, network set to Private, then **New code** and scan again. |
| Excel file could not be read | Save it as .xlsx, close it in Excel, choose it again. |
| "Something went wrong" | Details are in `%LOCALAPPDATA%\Ostra\logs`. The newest 10 days are kept. |
| A date is refused | Use dd/mm/yyyy. Dates more than a year from today are refused. |
