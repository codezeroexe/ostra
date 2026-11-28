using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using Avalonia;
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
        SKColor expense = Tone("VaNegativeFill", "E5484D");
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

        // Donut: one slice per category, a card-coloured gap between slices, legend built beside it.
        SKColor card = Tone("VaCard", "F9F9FB");
        var slices = new List<ISeries>();
        ExpenseLegend.Children.Clear();
        for (int i = 0; i < _vm.TopExpenses.Count; i++)
        {
            CategoryPoint point = _vm.TopExpenses[i];
            string key = "VaCat" + (i + 1);
            slices.Add(new PieSeries<decimal>
            {
                Name = point.Name,
                Values = new[] { point.Amount },
                Fill = new SolidColorPaint(Tone(key, "5B7CFA")),
                Stroke = new SolidColorPaint(card) { StrokeThickness = 3 },
                InnerRadius = 62,
                MaxRadialColumnWidth = 22,
                HoverPushout = 3,
            });
            ExpenseLegend.Children.Add(LegendRow(point, key));
        }

        ExpenseChart.Series = slices;
    }

    private Control LegendRow(CategoryPoint point, string colourKey)
    {
        var swatch = new Border { Width = 10, Height = 10, CornerRadius = new Avalonia.CornerRadius(5), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        swatch.Bind(Border.BackgroundProperty, this.GetResourceObservable(colourKey));
        var name = new TextBlock { Text = point.Name, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        var share = new TextBlock { Text = point.Share, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        share.Classes.Add("muted");
        var amount = new TextBlock { Text = point.AmountText, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
        amount.Classes.Add("amount");
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 10, Height = 26 };
        grid.Children.Add(swatch);
        Grid.SetColumn(name, 1);
        grid.Children.Add(name);
        Grid.SetColumn(share, 2);
        grid.Children.Add(share);
        Grid.SetColumn(amount, 3);
        grid.Children.Add(amount);
        return grid;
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
