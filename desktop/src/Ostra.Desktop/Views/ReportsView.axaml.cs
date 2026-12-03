using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Ostra.Core.Export;
using Ostra.ViewModels;

namespace Ostra.Desktop.Views;

/// <summary>Draws the report as a table. Columns come from the report, so the table is built here rather than in XAML.</summary>
public partial class ReportsView : UserControl
{
    private ReportsViewModel? _vm;

    public ReportsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_vm is not null)
            {
                _vm.PropertyChanged -= OnVmChanged;
            }

            _vm = DataContext as ReportsViewModel;
            if (_vm is not null)
            {
                _vm.PropertyChanged += OnVmChanged;
            }

            Build();
        };
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ReportsViewModel.Document))
        {
            Build();
        }
    }

    private void Build()
    {
        StackPanel table = this.FindControl<StackPanel>("Table")!;
        table.Children.Clear();
        Grid.SetIsSharedSizeScope(table, true);
        if (_vm?.Document is not ReportDocument doc)
        {
            return;
        }

        table.Children.Add(Row(doc, doc.Columns.Select(c => new ReportCell(c.Header)).ToList(), RowStyle.Heading, header: true, null));
        foreach (ReportRow r in doc.Rows)
        {
            table.Children.Add(Row(doc, r.Cells, r.Style, header: false, r.AccountId is null && r.VoucherId is null ? null : r));
        }
    }

    private Control Row(ReportDocument doc, IReadOnlyList<ReportCell> cells, RowStyle style, bool header, ReportRow? link)
    {
        var grid = new Grid { MinHeight = header ? 32 : 30 };
        for (int c = 0; c < doc.Columns.Count; c++)
        {
            // Amounts, codes and dates are never cut short: they take the width of their longest value, and names get the rest.
            bool whole = doc.Columns[c].IsNumber || doc.Columns[c].Header is "Code" or "Date" or "Entry";
            grid.ColumnDefinitions.Add(whole
                ? new ColumnDefinition(GridLength.Auto) { SharedSizeGroup = "c" + c }
                : new ColumnDefinition(doc.Columns[c].Width, GridUnitType.Star));
            var text = new TextBlock
            {
                Text = c < cells.Count ? cells[c].Text : string.Empty,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Avalonia.Thickness(6, 0),
                // Names wrap rather than being cut off; amounts, codes and dates sit in columns as wide as they need.
                TextWrapping = whole ? TextWrapping.NoWrap : TextWrapping.Wrap,
                HorizontalAlignment = doc.Columns[c].IsNumber ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                FontWeight = style == RowStyle.Normal ? FontWeight.Normal : FontWeight.SemiBold,
            };
            if (header)
            {
                text.Classes.Add("caption");
            }

            if (doc.Columns[c].IsNumber)
            {
                text.Classes.Add("amount");
                text.FontSize = 12;
            }
            if (!whole)
            {
                ToolTip.SetTip(text, text.Text);
            }

            Grid.SetColumn(text, c);
            grid.Children.Add(text);
        }

        var border = new Border
        {
            Child = grid,
            CornerRadius = new Avalonia.CornerRadius(6),
            BorderThickness = style == RowStyle.Total || header ? new Avalonia.Thickness(0, header ? 0 : 1, 0, header ? 1 : 0) : default,
            Background = Brushes.Transparent,
        };
        border.Bind(Border.BorderBrushProperty, border.GetResourceObservable("VaDivider"));
        if (link is not null)
        {
            border.Cursor = new Cursor(StandardCursorType.Hand);
            ToolTip.SetTip(border, link.VoucherId is null ? "Open this account's ledger" : "Open this entry");
            border.PointerEntered += (_, _) => border.Bind(Border.BackgroundProperty, border.GetResourceObservable("VaHover"));
            border.PointerExited += (_, _) => border.Background = Brushes.Transparent;
            border.PointerReleased += (_, _) => _vm?.Open(link);

            // The same row by keyboard: Tab to it, then Enter or Space.
            border.Focusable = true;
            Avalonia.Automation.AutomationProperties.SetName(border, string.Join(", ", cells.Select(c => c.Text).Where(t => t.Length > 0)));
            border.FocusAdorner = new Avalonia.Controls.Templates.FuncTemplate<Control>(() =>
            {
                var ring = new Border { BorderThickness = new Avalonia.Thickness(2), CornerRadius = new Avalonia.CornerRadius(6) };
                ring.Bind(Border.BorderBrushProperty, ring.GetResourceObservable("VaAccent"));
                return ring;
            });
            border.KeyDown += (_, e) =>
            {
                if (e.Key is Key.Enter or Key.Space)
                {
                    e.Handled = true;
                    _vm?.Open(link);
                }
            };
        }

        return border;
    }

    private void ExportExcel(object? sender, RoutedEventArgs e) => Save(".xlsx", "Excel workbook", "*.xlsx");

    private void ExportPdf(object? sender, RoutedEventArgs e) => Save(".pdf", "PDF", "*.pdf");

    private async void Save(string extension, string kind, string pattern)
    {
        if (_vm is null || TopLevel.GetTopLevel(this)?.StorageProvider is not IStorageProvider storage)
        {
            return;
        }

        IStorageFile? file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export report",
            SuggestedFileName = _vm.SuggestFileName(extension),
            DefaultExtension = extension.TrimStart('.'),
            FileTypeChoices = new[] { new FilePickerFileType(kind) { Patterns = new[] { pattern } } },
        });
        if (file?.TryGetLocalPath() is string path)
        {
            if (!path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            {
                path += extension;
            }

            _vm.ExportCommand.Execute(path);
        }
    }
}
