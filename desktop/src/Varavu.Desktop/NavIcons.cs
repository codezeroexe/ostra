using System.Collections.Generic;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Varavu.Desktop;

/// <summary>Flat line icons (24x24 grid, drawn as strokes) for the sidebar, keyed by page title.</summary>
public static class NavIcons
{
    private static readonly Dictionary<string, Geometry> Icons = new()
    {
        ["Dashboard"] = Geometry.Parse("M3,3 H11 V11 H3 Z M13,3 H21 V8 H13 Z M13,10 H21 V21 H13 Z M3,13 H11 V21 H3 Z"),
        ["New voucher"] = Geometry.Parse("M14,3 H6 A2,2 0 0 0 4,5 V19 A2,2 0 0 0 6,21 H18 A2,2 0 0 0 20,19 V9 Z M14,3 V9 H20 M12,12 V18 M9,15 H15"),
        ["Vouchers"] = Geometry.Parse("M8,6 H21 M8,12 H21 M8,18 H21 M3,6 H4 M3,12 H4 M3,18 H4"),
        ["Accounts"] = Geometry.Parse("M4,19.5 A2.5,2.5 0 0 1 6.5,17 H20 M6.5,2 H20 V22 H6.5 A2.5,2.5 0 0 1 4,19.5 V4.5 A2.5,2.5 0 0 1 6.5,2 Z"),
        ["Account groups"] = Geometry.Parse("M3,6 A2,2 0 0 1 5,4 H9 L11,6 H19 A2,2 0 0 1 21,8 V18 A2,2 0 0 1 19,20 H5 A2,2 0 0 1 3,18 Z"),
        ["Opening balances"] = Geometry.Parse("M5,22 V4 M5,4 H18 L16,8 L18,12 H5"),
        ["Year-end close"] = Geometry.Parse("M3,5 H21 V21 H3 Z M3,10 H21 M8,2 V6 M16,2 V6 M9,16 L11,18 L15,14"),
        ["Backup and restore"] = Geometry.Parse("M12,3 V15 M7,10 L12,15 L17,10 M4,21 H20"),
    };

    public static readonly FuncValueConverter<string?, Geometry?> ForTitle =
        new(title => title is not null && Icons.TryGetValue(title, out Geometry? g) ? g : null);
}
