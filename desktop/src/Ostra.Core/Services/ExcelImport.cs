using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using Ostra.Core.Data;
using Ostra.Core.Domain;

namespace Ostra.Core.Services;

public enum ImportState
{
    Ready,
    Error,
    Imported,
}

/// <summary>One sheet row as shown in the preview. <see cref="Result"/> says what will happen to it.</summary>
public sealed record ImportRow(
    int Row,
    string Date,
    string Type,
    string Account,
    string Other,
    string Amount,
    string Mode,
    string Reference,
    string Narration,
    string Result,
    ImportState State)
{
    public bool IsReady => State == ImportState.Ready;

    public bool IsError => State == ImportState.Error;

    public bool IsImported => State == ImportState.Imported;
}

/// <summary>An entry that will be posted, and the hashes of the rows that make it up.</summary>
public sealed record ImportEntry(VoucherDraft Draft, IReadOnlyList<string> RowHashes);

public sealed record ImportPreview(IReadOnlyList<ImportRow> Rows, IReadOnlyList<ImportEntry> Entries)
{
    public int Errors => Rows.Count(r => r.State == ImportState.Error);

    public int Imported => Rows.Count(r => r.State == ImportState.Imported);
}

/// <summary>
/// Entries from an Excel sheet. A row is one debit and one credit; rows with the same date, type, narration
/// and reference become one entry. Rows already posted by an earlier import are recognised by their hash.
/// </summary>
public sealed class ExcelImport
{
    private static readonly string[] Headers =
        { "Date", "Type", "Account code", "Paid from/into code", "Amount", "Payment mode", "Reference", "Narration" };

    private static readonly (VoucherType Type, string Label)[] Types =
    {
        (VoucherType.PMT, "Money out"),
        (VoucherType.RCT, "Money in"),
        (VoucherType.CTR, "Transfer"),
        (VoucherType.JNL, "Adjustment"),
    };

    private static readonly (PaymentMode Mode, string Label)[] Modes =
    {
        (PaymentMode.Cash, "Cash"),
        (PaymentMode.Upi, "UPI"),
        (PaymentMode.Card, "Card"),
        (PaymentMode.Bank, "Bank"),
        (PaymentMode.Cheque, "Cheque"),
    };

    private readonly OstraDatabase _db;
    private readonly ChartOfAccounts _accounts;
    private readonly Vouchers _vouchers;

    public ExcelImport(OstraDatabase db, ChartOfAccounts accounts, Vouchers vouchers)
    {
        _db = db;
        _accounts = accounts;
        _vouchers = vouchers;
    }

    /// <summary>An empty sheet with the right headings, and a second sheet listing the account codes.</summary>
    public void WriteTemplate(string path)
    {
        using var book = new XLWorkbook();
        IXLWorksheet sheet = book.AddWorksheet("Entries");
        for (int i = 0; i < Headers.Length; i++)
        {
            sheet.Cell(1, i + 1).Value = Headers[i];
            sheet.Column(i + 1).Width = i == 7 ? 36 : 20;
        }

        sheet.Row(1).Style.Font.Bold = true;
        sheet.SheetView.FreezeRows(1);
        sheet.Column(1).Style.DateFormat.Format = "dd/mm/yyyy";
        sheet.Column(5).Style.NumberFormat.Format = "0.00";
        sheet.Range("B2:B1000").CreateDataValidation().List($"\"{string.Join(",", Types.Select(t => t.Label))}\"", true);
        sheet.Range("F2:F1000").CreateDataValidation().List($"\"{string.Join(",", Modes.Select(m => m.Label))}\"", true);

        IXLWorksheet codes = book.AddWorksheet("Accounts");
        codes.Cell(1, 1).Value = "Code";
        codes.Cell(1, 2).Value = "Account";
        codes.Row(1).Style.Font.Bold = true;
        int row = 2;
        foreach (Account a in _accounts.ListAccounts(includeInactive: false))
        {
            codes.Cell(row, 1).Value = a.Code;
            codes.Cell(row++, 2).Value = a.Name;
        }

        codes.Column(1).Width = 10;
        codes.Column(2).Width = 40;
        book.SaveAs(path);
    }

    /// <summary>Reads the first sheet and says what would happen to each row. Saves nothing.</summary>
    public ImportPreview Preview(Stream xlsx)
    {
        using XLWorkbook book = Open(xlsx);
        IXLWorksheet sheet = book.Worksheets.First();
        var columns = new int[Headers.Length];
        for (int i = 0; i < Headers.Length; i++)
        {
            columns[i] = sheet.Row(1).CellsUsed()
                .FirstOrDefault(c => string.Equals(c.GetString().Trim(), Headers[i], StringComparison.OrdinalIgnoreCase))
                ?.Address.ColumnNumber
                ?? throw new MasterDataException($"The first sheet has no \"{Headers[i]}\" column. Start from the template.");
        }

        var rows = new List<ImportRow>();
        var ready = new List<(int Index, VoucherDraft Draft, string Hash)>();
        var seen = new Dictionary<string, int>();
        int last = sheet.LastRowUsed()?.RowNumber() ?? 1;
        for (int number = 2; number <= last; number++)
        {
            IXLCell[] cells = columns.Select(c => sheet.Cell(number, c)).ToArray();
            string[] text = cells.Select(Text).ToArray();
            if (text.All(t => t.Length == 0))
            {
                continue;
            }

            string? problem = Read(cells, text, out VoucherDraft? draft, out string[] shown);
            var item = new ImportRow(number, shown[0], shown[1], text[2], text[3], shown[4], shown[5], text[6], text[7], problem ?? "Ready", ImportState.Error);
            if (problem is null && draft is not null)
            {
                // The same row twice in one sheet is two entries' worth of money, so the count is part of the hash.
                string key = string.Join("|", draft.Type, DateInput.ToStorage(draft.Date), text[2], text[3], shown[4], shown[5], text[6], text[7]);
                seen[key] = seen.GetValueOrDefault(key) + 1;
                string hash = Hash($"{key}|{seen[key]}");
                if (IsImported(hash, null))
                {
                    item = item with { Result = "Already imported, skipped", State = ImportState.Imported };
                }
                else
                {
                    item = item with { State = ImportState.Ready };
                    ready.Add((rows.Count, draft, hash));
                }
            }

            rows.Add(item);
        }

        var entries = new List<ImportEntry>();
        foreach (var group in ready.GroupBy(r => (r.Draft.Date, r.Draft.Type, r.Draft.Narration, Reference: rows[r.Index].Reference)))
        {
            List<DraftLine> lines = group.SelectMany(r => r.Draft.Lines)
                .GroupBy(l => (l.AccountId, IsDebit: !l.Debit.IsZero, l.PaymentMode, l.Reference))
                .Select(g => g.First() with
                {
                    Debit = g.Aggregate(Money.Zero, (sum, l) => sum + l.Debit),
                    Credit = g.Aggregate(Money.Zero, (sum, l) => sum + l.Credit),
                })
                .OrderBy(l => l.Debit.IsZero)
                .ToList();
            entries.Add(new ImportEntry(group.First().Draft with { Lines = lines }, group.Select(r => r.Hash).ToList()));

            if (group.Count() > 1)
            {
                foreach (var r in group)
                {
                    string others = string.Join(", ", group.Where(o => o.Index != r.Index).Select(o => rows[o.Index].Row));
                    rows[r.Index] = rows[r.Index] with { Result = $"Ready, one entry with row {others}" };
                }
            }
        }

        return new ImportPreview(rows, entries);
    }

    /// <summary>Posts every ready entry in one transaction: all of them, or none.</summary>
    public int Post(ImportPreview preview) => _db.InTransaction(tx =>
    {
        int posted = 0;
        foreach (ImportEntry entry in preview.Entries)
        {
            if (entry.RowHashes.Any(h => IsImported(h, tx)))
            {
                continue;
            }

            Voucher v = _vouchers.Post(entry.Draft, tx, allowSystemTypes: false);
            foreach (string hash in entry.RowHashes)
            {
                _db.Execute("INSERT INTO import_rows (hash, voucher_id) VALUES ($h, $v)", tx, ("$h", hash), ("$v", v.Id));
            }

            posted++;
        }

        return posted;
    });

    private static XLWorkbook Open(Stream xlsx)
    {
        try
        {
            return new XLWorkbook(xlsx);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new MasterDataException("That file is not an .xlsx workbook that can be read.");
        }
    }

    private static string Text(IXLCell cell) =>
        cell.DataType == XLDataType.DateTime
            ? DateInput.ToDisplay(DateOnly.FromDateTime(cell.GetDateTime()))
            : cell.Value.ToString(CultureInfo.InvariantCulture).Trim();

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private bool IsImported(string hash, SqliteTransaction? tx) =>
        _db.Scalar("SELECT 1 FROM import_rows WHERE hash = $h", tx, ("$h", hash)) is not null;

    /// <summary>Turns one row into a two-line draft. Returns what is wrong with it, or null.</summary>
    private string? Read(IXLCell[] cells, string[] text, out VoucherDraft? draft, out string[] shown)
    {
        draft = null;
        shown = (string[])text.Clone();
        bool hasAmount = TryAmount(cells[4], text[4], out Money amount);
        if (hasAmount)
        {
            shown[4] = amount.ToIndianString();
        }

        if (!DateInput.TryParse(text[0], _db.Clock.Today, out DateOnly date))
        {
            return text[0].Length == 0 ? "Enter a date" : $"{text[0]} is not a date";
        }

        shown[0] = DateInput.ToDisplay(date);

        var type = Types.FirstOrDefault(t => Same(t.Label, text[1]) || Same(t.Type.ToDb(), text[1]));
        if (type.Label is null)
        {
            return text[1].Length == 0 ? "Enter a type" : $"\"{text[1]}\" is not a type. Use Money out, Money in, Transfer or Adjustment";
        }

        shown[1] = type.Label;

        var ids = new long[2];
        for (int i = 0; i < 2; i++)
        {
            string code = text[2 + i];
            if (code.Length == 0)
            {
                return $"Enter the {Headers[2 + i].ToLowerInvariant()}";
            }

            Account? account = _accounts.FindAccountByCode(code);
            if (account is null)
            {
                return $"Account code {code} does not exist";
            }

            if (!account.IsActive)
            {
                return $"Account {code} is switched off";
            }

            ids[i] = account.Id;
        }

        if (ids[0] == ids[1])
        {
            return "Both account codes are the same";
        }

        if (!hasAmount)
        {
            return text[4].Length == 0 ? "Enter an amount" : $"{text[4]} is not an amount in rupees and paise";
        }

        if (amount.IsZero || amount.IsNegative)
        {
            return "The amount must be more than zero";
        }

        PaymentMode? mode = null;
        if (text[5].Length > 0)
        {
            var found = Modes.FirstOrDefault(m => Same(m.Label, text[5]));
            if (found.Label is null)
            {
                return $"\"{text[5]}\" is not a payment mode";
            }

            mode = found.Mode;
            shown[5] = found.Label;
        }

        // As on the entry screen: the mode and reference sit on the paid-from (or received-into) line.
        bool receipt = type.Type == VoucherType.RCT;
        string? reference = text[6].Length == 0 ? null : text[6];
        var item = receipt ? DraftLine.Cr(ids[0], amount) : DraftLine.Dr(ids[0], amount);
        var money = (receipt ? DraftLine.Dr(ids[1], amount, mode) : DraftLine.Cr(ids[1], amount, mode)) with { Reference = reference };
        draft = VoucherDraft.New(type.Type, date, text[7], receipt ? new[] { money, item } : new[] { item, money });

        IReadOnlyList<ValidationError> errors = _vouchers.Validate(draft);
        return errors.Count > 0 ? errors[0].Message.TrimEnd('.') : null;
    }

    private static bool TryAmount(IXLCell cell, string text, out Money amount)
    {
        if (cell.DataType != XLDataType.Number)
        {
            return Money.TryParse(text, out amount);
        }

        // Excel keeps numbers as doubles: accept only what is a whole number of paise.
        double paise = cell.GetDouble() * 100;
        bool whole = Math.Abs(paise) < 1e14 && Math.Abs(paise - Math.Round(paise)) < 1e-6;
        amount = whole ? new Money((long)Math.Round(paise)) : Money.Zero;
        return whole;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
