using System.Globalization;
using ClosedXML.Excel;
using Ostra.Core.Domain;

namespace Ostra.Core.Services;

/// <summary>One row of a GL accounts sheet and what adding it would do.</summary>
public sealed record AccountImportRow(int Row, string Code, string Name, string Category, string Inside, string Result, bool IsReady, bool IsSkipped);

/// <summary>What a GL accounts sheet would add, row by row. Nothing is saved until <see cref="AccountImport.Post"/>.</summary>
public sealed record AccountImportPreview(IReadOnlyList<AccountImportRow> Rows)
{
    public int Ready => Rows.Count(r => r.IsReady);

    public int Skipped => Rows.Count(r => r.IsSkipped);

    public int Errors => Rows.Count(r => !r.IsReady && !r.IsSkipped);

    public IEnumerable<AccountImportRow> NewCategories => Rows.Where(r => r.IsReady && r.Inside.Length > 0);
}

/// <summary>
/// A GL (general ledger) account template: a workbook pre-filled with common household accounts that are
/// not in the books yet, which can be trimmed or added to and then read back to add many accounts at once.
/// A row names an account and its category; a category that does not exist yet is created inside the
/// category named in "Inside category". Rows whose code is already in the books with the same name are skipped,
/// so the same sheet can be imported twice.
/// </summary>
public sealed class AccountImport
{
    private static readonly string[] Headers = { "Code", "Account name", "Category", "Inside category" };

    /// <summary>Common accounts for an Indian household that the starter chart leaves out, by category.</summary>
    public static readonly IReadOnlyList<(string Code, string Name, string Category, string Inside)> Suggestions = new[]
    {
        ("1102", "Current account", "Cash and bank", ""),
        ("1103", "Second savings account", "Cash and bank", ""),
        ("1204", "Shares", "Investments", ""),
        ("1205", "Gold", "Investments", ""),
        ("1206", "NPS", "Investments", ""),
        ("1207", "Recurring deposits", "Investments", ""),
        ("1302", "Security deposits paid", "Loans given and advances", ""),
        ("2002", "Car loan", "Loans taken", ""),
        ("2003", "Personal loan", "Loans taken", ""),
        ("2004", "Gold loan", "Loans taken", ""),
        ("4103", "Rent received", "Other income", ""),
        ("4104", "Capital gains", "Other income", ""),
        ("4105", "Gifts received", "Other income", ""),
        ("5103", "Domestic help", "Household", ""),
        ("5104", "Clothing", "Household", ""),
        ("5105", "Repairs and maintenance", "Household", ""),
        ("5204", "Cooking gas", "Utilities", ""),
        ("5205", "TV and subscriptions", "Utilities", ""),
        ("5302", "Vehicle servicing", "Transport", ""),
        ("5303", "Taxi, auto and bus", "Transport", ""),
        ("5304", "Vehicle insurance", "Transport", ""),
        ("5403", "Medicines", "Health", ""),
        ("5404", "Doctor and tests", "Health", ""),
        ("5601", "Rent paid", "Housing", "Expenses"),
        ("5602", "Property tax", "Housing", "Expenses"),
        ("5603", "Society maintenance", "Housing", "Expenses"),
        ("5701", "School and college fees", "Education", "Expenses"),
        ("5702", "Books and tuition", "Education", "Expenses"),
        ("5801", "Income tax", "Taxes", "Expenses"),
        ("5902", "Gifts and donations", "Other expenses", ""),
        ("5903", "Travel and holidays", "Other expenses", ""),
        ("5904", "Eating out and entertainment", "Other expenses", ""),
    };

    private readonly ChartOfAccounts _accounts;

    public AccountImport(ChartOfAccounts accounts)
    {
        _accounts = accounts;
    }

    /// <summary>
    /// Saves the template: the suggested accounts not already in the books on the first sheet, ready to trim,
    /// and the categories that exist now on a second sheet, for reference.
    /// </summary>
    public void WriteTemplate(string path)
    {
        using var book = new XLWorkbook();
        IXLWorksheet sheet = book.AddWorksheet("GL accounts");
        for (int i = 0; i < Headers.Length; i++)
        {
            sheet.Cell(1, i + 1).Value = Headers[i];
            sheet.Column(i + 1).Width = i == 0 ? 10 : 32;
        }

        sheet.Row(1).Style.Font.Bold = true;
        sheet.SheetView.FreezeRows(1);
        sheet.Column(1).Style.NumberFormat.Format = "@";

        var codes = _accounts.ListAccounts().Select(a => a.Code).ToHashSet(StringComparer.Ordinal);
        int row = 2;
        foreach (var s in Suggestions.Where(s => !codes.Contains(s.Code)))
        {
            sheet.Cell(row, 1).Value = s.Code;
            sheet.Cell(row, 2).Value = s.Name;
            sheet.Cell(row, 3).Value = s.Category;
            sheet.Cell(row, 4).Value = s.Inside;
            row++;
        }

        IXLWorksheet help = book.AddWorksheet("How to use");
        string[] lines =
        {
            "Each row on the first sheet adds one GL account (a ledger account, such as Groceries or Home loan).",
            "Delete the rows you do not want, change names freely, and add your own rows.",
            "Category: the category the account goes in. It must exist, or be new with \"Inside category\" filled in.",
            "Inside category: only for a new category. Name the existing category it goes inside, such as Expenses.",
            "Code: optional. Leave it empty and Ostra picks the next free code in the category.",
            "Then, in Ostra, open Accounts and choose Add from file. Rows already in your books are skipped.",
        };
        for (int i = 0; i < lines.Length; i++)
        {
            help.Cell(i + 1, 1).Value = lines[i];
        }

        help.Column(1).Width = 110;

        IXLWorksheet cats = book.AddWorksheet("Categories now");
        cats.Cell(1, 1).Value = "Category";
        cats.Cell(1, 2).Value = "Kind";
        cats.Row(1).Style.Font.Bold = true;
        row = 2;
        foreach (AccountGroup g in _accounts.ListGroups())
        {
            cats.Cell(row, 1).Value = g.Name;
            cats.Cell(row++, 2).Value = g.Nature.ToDb();
        }

        cats.Column(1).Width = 32;
        cats.Column(2).Width = 12;
        book.SaveAs(path);
    }

    /// <summary>Reads the first sheet and says what each row would do. Saves nothing.</summary>
    public AccountImportPreview Preview(Stream xlsx)
    {
        XLWorkbook book;
        try
        {
            book = new XLWorkbook(xlsx);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new MasterDataException("That file is not an .xlsx workbook that can be read.");
        }

        using (book)
        {
            IXLWorksheet sheet = book.Worksheets.First();
            var columns = new int[Headers.Length];
            for (int i = 0; i < Headers.Length; i++)
            {
                columns[i] = sheet.Row(1).CellsUsed()
                    .FirstOrDefault(c => string.Equals(c.GetString().Trim(), Headers[i], StringComparison.OrdinalIgnoreCase))
                    ?.Address.ColumnNumber ?? 0;
                if (columns[i] == 0 && i < 3)
                {
                    throw new MasterDataException($"The first sheet has no \"{Headers[i]}\" column. Start from the GL template.");
                }
            }

            var input = new List<(int Row, string Code, string Name, string Category, string Inside)>();
            int last = sheet.LastRowUsed()?.RowNumber() ?? 1;
            for (int number = 2; number <= last; number++)
            {
                string[] text = columns.Select(c => c == 0 ? string.Empty : sheet.Cell(number, c).Value.ToString(CultureInfo.InvariantCulture).Trim()).ToArray();
                if (text.All(t => t.Length == 0))
                {
                    continue;
                }

                input.Add((number, text[0], text[1], text[2], text[3]));
            }

            return Plan(input);
        }
    }

    /// <summary>Adds every ready row in one go: all of them, or none if anything fails. Returns how many accounts were added.</summary>
    public int Post(AccountImportPreview preview)
    {
        var groups = _accounts.ListGroups().ToList();
        return _accounts.InTransaction(tx =>
        {
            int added = 0;
            foreach (AccountImportRow row in preview.Rows.Where(r => r.IsReady))
            {
                AccountGroup? group = Find(groups, row.Category);
                if (group is null)
                {
                    AccountGroup parent = Find(groups, row.Inside) ?? throw new MasterDataException($"Row {row.Row}: there is no category called {row.Inside}.");
                    group = _accounts.CreateGroup(tx, row.Category, parent.Id);
                    groups.Add(group);
                }

                if (_accounts.FindAccountByCode(row.Code, tx) is not null)
                {
                    throw new MasterDataException($"Row {row.Row}: code {row.Code} was taken since the sheet was read. Choose the file again.");
                }

                _accounts.CreateAccount(tx, row.Code, row.Name, group.Id);
                added++;
            }

            return added;
        });
    }

    private AccountImportPreview Plan(IReadOnlyList<(int Row, string Code, string Name, string Category, string Inside)> input)
    {
        var groups = _accounts.ListGroups();
        var accounts = _accounts.ListAccounts();
        var byCode = accounts.ToDictionary(a => a.Code, StringComparer.Ordinal);
        var taken = accounts.Select(a => a.Code).ToHashSet(StringComparer.Ordinal);
        var names = accounts.Select(a => (a.GroupId, a.Name.ToUpperInvariant())).ToHashSet();
        var newGroups = new Dictionary<string, GroupNature>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<AccountImportRow>();

        foreach (var r in input)
        {
            AccountImportRow Error(string why) => new(r.Row, r.Code, r.Name, r.Category, r.Inside, why, false, false);

            if (r.Name.Length == 0)
            {
                rows.Add(Error("Enter an account name."));
                continue;
            }

            if (r.Category.Length == 0)
            {
                rows.Add(Error("Enter the category it goes in."));
                continue;
            }

            if (r.Code.Length > 0 && byCode.TryGetValue(r.Code, out Account? existing))
            {
                rows.Add(string.Equals(existing.Name, r.Name, StringComparison.OrdinalIgnoreCase)
                    ? new AccountImportRow(r.Row, r.Code, r.Name, r.Category, r.Inside, "Already in your books, skipped", false, true)
                    : Error($"Code {r.Code} is already used by {existing.Name}. Change the code or leave it empty."));
                continue;
            }

            AccountGroup? group = Find(groups, r.Category);
            GroupNature nature;
            string inside = string.Empty;
            if (group is not null)
            {
                nature = group.Nature;
                if (names.Contains((group.Id, r.Name.ToUpperInvariant())) && r.Code.Length == 0)
                {
                    rows.Add(new AccountImportRow(r.Row, r.Code, r.Name, r.Category, r.Inside, "Already in your books, skipped", false, true));
                    continue;
                }
            }
            else if (newGroups.TryGetValue(r.Category, out GroupNature planned))
            {
                nature = planned;
            }
            else
            {
                AccountGroup? parent = r.Inside.Length == 0 ? null : Find(groups, r.Inside);
                if (parent is null)
                {
                    rows.Add(Error(r.Inside.Length == 0
                        ? $"There is no category called {r.Category}. To make it, put the category it goes inside (such as Expenses) in \"Inside category\"."
                        : $"There is no category called {r.Inside} to put {r.Category} inside."));
                    continue;
                }

                nature = parent.Nature;
                newGroups[r.Category] = nature;
                inside = parent.Name;
            }

            string code = r.Code;
            if (code.Length == 0)
            {
                code = NextCode(nature, group, taken);
            }
            else if (code.Length > 20)
            {
                rows.Add(Error("Use a code of 20 characters or fewer."));
                continue;
            }

            if (!taken.Add(code))
            {
                rows.Add(Error($"Code {code} is used twice in this sheet."));
                continue;
            }

            string result = inside.Length > 0 ? $"Ready, with the new category {r.Category} inside {inside}" : "Ready";
            if (r.Code.Length == 0)
            {
                result += $", code {code}";
            }

            rows.Add(new AccountImportRow(r.Row, code, r.Name, r.Category, inside, result, true, false));
        }

        return new AccountImportPreview(rows);
    }

    /// <summary>The next free code: after the category's highest code, or anywhere in the kind's 1xxx–5xxx range.</summary>
    private string NextCode(GroupNature nature, AccountGroup? group, HashSet<string> taken)
    {
        long start = ChartOfAccounts.NatureRangeStart(nature);
        if (group is not null && long.TryParse(_accounts.NextFreeCode(group.Id), NumberStyles.None, CultureInfo.InvariantCulture, out long suggested))
        {
            start = suggested;
        }

        for (long candidate = start; candidate < start + 9000; candidate++)
        {
            string code = candidate.ToString(CultureInfo.InvariantCulture);
            if (!taken.Contains(code))
            {
                return code;
            }
        }

        return start.ToString(CultureInfo.InvariantCulture);
    }

    private static AccountGroup? Find(IEnumerable<AccountGroup> groups, string name) =>
        groups.FirstOrDefault(g => string.Equals(g.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
}
