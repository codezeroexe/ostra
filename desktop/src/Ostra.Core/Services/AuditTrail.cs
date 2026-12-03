using System.Globalization;
using System.Text.Json;
using Ostra.Core.Domain;
using Ostra.Core.Export;

namespace Ostra.Core.Services;

public sealed record AuditChange(string Field, string? Before, string? After);

/// <summary>One audit row in plain words. <see cref="At"/> is Indian Standard Time.</summary>
public sealed record AuditItem(long Id, DateTime At, string Action, string Kind, string What, IReadOnlyList<AuditChange> Changes)
{
    public string When => At.ToString("dd/MM/yyyy hh:mm tt", CultureInfo.InvariantCulture);
}

/// <summary>Turns the raw audit_log JSON into readable before and after values (requirements: audit trail).</summary>
public sealed class AuditTrail
{
    private readonly AuditLog _log;
    private readonly ChartOfAccounts _accounts;

    public AuditTrail(AuditLog log, ChartOfAccounts accounts)
    {
        _log = log;
        _accounts = accounts;
    }

    /// <summary>All entries, newest first.</summary>
    public IReadOnlyList<AuditItem> List()
    {
        var accounts = _accounts.ListAccounts().ToDictionary(a => a.Id, a => $"{a.Code} {a.Name}");
        var groups = _accounts.ListGroups().ToDictionary(g => g.Id, g => g.Name);
        var names = new Dictionary<(string, long), string>();
        var state = new Dictionary<string, Dictionary<string, string>>();
        var items = new List<AuditItem>();

        // Oldest first, so a row that only says what is new can be compared with the one before it.
        foreach (AuditEntry e in _log.List())
        {
            Dictionary<string, string> before = Read(e.BeforeJson, accounts, groups);
            Dictionary<string, string> after = Read(e.AfterJson, accounts, groups);

            string key = $"{e.Entity}/{e.EntityId}/{after.GetValueOrDefault("Financial year")}/{after.GetValueOrDefault("Month")}";
            bool change = e.Action is "update" or "set";
            if (change && before.Count == 0 && state.TryGetValue(key, out Dictionary<string, string>? last))
            {
                before = after.Keys.Where(last.ContainsKey).ToDictionary(k => k, k => last[k]);
            }

            bool isNew = e.Action == "set" && !state.ContainsKey(key);
            if (e.Action is "create" or "update" or "set")
            {
                state[key] = after;
            }

            foreach (string field in new[] { "Number", "Name", "Title" })
            {
                // A corrected entry's row belongs to the original, so its old number names it.
                Dictionary<string, string> first = e.Action == "amend" ? before : after;
                if ((first.GetValueOrDefault(field) ?? before.GetValueOrDefault(field)) is string found)
                {
                    names[(e.Entity, e.EntityId)] = found;
                    break;
                }
            }

            var changes = before.Keys.Union(after.Keys)
                .Select(k => new AuditChange(k, before.GetValueOrDefault(k), after.GetValueOrDefault(k)))
                .Where(c => c.Before != c.After)
                .ToList();

            string name = names.GetValueOrDefault((e.Entity, e.EntityId)) ?? "#" + e.EntityId.ToString(CultureInfo.InvariantCulture);
            (string kind, string what) = Describe(e, name, after, accounts, groups);
            if (e.Entity == "vouchers" && Total(e.AfterJson) is Money total)
            {
                what += ", " + total.ToIndianString();
            }
            else if (e.Entity == "card_statements" && long.TryParse(after.GetValueOrDefault("Card"), out long cardId) && names.TryGetValue(("credit_cards", cardId), out string? cardName))
            {
                what = "Card statement: " + cardName;
                changes = changes.Select(c => c.Field == "Card" ? c with { After = cardName } : c).ToList();
            }

            DateTime at = DateTime.Parse(e.At, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal).AddMinutes(330);
            items.Add(new AuditItem(e.Id, at, isNew ? "Added" : ActionLabel(e.Action), kind, what, changes));
        }

        items.Reverse();
        return items;
    }

    public static ReportDocument Report(IReadOnlyList<AuditItem> items, DateOnly from, DateOnly to, DateTime generated) =>
        new(
            "Audit trail",
            Reporting.Period(from, to),
            generated,
            new[] { new ReportColumn("When", Width: 1.3f), new ReportColumn("Action"), new ReportColumn("What", Width: 2.2f), new ReportColumn("Changes", Width: 3.5f) },
            items.Select(i => new ReportRow(new ReportCell[]
            {
                i.When,
                i.Action,
                i.What,
                string.Join("; ", i.Changes.Select(c => $"{c.Field}: {c.Before ?? "(nothing)"} to {c.After ?? "(nothing)"}")),
            })).ToList());

    private static string ActionLabel(string action) => action switch
    {
        "create" or "sync_password_set" => "Added",
        "update" or "set" or "amend" or "books_begin" or "pin_change" or "sync_password_change" => "Changed",
        "delete" => "Deleted",
        "post" => "Posted",
        "void" => "Voided",
        "activate" or "pin_on" => "Turned on",
        "deactivate" or "pin_off" => "Turned off",
        "close" => "Closed",
        "reopen" => "Reopened",
        "complete" => "Done",
        "payment" => "Paid",
        "undo-payment" => "Unpaid",
        "receive" => "Received",
        "reject" => "Rejected",
        "pair" => "Connected",
        "revoke" => "Removed",
        _ => action,
    };

    private static (string Kind, string What) Describe(
        AuditEntry e, string name, Dictionary<string, string> after, Dictionary<long, string> accounts, Dictionary<long, string> groups)
    {
        string account = accounts.GetValueOrDefault(e.EntityId) ?? name;
        return e.Entity switch
        {
            "vouchers" => ("Entries", "Entry " + name),
            "accounts" => ("Accounts", "Account " + (accounts.GetValueOrDefault(e.EntityId) ?? name)),
            "account_groups" => ("Categories", "Category " + (groups.GetValueOrDefault(e.EntityId) ?? name)),
            "opening_balances" => ("Starting balances", "Starting balance: " + account),
            "fiscal_years" => ("Years", "Financial year " + (after.GetValueOrDefault("Label") ?? name)),
            "reminders" => ("Bills and reminders", "Reminder: " + name),
            "loans" => ("Bills and reminders", "Loan: " + name),
            "recurring_items" => ("Bills and reminders", "Repeating item: " + name),
            "credit_cards" => ("Bills and reminders", "Credit card: " + name),
            "card_statements" => ("Bills and reminders", "Card statement"),
            "budgets" => ("Budgets", "Budget: " + (after.GetValueOrDefault("Account") ?? after.GetValueOrDefault("Category") ?? account)),
            "settings" when e.Action.StartsWith("pin_", StringComparison.Ordinal) => ("Settings", "PIN lock"),
            "settings" when e.Action.StartsWith("sync_", StringComparison.Ordinal) => ("Settings", "Sync password"),
            "settings" => ("Settings", "Date the books begin"),
            "sync_inbox" => ("Phone", after.TryGetValue("Number", out string? posted) ? "Phone entry, posted as " + posted : "Phone entry"),
            "sync_devices" => ("Phone", "Phone: " + name),
            _ => ("Settings", e.Entity),
        };
    }

    private static Money? Total(string? json)
    {
        if (json is null)
        {
            return null;
        }

        using JsonDocument doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("Lines", out JsonElement lines)
            ? new Money(lines.EnumerateArray().Sum(l => l.GetProperty("Debit").GetInt64()))
            : null;
    }

    private static Dictionary<string, string> Read(string? json, Dictionary<long, string> accounts, Dictionary<long, string> groups)
    {
        var fields = new Dictionary<string, string>();
        if (json is null)
        {
            return fields;
        }

        using JsonDocument doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            fields["Date"] = Value("date", doc.RootElement, accounts, groups);
            return fields;
        }

        foreach (JsonProperty p in doc.RootElement.EnumerateObject())
        {
            string key = p.Name.ToLowerInvariant();
            if (key is "id" or "uuid" or "fiscalyearid" or "issystem" or "replacedbyid" || p.Value.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            string label = key switch
            {
                "accountid" or "categoryaccountid" => "Account",
                "groupid" => "Category",
                "cardid" => "Card",
                "emi" => "EMI",
                "fy" => "Financial year",
                "pinlock" => "PIN lock",
                "syncpassword" => "Sync password",
                "normalside" => "Balance side",
                "isactive" => "In use",
                "isclosed" => "Closed",
                "isdone" => "Done",
                "voidreason" => "Reason for voiding",
                _ => Words(p.Name),
            };
            string value = Value(key, p.Value, accounts, groups);
            if (value.Length > 0)
            {
                fields[label] = value;
            }
        }

        return fields;
    }

    private static string Value(string key, JsonElement v, Dictionary<long, string> accounts, Dictionary<long, string> groups)
    {
        switch (v.ValueKind)
        {
            case JsonValueKind.True:
                return "Yes";
            case JsonValueKind.False:
                return "No";
            case JsonValueKind.Number:
                long n = v.GetInt64();
                return key switch
                {
                    "amount" or "total" or "emi" => new Money(n).ToIndianString(),
                    "accountid" or "categoryaccountid" => accounts.GetValueOrDefault(n) ?? "#" + n,
                    "groupid" => groups.GetValueOrDefault(n) ?? "#" + n,
                    "normalside" => n == (long)Side.Dr ? "Debit" : "Credit",
                    _ => n.ToString(CultureInfo.InvariantCulture),
                };
            case JsonValueKind.String:
                string s = v.GetString()!;
                if (DateOnly.TryParseExact(s, DateInput.StorageFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date))
                {
                    return DateInput.ToDisplay(date);
                }

                return key switch
                {
                    "status" => s == "void" ? "Voided" : s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..],
                    "side" => s == "Dr" ? "Debit" : "Credit",
                    _ => s,
                };
            case JsonValueKind.Object when v.TryGetProperty("Paise", out JsonElement paise):
                return new Money(paise.GetInt64()).ToIndianString();
            case JsonValueKind.Array:
                return string.Join(", ", v.EnumerateArray().Select(line => Line(line, accounts)));
            default:
                return v.GetRawText();
        }
    }

    // A voucher line: money goes "to" the debited account and comes "from" the credited one.
    private static string Line(JsonElement line, Dictionary<long, string> accounts)
    {
        long id = line.GetProperty("AccountId").GetInt64();
        long debit = line.GetProperty("Debit").GetInt64();
        string account = accounts.GetValueOrDefault(id) ?? "#" + id;
        return debit != 0
            ? $"to {account} {new Money(debit).ToIndianString()}"
            : $"from {account} {new Money(line.GetProperty("Credit").GetInt64()).ToIndianString()}";
    }

    private static string Words(string name)
    {
        string spaced = string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) ? " " + char.ToLowerInvariant(c) : c.ToString()));
        return char.ToUpperInvariant(spaced[0]) + spaced[1..];
    }
}
