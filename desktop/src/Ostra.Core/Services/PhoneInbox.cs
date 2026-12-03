using System.Globalization;
using System.Text.Json;
using Ostra.Core.Data;
using Ostra.Core.Domain;

namespace Ostra.Core.Services;

public enum PhoneEntryKind
{
    Expense,
    Income,
    Transfer,
    Note,
}

/// <summary>One entry the phone sent, waiting to be posted or already dealt with.</summary>
public sealed record InboxItem(
    long Id,
    Guid Uuid,
    string DeviceId,
    PhoneEntryKind Kind,
    DateOnly? Date,
    Money Amount,
    string AccountCode,
    string PaidFromCode,
    PaymentMode? Mode,
    string Reference,
    string Narration,
    string Status,
    string? Reason,
    string? VoucherNumber,
    DateTime ReceivedUtc);

/// <summary>The answer to one sent entry: HTTP status and, unless the body could not be read at all, its uuid and outcome.</summary>
public sealed record ReceiveResult(int Http, Guid? Uuid, string? Status, string? Reason);

/// <summary>
/// Entries sent by the phone (docs/SPEC.md §5). Nothing reaches the ledger until a person posts it here,
/// and the entry's uuid becomes the voucher's uuid, so it can never be posted twice.
/// </summary>
public sealed class PhoneInbox
{
    private const long MaxPaise = 1_000_000_000_000_00;

    private readonly OstraDatabase _db;
    private readonly ChartOfAccounts _accounts;
    private readonly Vouchers _vouchers;
    private readonly AuditLog _audit;

    public PhoneInbox(OstraDatabase db, ChartOfAccounts accounts, Vouchers vouchers, AuditLog audit)
    {
        _db = db;
        _accounts = accounts;
        _vouchers = vouchers;
        _audit = audit;
    }

    /// <summary>Raised after an entry is stored, so the screen can update its count.</summary>
    public event EventHandler? Changed;

    public ReceiveResult Receive(string deviceId, string json)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return new ReceiveResult(400, null, null, "That is not JSON.");
        }

        using (doc)
        {
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !Guid.TryParse(Text(root, "uuid"), out Guid uuid))
            {
                return new ReceiveResult(422, null, "rejected", "The entry has no valid uuid.");
            }

            if (_db.Scalar("SELECT 1 FROM sync_inbox WHERE uuid = $u", null, ("$u", uuid.ToString())) is not null)
            {
                return new ReceiveResult(200, uuid, "duplicate", null);
            }

            string? problem = Unreadable(root);
            string status = problem is null ? "pending" : "rejected";
            _db.InTransaction(tx =>
            {
                string now = _db.Now();
                long id = _db.Insert(
                    "INSERT INTO sync_inbox (uuid, device_id, raw_json, status, reason, received_at, updated_at) VALUES ($u, $d, $j, $s, $r, $now, $now)",
                    tx,
                    ("$u", uuid.ToString()),
                    ("$d", deviceId),
                    ("$j", json),
                    ("$s", status),
                    ("$r", problem),
                    ("$now", now));
                _audit.Write(tx, "sync_inbox", id, problem is null ? "receive" : "reject", null, new { Status = status, Reason = problem });
            });
            Changed?.Invoke(this, EventArgs.Empty);
            return problem is null ? new ReceiveResult(200, uuid, "received", null) : new ReceiveResult(422, uuid, "rejected", problem);
        }
    }

    public int PendingCount => Convert.ToInt32(_db.Scalar("SELECT COUNT(*) FROM sync_inbox WHERE status = 'pending'"), CultureInfo.InvariantCulture);

    public IReadOnlyList<InboxItem> Pending() => List("i.status = 'pending'", null);

    /// <summary>Everything one phone has sent, for the status list in its snapshot.</summary>
    public IReadOnlyList<InboxItem> FromDevice(string deviceId) => List("i.device_id = $d", deviceId);

    /// <summary>Why the entry cannot be posted as it stands, in plain words, or null.</summary>
    public string? Problem(InboxItem item)
    {
        if (item.Kind == PhoneEntryKind.Note)
        {
            return "A note. Choose the accounts and the amount.";
        }

        var accounts = _accounts.ListAccounts();
        foreach (string code in new[] { item.AccountCode, item.PaidFromCode })
        {
            if (code.Length == 0)
            {
                return "No account chosen on the phone. Pick one.";
            }

            Account? account = accounts.FirstOrDefault(a => a.Code == code);
            if (account is null)
            {
                return $"Account {code} does not exist. Pick another.";
            }

            if (!account.IsActive)
            {
                return $"Account {code} is switched off. Pick another.";
            }
        }

        VoucherDraft draft = Draft(
            item.Uuid,
            item.Kind,
            item.Date ?? _db.Clock.Today,
            accounts.First(a => a.Code == item.AccountCode).Id,
            accounts.First(a => a.Code == item.PaidFromCode).Id,
            item.Amount,
            item.Mode,
            item.Reference,
            item.Narration);
        return _vouchers.Validate(draft).FirstOrDefault()?.Message;
    }

    /// <summary>
    /// The voucher for a reviewed entry. For money out, <paramref name="accountId"/> is what it was spent on and
    /// <paramref name="otherId"/> paid; for money in, the source and where it arrived; for a move, to and from.
    /// </summary>
    public VoucherDraft Draft(Guid uuid, PhoneEntryKind kind, DateOnly date, long accountId, long otherId, Money amount, PaymentMode? mode, string? reference, string narration)
    {
        bool income = kind == PhoneEntryKind.Income;
        string? refText = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim();
        DraftLine debit = income ? DraftLine.Dr(otherId, amount, mode) with { Reference = refText } : DraftLine.Dr(accountId, amount);
        DraftLine credit = income ? DraftLine.Cr(accountId, amount) : DraftLine.Cr(otherId, amount, mode) with { Reference = refText };
        VoucherType type = kind switch
        {
            PhoneEntryKind.Income => VoucherType.RCT,
            PhoneEntryKind.Transfer when IsMoney(accountId) && IsMoney(otherId) => VoucherType.CTR,
            _ => VoucherType.PMT,
        };
        return new VoucherDraft(uuid, type, date, narration, [debit, credit], VoucherSource.Phone);
    }

    public Voucher Post(long id, VoucherDraft draft)
    {
        InboxItem item = RequirePending(id);
        Voucher posted = _db.InTransaction(tx =>
        {
            Voucher v = _vouchers.Post(draft with { Uuid = item.Uuid, Source = VoucherSource.Phone }, tx, allowSystemTypes: false);
            _db.Execute("UPDATE sync_inbox SET status = 'posted', voucher_id = $v, updated_at = $now WHERE id = $id", tx, ("$v", v.Id), ("$now", _db.Now()), ("$id", id));
            _audit.Write(tx, "sync_inbox", id, "post", new { Status = "pending" }, new { Status = "posted", v.Number });
            return v;
        });
        Changed?.Invoke(this, EventArgs.Empty);
        return posted;
    }

    public void Reject(long id, string reason)
    {
        reason = reason.Trim();
        if (reason.Length == 0)
        {
            throw new MasterDataException("Say why, so the phone can show it.");
        }

        RequirePending(id);
        _db.InTransaction(tx =>
        {
            _db.Execute("UPDATE sync_inbox SET status = 'rejected', reason = $r, updated_at = $now WHERE id = $id", tx, ("$r", reason), ("$now", _db.Now()), ("$id", id));
            _audit.Write(tx, "sync_inbox", id, "reject", new { Status = "pending" }, new { Status = "rejected", Reason = reason });
        });
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private InboxItem RequirePending(long id) =>
        Pending().FirstOrDefault(i => i.Id == id) ?? throw new MasterDataException("That entry has already been dealt with.");

    private bool IsMoney(long accountId) => _accounts.FindAccount(accountId) is { } a && _accounts.IsCashOrBank(a);

    private IReadOnlyList<InboxItem> List(string where, string? deviceId) =>
        _db.Query(
            "SELECT i.id, i.uuid, i.device_id, i.raw_json, i.status, i.reason, v.number, i.received_at " +
            "FROM sync_inbox i LEFT JOIN vouchers v ON v.id = i.voucher_id WHERE " + where + " ORDER BY i.id",
            r => Read(
                r.GetInt64(0),
                Guid.Parse(r.GetString(1)),
                r.GetString(2),
                r.GetString(3),
                r.GetString(4),
                r.IsDBNull(5) ? null : r.GetString(5),
                r.IsDBNull(6) ? null : r.GetString(6),
                DateTime.Parse(r.GetString(7), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal)),
            null,
            ("$d", deviceId));

    private static InboxItem Read(long id, Guid uuid, string deviceId, string json, string status, string? reason, string? number, DateTime received)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;
        JsonElement payload = Payload(root);
        return new InboxItem(
            id,
            uuid,
            deviceId,
            Enum.TryParse(Text(root, "kind"), ignoreCase: true, out PhoneEntryKind kind) ? kind : PhoneEntryKind.Note,
            DateOf(payload),
            new Money(PaiseOf(payload) ?? 0),
            Text(payload, "account_code"),
            Text(payload, "paid_from_code"),
            Enum.TryParse(Text(payload, "payment_mode"), ignoreCase: true, out PaymentMode mode) && Enum.IsDefined(mode) ? mode : null,
            Text(payload, "ref"),
            Text(payload, "narration"),
            status,
            reason,
            number,
            received);
    }

    // Only what makes an entry impossible to show for review. Wrong accounts are fixed on the PC.
    private static string? Unreadable(JsonElement root)
    {
        if (!root.TryGetProperty("schema_version", out JsonElement v) || v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int version) || version != 1)
        {
            return "Unknown schema_version. Update Ostra on the computer or the phone.";
        }

        string kind = Text(root, "kind");
        if (kind is not ("expense" or "income" or "transfer" or "note"))
        {
            return "Unknown kind of entry.";
        }

        if (kind == "note")
        {
            return null;
        }

        JsonElement payload = Payload(root);
        if (DateOf(payload) is null)
        {
            return "The date is missing or not a date.";
        }

        return PaiseOf(payload) is null ? "The amount is missing or not a positive number of paise." : null;
    }

    private static JsonElement Payload(JsonElement root) =>
        root.TryGetProperty("payload", out JsonElement p) && p.ValueKind == JsonValueKind.Object ? p : default;

    private static string Text(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out JsonElement v) || v.ValueKind != JsonValueKind.String)
        {
            return string.Empty;
        }

        try
        {
            return v.GetString()!.Trim();
        }
        catch (InvalidOperationException)
        {
            // Half an emoji (a lone surrogate) cannot be read; one bad field must not block the whole inbox.
            return string.Empty;
        }
    }

    private static DateOnly? DateOf(JsonElement payload) =>
        DateOnly.TryParseExact(Text(payload, "date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly d) ? d : null;

    private static long? PaiseOf(JsonElement payload) =>
        payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("amount_paise", out JsonElement v) &&
        v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long paise) && paise > 0 && paise <= MaxPaise
            ? paise
            : null;
}
