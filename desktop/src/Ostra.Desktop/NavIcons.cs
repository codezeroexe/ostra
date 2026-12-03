using System.Collections.Generic;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Ostra.Desktop;

/// <summary>Flat line icons (24x24 grid, drawn as strokes) for the sidebar, keyed by page title.</summary>
public static class NavIcons
{
    private static readonly Dictionary<string, Geometry> Icons = new()
    {
        ["Dashboard"] = Geometry.Parse("M5,3.5 H9 A1.5,1.5 0 0 1 10.5,5 V9 A1.5,1.5 0 0 1 9,10.5 H5 A1.5,1.5 0 0 1 3.5,9 V5 A1.5,1.5 0 0 1 5,3.5 Z M15,3.5 H19 A1.5,1.5 0 0 1 20.5,5 V9 A1.5,1.5 0 0 1 19,10.5 H15 A1.5,1.5 0 0 1 13.5,9 V5 A1.5,1.5 0 0 1 15,3.5 Z M5,13.5 H9 A1.5,1.5 0 0 1 10.5,15 V19 A1.5,1.5 0 0 1 9,20.5 H5 A1.5,1.5 0 0 1 3.5,19 V15 A1.5,1.5 0 0 1 5,13.5 Z M15,13.5 H19 A1.5,1.5 0 0 1 20.5,15 V19 A1.5,1.5 0 0 1 19,20.5 H15 A1.5,1.5 0 0 1 13.5,19 V15 A1.5,1.5 0 0 1 15,13.5 Z"),
        ["New entry"] = Geometry.Parse("M13,3.5 H7 A2.5,2.5 0 0 0 4.5,6 V18 A2.5,2.5 0 0 0 7,20.5 H17 A2.5,2.5 0 0 0 19.5,18 V10 Z M13,3.5 V8 A2,2 0 0 0 15,10 H19.5 M12,12.5 V17 M9.75,14.75 H14.25"),
        ["Entries"] = Geometry.Parse("M9,7 H20 M9,12 H20 M9,17 H20 M4.5,7 H5 M4.5,12 H5 M4.5,17 H5"),
        ["Reports"] = Geometry.Parse("M6.5,3.5 H17.5 A2,2 0 0 1 19.5,5.5 V18.5 A2,2 0 0 1 17.5,20.5 H6.5 A2,2 0 0 1 4.5,18.5 V5.5 A2,2 0 0 1 6.5,3.5 Z M8.5,16.5 V13 M12,16.5 V9 M15.5,16.5 V11"),
        ["Bills and reminders"] = Geometry.Parse("M6.5,16.5 V11 A5.5,5.5 0 0 1 17.5,11 V16.5 L19,18 H5 Z M10,20.5 H14"),
        ["Budgets"] = Geometry.Parse("M12,3.5 A8.5,8.5 0 1 0 20.5,12 H12 Z M15,3.9 A8.5,8.5 0 0 1 20.1,9 H15 Z"),
        ["Accounts"] = Geometry.Parse("M6.5,3.5 H18 A1.5,1.5 0 0 1 19.5,5 V19 A1.5,1.5 0 0 1 18,20.5 H6.5 A2,2 0 0 1 4.5,18.5 V5.5 A2,2 0 0 1 6.5,3.5 Z M8.5,3.5 V20.5 M12,8 H16"),
        ["Categories"] = Geometry.Parse("M4.5,7 A2,2 0 0 1 6.5,5 H9.8 A2,2 0 0 1 11.2,5.6 L12.5,7 H17.5 A2,2 0 0 1 19.5,9 V16.5 A2,2 0 0 1 17.5,18.5 H6.5 A2,2 0 0 1 4.5,16.5 Z"),
        ["Starting balances"] = Geometry.Parse("M6,20.5 V4 M6,4.5 H17.5 A0.8,0.8 0 0 1 18.2,5.7 L16.2,8.5 L18.2,11.3 A0.8,0.8 0 0 1 17.5,12.5 H6"),
        ["Close the year"] = Geometry.Parse("M6.5,5 H17.5 A2,2 0 0 1 19.5,7 V17.5 A2,2 0 0 1 17.5,19.5 H6.5 A2,2 0 0 1 4.5,17.5 V7 A2,2 0 0 1 6.5,5 Z M4.5,10 H19.5 M8.5,3 V6.5 M15.5,3 V6.5 M9.5,14.5 L11.2,16.2 L14.7,12.7"),
        ["Audit trail"] = Geometry.Parse("M5,9.5 A8,8 0 1 1 4.5,13.5 M5,4.5 V9.5 H10 M12.5,8.5 V13 L15.5,15"),
        ["Phone inbox"] = Geometry.Parse("M8,3.5 H16 A2,2 0 0 1 18,5.5 V18.5 A2,2 0 0 1 16,20.5 H8 A2,2 0 0 1 6,18.5 V5.5 A2,2 0 0 1 8,3.5 Z M10.5,17.5 H13.5"),
        ["PIN lock"] = Geometry.Parse("M7,10.5 H17 A2,2 0 0 1 19,12.5 V18 A2,2 0 0 1 17,20 H7 A2,2 0 0 1 5,18 V12.5 A2,2 0 0 1 7,10.5 Z M8,10.5 V8 A4,4 0 0 1 16,8 V10.5"),
        ["Backup and restore"] = Geometry.Parse("M12,4 V14.5 M7.8,10.5 L12,14.7 L16.2,10.5 M5,15.5 V17.5 A2,2 0 0 0 7,19.5 H17 A2,2 0 0 0 19,17.5 V15.5"),
    };

    /// <summary>The Ostra mark on a 64x64 grid: an open ring resting on a base line. Stroke 4.5, round caps and joins.</summary>
    public static readonly Geometry Mark = Geometry.Parse("M18,44 A19,19 0 1 1 46,44 M20,54 L44,54");

    // Empty-state icons (24 grid), as drawn in the mock-ups.
    public static readonly Geometry EmptyList = Geometry.Parse("M5,6 H19 M5,12 H19 M5,18 H14");
    public static readonly Geometry EmptyPhone = Geometry.Parse("M8,3 H16 V21 H8 Z M11,18 H13");
    public static readonly Geometry EmptySearch = Geometry.Parse("M11,18 A7,7 0 1 0 11,4 A7,7 0 0 0 11,18 Z M20,20 L16,16");
    public static readonly Geometry EmptyChart = Geometry.Parse("M4,20 H20 M7,16 V11 M12,16 V6 M17,16 V8");
    public static readonly Geometry EmptyBell = Geometry.Parse("M6,16 V11 A6,6 0 0 1 18,11 V16 L20,18 H4 Z M10,21 H14");
    public static readonly Geometry EmptyTick = Geometry.Parse("M4,12 L9,17 L20,6");
    public static readonly Geometry EmptyBook = Geometry.Parse("M5,4 H19 V20 H5 Z M9,4 V20");
    public static readonly Geometry FirstRun = Geometry.Parse("M5,4 H19 V20 H5 Z M8,9 H16 M8,13 H16 M8,17 H12");

    // Column-title icons (24 grid, same thin stroke as the sidebar).
    public static readonly Geometry HeaderDate = Geometry.Parse("M6.5,5 H17.5 A2,2 0 0 1 19.5,7 V17.5 A2,2 0 0 1 17.5,19.5 H6.5 A2,2 0 0 1 4.5,17.5 V7 A2,2 0 0 1 6.5,5 Z M4.5,10 H19.5 M8.5,3 V6.5 M15.5,3 V6.5");
    public static readonly Geometry HeaderVoucher = Geometry.Parse("M9.5,4.5 L8,19.5 M16,4.5 L14.5,19.5 M5,9 H19.5 M4.5,15 H19");
    public static readonly Geometry HeaderDetails = Geometry.Parse("M4.5,7 H19.5 M4.5,12 H19.5 M4.5,17 H13");
    public static readonly Geometry HeaderMethod = Geometry.Parse("M6,5.5 H18 A2,2 0 0 1 20,7.5 V16.5 A2,2 0 0 1 18,18.5 H6 A2,2 0 0 1 4,16.5 V7.5 A2,2 0 0 1 6,5.5 Z M4,10 H20 M7.5,14.5 H10.5");
    public static readonly Geometry HeaderAmount = Geometry.Parse("M7,5.5 H17 M7,10 H17 M7,5.5 H10.5 A4,4 0 0 1 10.5,13.5 H7 L16,19.5");

    public static readonly Geometry NatureAsset = Geometry.Parse("M4.5,8 A2,2 0 0 1 6.5,6 H17.5 A2,2 0 0 1 19.5,8 V16.5 A2,2 0 0 1 17.5,18.5 H6.5 A2,2 0 0 1 4.5,16.5 Z M4.5,9.5 H19.5 M15,13.5 H16.5");
    public static readonly Geometry NatureLiability = Geometry.Parse("M12,4.5 V15 M7.5,11 L12,15.5 L16.5,11 M5,19.5 H19");
    public static readonly Geometry NatureEquity = Geometry.Parse("M12,4.5 L19.5,8.5 L12,12.5 L4.5,8.5 Z M4.5,12 L12,16 L19.5,12 M4.5,15.5 L12,19.5 L19.5,15.5");
    public static readonly Geometry NatureIncome = Geometry.Parse("M12,19.5 V6 M7.5,10.5 L12,6 L16.5,10.5 M5,4.5 H19");
    public static readonly Geometry NatureExpense = Geometry.Parse("M12,4.5 V18 M7.5,13.5 L12,18 L16.5,13.5 M5,19.5 H19");
    public static readonly FuncValueConverter<string?, Geometry?> ForNature =
        new(n => n switch { "asset" => NatureAsset, "liability" => NatureLiability, "equity" => NatureEquity, "income" => NatureIncome, "expense" => NatureExpense, _ => SectionFolder });
    public static readonly Geometry RowMenu = Geometry.Parse("M6,12 H6.01 M12,12 H12.01 M18,12 H18.01");
    public static readonly Geometry RowPlus = Geometry.Parse("M12,5 V19 M5,12 H19");
    public static readonly Geometry RowCheck = Geometry.Parse("M5,12.5 L10,17.5 L19,7");
    public static readonly Geometry Warning = Geometry.Parse("M12,4.5 L20.5,19 H3.5 Z M12,10 V14 M12,16.6 H12.01");
    public static readonly Geometry HeaderTrash = Geometry.Parse("M5,7 H19 M10,4.5 H14 M6.5,7 L7.5,19 H16.5 L17.5,7 M10.5,10.5 V15.5 M13.5,10.5 V15.5");
    public static readonly Geometry HeaderPower = Geometry.Parse("M12,4 V11 M7.2,7.2 A7.5,7.5 0 1 0 16.8,7.2");

    public static readonly Geometry SectionFolder = Geometry.Parse("M4.5,7 A2,2 0 0 1 6.5,5 H9.8 A2,2 0 0 1 11.2,5.6 L12.5,7 H17.5 A2,2 0 0 1 19.5,9 V16.5 A2,2 0 0 1 17.5,18.5 H6.5 A2,2 0 0 1 4.5,16.5 Z");
    public static readonly Geometry HeaderStatus = Geometry.Parse("M12,20.5 A8.5,8.5 0 1 0 12,3.5 A8.5,8.5 0 0 0 12,20.5 Z M8.5,12.2 L11,14.7 L15.7,9.6");
    public static readonly Geometry SectionBars = Geometry.Parse("M6,19.5 V12 M12,19.5 V5 M18,19.5 V9.5");
    public static readonly Geometry SectionHBars = Geometry.Parse("M4.5,6.5 H17 M4.5,12 H12.5 M4.5,17.5 H15");
    public static readonly Geometry SectionPie = Geometry.Parse("M12,3.5 V12 H20.5 M12,3.5 A8.5,8.5 0 1 0 20.5,12 A8.5,8.5 0 0 0 12,3.5 Z");
    public static readonly Geometry SectionRecent = Geometry.Parse("M12,6.5 V12 L15.5,14 M12,20.5 A8.5,8.5 0 1 0 12,3.5 A8.5,8.5 0 0 0 12,20.5 Z");

    private static readonly Dictionary<string, Geometry> KpiIcons = new()
    {
        ["Cash and bank"] = HeaderMethod,
        ["Income"] = Geometry.Parse("M17,7 L7,17 M7,8.5 V17 H15.5"),
        ["Expenses"] = Geometry.Parse("M7,17 L17,7 M8.5,7 H17 V15.5"),
        ["Surplus"] = Geometry.Parse("M12,4.5 V19.5 M5,8 H19 M5,8 L3,13 A3,2 0 0 0 7,13 Z M19,8 L17,13 A3,2 0 0 0 21,13 Z"),
        ["Deficit"] = Geometry.Parse("M12,4.5 V19.5 M5,8 H19 M5,8 L3,13 A3,2 0 0 0 7,13 Z M19,8 L17,13 A3,2 0 0 0 21,13 Z"),
    };

    public static readonly FuncValueConverter<string?, Geometry?> ForKpi =
        new(label => label is not null && KpiIcons.TryGetValue(label, out Geometry? g) ? g : null);

    public static readonly Geometry Gear = Geometry.Parse("M12,15 A3,3 0 1 0 12,9 A3,3 0 1 0 12,15 Z M10.3,3.5 H13.7 L14.2,6 L15.9,7 L18.3,6.2 L20,9.1 L18.1,10.8 V13.2 L20,14.9 L18.3,17.8 L15.9,17 L14.2,18 L13.7,20.5 H10.3 L9.8,18 L8.1,17 L5.7,17.8 L4,14.9 L5.9,13.2 V10.8 L4,9.1 L5.7,6.2 L8.1,7 L9.8,6 Z");
    public static readonly Geometry Sun = Geometry.Parse("M12,16 A4,4 0 1 0 12,8 A4,4 0 1 0 12,16 Z M12,3 V5 M12,19 V21 M3,12 H5 M19,12 H21 M5.6,5.6 L7,7 M17,17 L18.4,18.4 M18.4,5.6 L17,7 M7,17 L5.6,18.4");
    public static readonly Geometry Moon = Geometry.Parse("M19.5,14.5 A8,8 0 0 1 9.5,4.5 A8,8 0 1 0 19.5,14.5 Z");
    public static Geometry PageDashboard => Icons["Dashboard"];
    public static Geometry PageNewEntry => Icons["New entry"];
    public static Geometry PageEntries => Icons["Entries"];
    public static Geometry PageAccounts => Icons["Accounts"];
    public static Geometry PageReports => Icons["Reports"];
    public static Geometry PageBills => Icons["Bills and reminders"];
    public static Geometry PageBudgets => Icons["Budgets"];
    public static Geometry PageCategories => Icons["Categories"];
    public static Geometry PageStarting => Icons["Starting balances"];
    public static Geometry PageClose => Icons["Close the year"];
    public static Geometry PageAudit => Icons["Audit trail"];
    public static Geometry PagePhone => Icons["Phone inbox"];
    public static Geometry PagePin => Icons["PIN lock"];
    public static Geometry PageBackup => Icons["Backup and restore"];

    public static readonly FuncValueConverter<string?, Geometry?> ForTitle =
        new(title => title is not null && Icons.TryGetValue(title, out Geometry? g) ? g : null);
}
