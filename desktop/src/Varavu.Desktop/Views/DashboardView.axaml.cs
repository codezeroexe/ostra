using System.ComponentModel;
using System.Globalization;
using System.Linq;
using Avalonia.Controls;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;
using Varavu.ViewModels;

namespace Varavu.Desktop.Views;

public partial class DashboardView : UserControl
{
    // Colours come from the theme (Va* keys), so the charts follow light and dark.
    private SKColor Tone(string key, string fallback)
    {
        if (this.TryFindResource(key, ActualThemeVariant, out object? found) && found is Avalonia.Media.ISolidColorBrush brush)
        {
            var c = brush.Color;
            return new SKColor(c.R, c.G, c.B, c.A);
        }

        return SKColor.Parse(fallback);
    }

    private DashboardViewModel? _vm;

    public DashboardView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach();
        ActualThemeVariantChanged += (_, _) => Rebuild();
    }

    private void Attach()
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnChanged;
        }

        _vm = DataContext as DashboardViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnChanged;
            Rebuild();
        }
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DashboardViewModel.Months) or nameof(DashboardViewModel.TopExpenses))
        {
            Rebuild();
        }
    }

    private void Rebuild()
    {
        if (_vm is null)
        {
            return;
        }

        SKColor income = Tone("VaPositiveFill", "0B9B5A");
        SKColor expense = Tone("VaSeries2", "5B6FA3");
        SKColor ink = Tone("VaText", "131315");
        SKColor muted = Tone("VaMuted", "68686A");
        SKColor grid = Tone("VaDivider", "EEEEF0");

        MonthlyChart.Series = new ISeries[]
        {
            new ColumnSeries<decimal>
            {
                Name = "Income",
                Values = _vm.Months.Select(m => m.Income).ToArray(),
                Fill = new SolidColorPaint(income),
                MaxBarWidth = 16,
                Padding = 2,
            },
            new ColumnSeries<decimal>
            {
                Name = "Expenses",
                Values = _vm.Months.Select(m => m.Expense).ToArray(),
                Fill = new SolidColorPaint(expense),
                MaxBarWidth = 16,
                Padding = 2,
            },
        };
        MonthlyChart.XAxes = new[] { LabelAxis(_vm.Months.Select(m => m.Label).ToArray(), muted) };
        MonthlyChart.YAxes = new[] { MoneyAxis(muted, grid) };
        MonthlyChart.LegendTextPaint = new SolidColorPaint(ink);
        MonthlyChart.LegendTextSize = 12;

        // Largest first, so the biggest bar is at the top: a row chart draws its first value at the bottom.
        var top = _vm.TopExpenses.Reverse().ToArray();
        ExpenseChart.Series = new ISeries[]
        {
            new RowSeries<decimal>
            {
                Name = "Spent",
                Values = top.Select(t => t.Amount).ToArray(),
                Fill = new SolidColorPaint(expense),
                MaxBarWidth = 16,
                Padding = 3,
            },
        };
        ExpenseChart.YAxes = new[] { LabelAxis(top.Select(t => t.Name).ToArray(), muted) };
        ExpenseChart.XAxes = new[] { MoneyAxis(muted, grid) };
    }

    private static Axis LabelAxis(string[] labels, SKColor muted) => new()
    {
        Labels = labels,
        LabelsPaint = new SolidColorPaint(muted),
        TextSize = 11,
        SeparatorsPaint = null,
        TicksPaint = null,
        MinStep = 1,
        ForceStepToMin = true,
    };

    private static Axis MoneyAxis(SKColor muted, SKColor grid) => new()
    {
        Labeler = Short,
        LabelsPaint = new SolidColorPaint(muted),
        TextSize = 11,
        MinLimit = 0,
        SeparatorsPaint = new SolidColorPaint(grid) { StrokeThickness = 1 },
    };

    /// <summary>Axis labels in the Indian short form: ₹500, ₹12k, ₹1.5L, ₹2Cr.</summary>
    internal static string Short(double value)
    {
        double abs = System.Math.Abs(value);
        string text = abs switch
        {
            >= 10_000_000 => (abs / 10_000_000).ToString("0.#", CultureInfo.InvariantCulture) + "Cr",
            >= 100_000 => (abs / 100_000).ToString("0.#", CultureInfo.InvariantCulture) + "L",
            >= 1_000 => (abs / 1_000).ToString("0.#", CultureInfo.InvariantCulture) + "k",
            _ => abs.ToString("0", CultureInfo.InvariantCulture),
        };
        return (value < 0 ? "-₹" : "₹") + text;
    }
}
