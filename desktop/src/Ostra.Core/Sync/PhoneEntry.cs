using System.Globalization;
using System.Text.Json;
using Ostra.Core.Domain;

namespace Ostra.Core.Sync;

/// <summary>What a phone can send. Only spends and money received for now; transfers and notes are refused.</summary>
public enum PhoneEntryKind
{
    Expense,
    Income,
}

/// <summary>
/// One entry as the phone sent it: the body of <c>POST /v1/entries</c> (SPEC §3).
/// Account codes may be empty when the phone had no snapshot yet; they are filled in at review.
/// </summary>
public sealed record PhoneEntry(
    Guid Uuid,
    string DeviceId,
    string CreatedAt,
    PhoneEntryKind Kind,
    DateOnly Date,
    Money Amount,
    string AccountCode,
    string PaidFromCode,
    PaymentMode? Mode,
    string Reference,
    string Narration)
{
    /// <summary>The largest single amount the phone may send: ₹1 crore. Anything bigger is a typing slip.</summary>
    public static readonly Money MaxAmount = Money.FromRupees(1_00_00_000m);

    public const int MaxTextLength = 500;

    /// <summary>Reads an entry, or gives the reason it cannot be taken, worded for the phone's screen.</summary>
    public static bool TryParse(string json, out PhoneEntry? entry, out string reason)
    {
        entry = null;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                reason = "The entry is not in the expected format.";
                return false;
            }

            if (!root.TryGetProperty("schema_version", out JsonElement version) || version.ValueKind != JsonValueKind.Number || version.GetInt32() != 1)
            {
                reason = "This entry comes from a newer version of the phone app. Update Ostra on the computer.";
                return false;
            }

            if (!Guid.TryParse(Text(root, "uuid"), out Guid uuid))
            {
                reason = "The entry has no valid id.";
                return false;
            }

            PhoneEntryKind kind;
            switch (Text(root, "kind"))
            {
                case "expense":
                    kind = PhoneEntryKind.Expense;
                    break;
                case "income":
                    kind = PhoneEntryKind.Income;
                    break;
                case "transfer":
                case "note":
                    reason = "Transfers and notes from the phone are not supported yet.";
                    return false;
                default:
                    reason = "The entry has an unknown kind.";
                    return false;
            }

            if (!root.TryGetProperty("payload", out JsonElement payload) || payload.ValueKind != JsonValueKind.Object)
            {
                reason = "The entry has no details.";
                return false;
            }

            if (!DateOnly.TryParseExact(Text(payload, "date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date))
            {
                reason = "The entry has no valid date.";
                return false;
            }

            if (!payload.TryGetProperty("amount_paise", out JsonElement amountElement) || amountElement.ValueKind != JsonValueKind.Number
                || !amountElement.TryGetInt64(out long paise) || paise <= 0)
            {
                reason = "The amount must be more than zero.";
                return false;
            }

            var amount = new Money(paise);
            if (amount > MaxAmount)
            {
                reason = "The amount is over ₹1,00,00,000.00. Enter it on the computer.";
                return false;
            }

            PaymentMode? mode = null;
            string modeText = Text(payload, "payment_mode");
            if (modeText.Length > 0)
            {
                if (!Enum.TryParse(modeText, ignoreCase: true, out PaymentMode parsed) || !Enum.IsDefined(parsed) || modeText.Any(char.IsDigit))
                {
                    reason = "The payment mode is not one Ostra knows.";
                    return false;
                }

                mode = parsed;
            }

            string narration = Text(payload, "narration").Trim();
            string reference = Text(payload, "ref").Trim();
            if (narration.Length > MaxTextLength || reference.Length > MaxTextLength)
            {
                reason = "The note is too long.";
                return false;
            }

            entry = new PhoneEntry(
                uuid,
                Text(root, "device_id"),
                Text(root, "created_at"),
                kind,
                date,
                amount,
                Text(payload, "account_code").Trim(),
                Text(payload, "paid_from_code").Trim(),
                mode,
                reference,
                narration);
            reason = string.Empty;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            reason = "The entry is not in the expected format.";
            return false;
        }
    }

    private static string Text(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
}
