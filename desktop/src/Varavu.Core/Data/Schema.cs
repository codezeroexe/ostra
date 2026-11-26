namespace Varavu.Core.Data;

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
    };
}
