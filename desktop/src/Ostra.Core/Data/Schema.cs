namespace Ostra.Core.Data;

/// <summary>
/// Database schema, versioned with <c>PRAGMA user_version</c>. Add a new entry to
/// <see cref="Migrations"/> for each change; never edit one that has shipped.
/// Money is INTEGER paise. Dates are ISO text; timestamps are UTC ISO text.
/// </summary>
internal static class Schema
{
    public static readonly string[] Migrations =
    {
        // v1: chart of accounts, fiscal years, vouchers, opening balances, audit log.
        """
        CREATE TABLE account_groups (
            id          INTEGER PRIMARY KEY,
            name        TEXT NOT NULL,
            parent_id   INTEGER REFERENCES account_groups(id),
            nature      TEXT NOT NULL CHECK (nature IN ('asset','liability','equity','income','expense')),
            sort_order  INTEGER NOT NULL DEFAULT 0,
            created_at  TEXT NOT NULL,
            updated_at  TEXT NOT NULL,
            UNIQUE (parent_id, name)
        );

        CREATE TABLE accounts (
            id          INTEGER PRIMARY KEY,
            code        TEXT NOT NULL UNIQUE,
            name        TEXT NOT NULL,
            group_id    INTEGER NOT NULL REFERENCES account_groups(id),
            nature      TEXT NOT NULL CHECK (nature IN ('Dr','Cr')),
            is_active   INTEGER NOT NULL DEFAULT 1 CHECK (is_active IN (0,1)),
            is_system   INTEGER NOT NULL DEFAULT 0 CHECK (is_system IN (0,1)),
            created_at  TEXT NOT NULL,
            updated_at  TEXT NOT NULL
        );

        CREATE TABLE fiscal_years (
            id          INTEGER PRIMARY KEY,
            label       TEXT NOT NULL UNIQUE,
            start_date  TEXT NOT NULL,
            end_date    TEXT NOT NULL,
            is_closed   INTEGER NOT NULL DEFAULT 0 CHECK (is_closed IN (0,1)),
            created_at  TEXT NOT NULL,
            updated_at  TEXT NOT NULL
        );

        CREATE TABLE vouchers (
            id              INTEGER PRIMARY KEY,
            uuid            TEXT NOT NULL UNIQUE,
            fy_id           INTEGER NOT NULL REFERENCES fiscal_years(id),
            type            TEXT NOT NULL CHECK (type IN ('PMT','RCT','JNL','CTR','OPN','CLS')),
            serial          INTEGER NOT NULL,
            number          TEXT NOT NULL UNIQUE,
            date            TEXT NOT NULL,
            narration       TEXT NOT NULL DEFAULT '',
            status          TEXT NOT NULL CHECK (status IN ('draft','posted','void')),
            source          TEXT NOT NULL DEFAULT 'pc' CHECK (source IN ('pc','phone')),
            void_reason     TEXT,
            replaced_by_id  INTEGER REFERENCES vouchers(id),
            inbox_id        INTEGER,
            created_at      TEXT NOT NULL,
            updated_at      TEXT NOT NULL,
            UNIQUE (fy_id, type, serial)
        );
        CREATE INDEX ix_vouchers_fy_date ON vouchers(fy_id, date);

        CREATE TABLE voucher_lines (
            id            INTEGER PRIMARY KEY,
            voucher_id    INTEGER NOT NULL REFERENCES vouchers(id),
            line_no       INTEGER NOT NULL,
            account_id    INTEGER NOT NULL REFERENCES accounts(id),
            debit         INTEGER NOT NULL DEFAULT 0 CHECK (debit >= 0),
            credit        INTEGER NOT NULL DEFAULT 0 CHECK (credit >= 0),
            payment_mode  TEXT CHECK (payment_mode IS NULL OR payment_mode IN ('cash','upi','card','bank','cheque')),
            ref           TEXT,
            memo          TEXT,
            created_at    TEXT NOT NULL,
            updated_at    TEXT NOT NULL,
            CHECK ((debit > 0 AND credit = 0) OR (credit > 0 AND debit = 0)),
            UNIQUE (voucher_id, line_no)
        );
        CREATE INDEX ix_lines_account ON voucher_lines(account_id);

        CREATE TABLE voucher_counters (
            fy_id        INTEGER NOT NULL REFERENCES fiscal_years(id),
            type         TEXT NOT NULL,
            last_serial  INTEGER NOT NULL,
            PRIMARY KEY (fy_id, type)
        );

        CREATE TABLE opening_balances (
            id          INTEGER PRIMARY KEY,
            account_id  INTEGER NOT NULL REFERENCES accounts(id),
            fy_id       INTEGER NOT NULL REFERENCES fiscal_years(id),
            amount      INTEGER NOT NULL CHECK (amount >= 0),
            side        TEXT NOT NULL CHECK (side IN ('Dr','Cr')),
            created_at  TEXT NOT NULL,
            updated_at  TEXT NOT NULL,
            UNIQUE (account_id, fy_id)
        );

        CREATE TABLE audit_log (
            id           INTEGER PRIMARY KEY,
            entity       TEXT NOT NULL,
            entity_id    INTEGER NOT NULL,
            action       TEXT NOT NULL,
            before_json  TEXT,
            after_json   TEXT,
            user_id      INTEGER,
            at           TEXT NOT NULL
        );

        -- A voucher can only become posted when it has 2+ lines and debits equal credits.
        CREATE TRIGGER trg_voucher_post_balanced
        BEFORE UPDATE OF status ON vouchers
        WHEN NEW.status = 'posted'
        BEGIN
            SELECT RAISE(ABORT, 'voucher not balanced')
            WHERE (SELECT COUNT(*) FROM voucher_lines WHERE voucher_id = NEW.id) < 2
               OR (SELECT COALESCE(SUM(debit), 0) - COALESCE(SUM(credit), 0) FROM voucher_lines WHERE voucher_id = NEW.id) <> 0;
        END;

        -- Vouchers are inserted as draft, then posted. Nothing is born posted.
        CREATE TRIGGER trg_voucher_insert_draft
        BEFORE INSERT ON vouchers
        WHEN NEW.status <> 'draft'
        BEGIN
            SELECT RAISE(ABORT, 'vouchers must be inserted as draft');
        END;

        -- Posted vouchers are never edited: only posted -> void, with a reason.
        CREATE TRIGGER trg_voucher_no_edit
        BEFORE UPDATE ON vouchers
        WHEN OLD.status <> 'draft'
        BEGIN
            SELECT RAISE(ABORT, 'posted vouchers cannot be changed')
            WHERE NOT (OLD.status = 'posted' AND NEW.status = 'void' AND NEW.void_reason IS NOT NULL
                       AND NEW.number = OLD.number AND NEW.date = OLD.date AND NEW.fy_id = OLD.fy_id
                       AND NEW.type = OLD.type AND NEW.serial = OLD.serial AND NEW.narration = OLD.narration);
        END;

        CREATE TRIGGER trg_voucher_no_delete
        BEFORE DELETE ON vouchers
        WHEN OLD.status <> 'draft'
        BEGIN
            SELECT RAISE(ABORT, 'posted vouchers cannot be deleted; void them');
        END;

        CREATE TRIGGER trg_lines_no_insert
        BEFORE INSERT ON voucher_lines
        WHEN (SELECT status FROM vouchers WHERE id = NEW.voucher_id) <> 'draft'
        BEGIN
            SELECT RAISE(ABORT, 'lines of a posted voucher cannot be changed');
        END;

        CREATE TRIGGER trg_lines_no_update
        BEFORE UPDATE ON voucher_lines
        WHEN (SELECT status FROM vouchers WHERE id = OLD.voucher_id) <> 'draft'
        BEGIN
            SELECT RAISE(ABORT, 'lines of a posted voucher cannot be changed');
        END;

        CREATE TRIGGER trg_lines_no_delete
        BEFORE DELETE ON voucher_lines
        WHEN (SELECT status FROM vouchers WHERE id = OLD.voucher_id) <> 'draft'
        BEGIN
            SELECT RAISE(ABORT, 'lines of a posted voucher cannot be changed');
        END;

        -- No posting into a closed fiscal year.
        CREATE TRIGGER trg_voucher_closed_year
        BEFORE INSERT ON vouchers
        WHEN (SELECT is_closed FROM fiscal_years WHERE id = NEW.fy_id) = 1
        BEGIN
            SELECT RAISE(ABORT, 'fiscal year is closed');
        END;
        """,

        // v2: app settings (books-begin date, which groups are cash/bank and cards).
        """
        CREATE TABLE settings (
            key    TEXT PRIMARY KEY,
            value  TEXT NOT NULL
        );
        """,

        // v3: personal trackers (requirements §10) and reminders (§11). Kept apart from the ledger: nothing here posts.
        """
        CREATE TABLE reminders (
            id          INTEGER PRIMARY KEY,
            title       TEXT NOT NULL,
            due_date    TEXT NOT NULL,
            amount      INTEGER CHECK (amount IS NULL OR amount >= 0),
            category    TEXT NOT NULL DEFAULT '',
            notes       TEXT NOT NULL DEFAULT '',
            is_done     INTEGER NOT NULL DEFAULT 0 CHECK (is_done IN (0,1)),
            done_at     TEXT,
            created_at  TEXT NOT NULL,
            updated_at  TEXT NOT NULL
        );
        CREATE INDEX ix_reminders_due ON reminders(is_done, due_date);

        CREATE TABLE loans (
            id              INTEGER PRIMARY KEY,
            name            TEXT NOT NULL,
            lender          TEXT NOT NULL DEFAULT '',
            principal       INTEGER NOT NULL CHECK (principal >= 0),
            emi             INTEGER NOT NULL CHECK (emi > 0),
            annual_rate_bp  INTEGER CHECK (annual_rate_bp IS NULL OR annual_rate_bp >= 0),
            frequency       TEXT NOT NULL CHECK (frequency IN ('monthly','quarterly','halfyearly','yearly')),
            start_date      TEXT NOT NULL,
            end_date        TEXT NOT NULL,
            next_due        TEXT,
            account_id      INTEGER REFERENCES accounts(id),
            notes           TEXT NOT NULL DEFAULT '',
            created_at      TEXT NOT NULL,
            updated_at      TEXT NOT NULL
        );

        CREATE TABLE loan_payments (
            id          INTEGER PRIMARY KEY,
            loan_id     INTEGER NOT NULL REFERENCES loans(id) ON DELETE CASCADE,
            due_date    TEXT NOT NULL,
            paid_date   TEXT NOT NULL,
            amount      INTEGER NOT NULL CHECK (amount > 0),
            created_at  TEXT NOT NULL,
            UNIQUE (loan_id, due_date)
        );

        CREATE TABLE recurring_items (
            id          INTEGER PRIMARY KEY,
            name        TEXT NOT NULL,
            direction   TEXT NOT NULL CHECK (direction IN ('payment','receipt')),
            amount      INTEGER NOT NULL CHECK (amount > 0),
            frequency   TEXT NOT NULL CHECK (frequency IN ('weekly','monthly','quarterly','halfyearly','yearly')),
            start_date  TEXT NOT NULL,
            end_date    TEXT,
            next_due    TEXT,
            account_id  INTEGER REFERENCES accounts(id),
            notes       TEXT NOT NULL DEFAULT '',
            created_at  TEXT NOT NULL,
            updated_at  TEXT NOT NULL
        );

        CREATE TABLE recurring_payments (
            id          INTEGER PRIMARY KEY,
            item_id     INTEGER NOT NULL REFERENCES recurring_items(id) ON DELETE CASCADE,
            due_date    TEXT NOT NULL,
            paid_date   TEXT NOT NULL,
            amount      INTEGER NOT NULL CHECK (amount > 0),
            created_at  TEXT NOT NULL,
            UNIQUE (item_id, due_date)
        );

        CREATE TABLE credit_cards (
            id              INTEGER PRIMARY KEY,
            name            TEXT NOT NULL UNIQUE,
            statement_day   INTEGER NOT NULL CHECK (statement_day BETWEEN 1 AND 31),
            due_day         INTEGER NOT NULL CHECK (due_day BETWEEN 1 AND 31),
            credit_limit    INTEGER CHECK (credit_limit IS NULL OR credit_limit >= 0),
            account_id      INTEGER REFERENCES accounts(id),
            notes           TEXT NOT NULL DEFAULT '',
            created_at      TEXT NOT NULL,
            updated_at      TEXT NOT NULL
        );

        CREATE TABLE card_statements (
            id              INTEGER PRIMARY KEY,
            card_id         INTEGER NOT NULL REFERENCES credit_cards(id) ON DELETE CASCADE,
            statement_date  TEXT NOT NULL,
            due_date        TEXT NOT NULL,
            total_due       INTEGER NOT NULL CHECK (total_due >= 0),
            min_due         INTEGER NOT NULL CHECK (min_due >= 0),
            paid            INTEGER NOT NULL DEFAULT 0 CHECK (paid >= 0),
            created_at      TEXT NOT NULL,
            updated_at      TEXT NOT NULL,
            UNIQUE (card_id, statement_date)
        );

        CREATE TABLE budgets (
            id          INTEGER PRIMARY KEY,
            fy_label    TEXT NOT NULL,
            account_id  INTEGER REFERENCES accounts(id),
            group_id    INTEGER REFERENCES account_groups(id),
            month       INTEGER CHECK (month IS NULL OR month BETWEEN 1 AND 12),
            amount      INTEGER NOT NULL CHECK (amount >= 0),
            created_at  TEXT NOT NULL,
            updated_at  TEXT NOT NULL,
            CHECK ((account_id IS NULL) <> (group_id IS NULL))
        );
        CREATE UNIQUE INDEX ux_budgets ON budgets(fy_label, COALESCE(account_id, 0), COALESCE(group_id, 0), COALESCE(month, 0));
        """,

        // v4: phone sync over home Wi-Fi (SPEC §3–6). Paired phones keep only a hash of their token here.
        // Entries from a phone wait in sync_inbox until someone reviews and posts them; the uuid makes a resend harmless.
        """
        CREATE TABLE sync_devices (
            id            INTEGER PRIMARY KEY,
            device_id     TEXT NOT NULL UNIQUE,
            name          TEXT NOT NULL,
            token_hash    TEXT NOT NULL UNIQUE,
            paired_at     TEXT NOT NULL,
            last_seen_at  TEXT
        );

        CREATE TABLE sync_inbox (
            id              INTEGER PRIMARY KEY,
            uuid            TEXT NOT NULL UNIQUE,
            device_id       TEXT NOT NULL,
            kind            TEXT NOT NULL CHECK (kind IN ('expense','income')),
            entry_date      TEXT NOT NULL,
            amount          INTEGER NOT NULL CHECK (amount > 0),
            account_code    TEXT NOT NULL DEFAULT '',
            paid_from_code  TEXT NOT NULL DEFAULT '',
            payment_mode    TEXT CHECK (payment_mode IS NULL OR payment_mode IN ('cash','upi','card','bank','cheque')),
            ref             TEXT NOT NULL DEFAULT '',
            narration       TEXT NOT NULL DEFAULT '',
            phone_created   TEXT NOT NULL,
            json            TEXT NOT NULL,
            status          TEXT NOT NULL DEFAULT 'waiting' CHECK (status IN ('waiting','posted','rejected')),
            voucher_id      INTEGER REFERENCES vouchers(id),
            reason          TEXT,
            received_at     TEXT NOT NULL,
            updated_at      TEXT NOT NULL,
            CHECK ((status = 'posted') = (voucher_id IS NOT NULL))
        );
        CREATE INDEX ix_sync_inbox_status ON sync_inbox(status, entry_date);
        """,
    };
}
