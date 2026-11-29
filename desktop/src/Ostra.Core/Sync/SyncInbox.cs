using System.Globalization;
using Microsoft.Data.Sqlite;
using Ostra.Core.Data;
using Ostra.Core.Domain;
using Ostra.Core.Services;

namespace Ostra.Core.Sync;

public enum InboxStatus
{
    Waiting,
    Posted,
    Rejected,
}

/// <summary>An entry a phone sent, as it waits for review on the computer.</summary>
public sealed record InboxItem(
    long Id,
    Guid Uuid,
    string DeviceId,
    PhoneEntryKind Kind,
    DateOnly Date,
    Money Amount,
    string AccountCode,
    string PaidFromCode,
    PaymentMode? Mode,
    string Reference,
    string Narration,
    InboxStatus Status,
    long? VoucherId,
    string? VoucherNumber,
    string? Reason,
    string ReceivedAt);

/// <summary>What the computer answered when a phone sent an entry.</summary>
public enum ReceiveResult
{
    Received,
    Duplicate,
}

/// <summary>
/// The computer's inbox of phone entries (SPEC §5). Receiving only stores the entry: nothing reaches the
/// books until someone reviews it and posts it as a voucher, which takes the phone's uuid, so it posts once.
/// </summary>
public sealed class SyncInbox
{
    private const string SelectItem =
        "SELECT i.id, i.uuid, i.device_id, i.kind, i.entry_date, i.amount, i.account_code, i.paid_from_code, i.payment_mode, i.ref, i.narration, " +
        "i.status, i.voucher_id, v.number, i.reason, i.received_at FROM sync_inbox i LEFT JOIN vouchers v ON v.id = i.voucher_id ";

    private readonly OstraDatabase _db;
    private readonly ChartOfAccounts _accounts;
    private readonly Vouchers _vouchers;
    private readonly AuditLog _audit;

    public SyncInbox(OstraDatabase db, ChartOfAccounts accounts, Vouchers vouchers, AuditLog audit)
    {
        _db = db;
        _accounts = accounts;
        _vouchers = vouchers;
        _audit = audit;
    }

    /// <summary>Stores an entry from a paired phone. Sending the same uuid again changes nothing.</summary>
    public ReceiveResult Receive(PhoneEntry entry, string deviceId, string json) =>
        _db.InTransaction(tx =>
        {
            if (_db.Scalar("SELECT 1 FROM sync_inbox WHERE uuid = $u", tx, ("$u", entry.Uuid.ToString())) is not null)
            {
                return ReceiveResult.Duplicate;
            }

            string now = _db.Now();
            long id = _db.Insert(
                "INSERT INTO sync_inbox (uuid, device_id, kind, entry_date, amount, account_code, paid_from_code, payment_mode, ref, narration, phone_created, json, received_at, updated_at) " +
                "VALUES ($u, $d, $k, $date, $a, $ac, $pf, $pm, $ref, $n, $pc, $j, $now, $now)",
                tx,
                ("$u", entry.Uuid.ToString()),
                ("$d", deviceId),
                ("$k", entry.Kind.ToString().ToLowerInvariant()),
                ("$date", DateInput.ToStorage(entry.Date)),
                ("$a", entry.Amount.Paise),
                ("$ac", entry.AccountCode),
                ("$pf", entry.PaidFromCode),
                ("$pm", entry.Mode?.ToDb()),
                ("$ref", entry.Reference),
                ("$n", entry.Narration),
                ("$pc", entry.CreatedAt),
                ("$j", json),
                ("$now", now));
            _audit.Write(tx, "sync_inbox", id, "receive", null, new { uuid = entry.Uuid, device = deviceId, amount = entry.Amount.Paise });
            return ReceiveResult.Received;
        });

    public IReadOnlyList<InboxItem> List(InboxStatus? status = null) =>
        _db.Query(
            SelectItem + "WHERE ($s IS NULL OR i.status = $s) ORDER BY i.entry_date DESC, i.id DESC",
            Map,
            null,
            ("$s", status?.ToString().ToLowerInvariant()));

    public int WaitingCount =>
        Convert.ToInt32(_db.Scalar("SELECT COUNT(*) FROM sync_inbox WHERE status = 'waiting'"), CultureInfo.InvariantCulture);

    public InboxItem Get(long id) => Get(id, null);

    /// <summary>Entries one phone sent in the last <paramref name="days"/> days, for its snapshot.</summary>
    public IReadOnlyList<InboxItem> ForDevice(string deviceId, DateOnly since) =>
        _db.Query(
            SelectItem + "WHERE i.device_id = $d AND (i.status = 'waiting' OR substr(i.updated_at, 1, 10) >= $since) ORDER BY i.id",
            Map,
            null,
            ("$d", deviceId),
            ("$since", DateInput.ToStorage(since)));

    /// <summary>
    /// The voucher a phone entry would become: a payment (Dr spend, Cr cash/bank) or a receipt (Dr cash/bank, Cr income).
    /// Nothing is saved. The draft carries the phone's uuid and is marked as from the phone.
    /// </summary>
    public VoucherDraft DraftFor(InboxItem item, long accountId, long moneyAccountId, DateOnly date, string narration, PaymentMode? mode)
    {
        DraftLine[] lines = item.Kind == PhoneEntryKind.Expense
            ? new[] { new DraftLine(accountId, item.Amount, Money.Zero, null, Blank(item.Reference)), new DraftLine(moneyAccountId, Money.Zero, item.Amount, mode, Blank(item.Reference)) }
            : new[] { new DraftLine(moneyAccountId, item.Amount, Money.Zero, mode, Blank(item.Reference)), new DraftLine(accountId, Money.Zero, item.Amount, null, Blank(item.Reference)) };
        return new VoucherDraft(item.Uuid, item.Kind == PhoneEntryKind.Expense ? VoucherType.PMT : VoucherType.RCT, date, narration.Trim(), lines, VoucherSource.Phone);
    }

    /// <summary>Posts a waiting entry as a voucher and marks it posted, in one transaction.</summary>
    public Voucher Post(long id, long accountId, long moneyAccountId, DateOnly date, string narration, PaymentMode? mode)
    {
        InboxItem item = Get(id, null);
        Account money = _accounts.GetAccount(moneyAccountId);
        if (!_accounts.IsCashOrBank(money) && !(item.Kind == PhoneEntryKind.Expense && _accounts.IsCard(money)))
        {
            throw new MasterDataException(item.Kind == PhoneEntryKind.Expense ? "Choose the cash, bank or card account it was paid from." : "Choose the cash or bank account it went into.");
        }

        return _db.InTransaction(tx =>
        {
            InboxItem current = Get(id, tx);
            if (current.Status != InboxStatus.Waiting)
            {
                throw new MasterDataException(current.Status == InboxStatus.Posted ? $"That entry is already posted as {current.VoucherNumber}." : "That entry was rejected. Bring it back first.");
            }

            Voucher voucher = _vouchers.Post(DraftFor(current, accountId, moneyAccountId, date, narration, mode), tx, allowSystemTypes: false);
            _db.Execute(
                "UPDATE sync_inbox SET status = 'posted', voucher_id = $v, reason = NULL, updated_at = $now WHERE id = $id",
                tx,
                ("$v", voucher.Id),
                ("$now", _db.Now()),
                ("$id", id));
            _audit.Write(tx, "sync_inbox", id, "post", new { status = "waiting" }, new { status = "posted", voucher = voucher.Number });
            return voucher;
        });
    }

    /// <summary>Turns a waiting entry down. The phone shows the reason after its next sync.</summary>
    public void Reject(long id, string reason)
    {
        reason = reason?.Trim() ?? string.Empty;
        if (reason.Length == 0)
        {
            throw new MasterDataException("Give a reason, so the phone can show why.");
        }

        _db.InTransaction(tx =>
        {
            InboxItem item = Get(id, tx);
            if (item.Status != InboxStatus.Waiting)
            {
                throw new MasterDataException("Only a waiting entry can be rejected.");
            }

            _db.Execute("UPDATE sync_inbox SET status = 'rejected', reason = $r, updated_at = $now WHERE id = $id", tx, ("$r", reason), ("$now", _db.Now()), ("$id", id));
            _audit.Write(tx, "sync_inbox", id, "reject", new { status = "waiting" }, new { status = "rejected", reason });
        });
    }

    /// <summary>Brings a rejected entry back to the waiting list.</summary>
    public void Restore(long id) =>
        _db.InTransaction(tx =>
        {
            InboxItem item = Get(id, tx);
            if (item.Status != InboxStatus.Rejected)
            {
                throw new MasterDataException("Only a rejected entry can be brought back.");
            }

            _db.Execute("UPDATE sync_inbox SET status = 'waiting', reason = NULL, updated_at = $now WHERE id = $id", tx, ("$now", _db.Now()), ("$id", id));
            _audit.Write(tx, "sync_inbox", id, "restore", new { status = "rejected", reason = item.Reason }, new { status = "waiting" });
        });

    private InboxItem Get(long id, SqliteTransaction? tx) =>
        _db.Query(SelectItem + "WHERE i.id = $id", Map, tx, ("$id", id)).SingleOrDefault()
        ?? throw new MasterDataException($"Phone entry {id} does not exist.");

    private static InboxItem Map(SqliteDataReader r) =>
        new(
            r.GetInt64(0),
            Guid.Parse(r.GetString(1)),
            r.GetString(2),
            r.GetString(3) == "income" ? PhoneEntryKind.Income : PhoneEntryKind.Expense,
            DateInput.FromStorage(r.GetString(4)),
            new Money(r.GetInt64(5)),
            r.GetString(6),
            r.GetString(7),
            r.IsDBNull(8) ? null : EnumText.Parse<PaymentMode>(r.GetString(8)),
            r.GetString(9),
            r.GetString(10),
            EnumText.Parse<InboxStatus>(r.GetString(11)),
            r.IsDBNull(12) ? null : r.GetInt64(12),
            r.IsDBNull(13) ? null : r.GetString(13),
            r.IsDBNull(14) ? null : r.GetString(14),
            r.GetString(15));

    private static string? Blank(string text) => string.IsNullOrWhiteSpace(text) ? null : text;
}
