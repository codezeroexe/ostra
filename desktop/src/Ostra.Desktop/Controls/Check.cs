using Ostra.ViewModels;
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Ostra.Core.Domain;

namespace Ostra.Desktop.Controls;

/// <summary>
/// Shows a typing mistake under the field (red border and a line) once the person leaves it.
/// Set <c>controls:Check.Date="True"</c> or <c>controls:Check.Amount="True"</c> on a TextBox.
/// </summary>
public static class Check
{
    public static readonly AttachedProperty<bool> DateProperty = AvaloniaProperty.RegisterAttached<TextBox, bool>("Date", typeof(Check));
    public static readonly AttachedProperty<bool> AmountProperty = AvaloniaProperty.RegisterAttached<TextBox, bool>("Amount", typeof(Check));

    static Check()
    {
        DateProperty.Changed.AddClassHandler<TextBox>((box, _) => Watch(box, DateMistake));
        AmountProperty.Changed.AddClassHandler<TextBox>((box, _) => Watch(box, AmountMistake));
    }

    public static bool GetDate(TextBox box) => box.GetValue(DateProperty);
    public static void SetDate(TextBox box, bool value) => box.SetValue(DateProperty, value);
    public static bool GetAmount(TextBox box) => box.GetValue(AmountProperty);
    public static void SetAmount(TextBox box, bool value) => box.SetValue(AmountProperty, value);

    public static string? DateMistake(string text) =>
        DateInput.TryParse(text, DateOnly.FromDateTime(DateTime.Today), out _) ? null : DateMistakes.For(text);

    public static string? AmountMistake(string text) =>
        Money.TryParse(text, out _) ? null : "That is not an amount. Type numbers only, such as 1500 or 1500.50.";

    private static void Watch(TextBox box, Func<string, string?> mistake)
    {
        box.LostFocus += (_, _) =>
        {
            string text = box.Text ?? string.Empty;
            string? problem = string.IsNullOrWhiteSpace(text) ? null : mistake(text);
            if (problem is null)
            {
                DataValidationErrors.ClearErrors(box);
            }
            else
            {
                DataValidationErrors.SetError(box, new DataValidationException(problem));
            }
        };
        box.TextChanged += (_, _) => DataValidationErrors.ClearErrors(box);
    }
}
