using System;
using System.Collections;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using QRCoder;

namespace Ostra.Desktop.Controls;

/// <summary>
/// Draws a QR code for <see cref="Payload"/>: dark modules on white with a four-module quiet zone, always black on
/// white (also in the dark theme) so phone cameras read it. Nothing is drawn while the payload is empty.
/// </summary>
public sealed class QrCodeView : Control
{
    public static readonly StyledProperty<string?> PayloadProperty =
        AvaloniaProperty.Register<QrCodeView, string?>(nameof(Payload));

    private List<BitArray>? _modules;

    static QrCodeView()
    {
        AffectsRender<QrCodeView>(PayloadProperty);
        AffectsMeasure<QrCodeView>(PayloadProperty);
    }

    public string? Payload
    {
        get => GetValue(PayloadProperty);
        set => SetValue(PayloadProperty, value);
    }

    /// <summary>Modules per side, quiet zone included; 0 when there is nothing to draw.</summary>
    internal int Size => _modules?.Count ?? 0;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PayloadProperty)
        {
            _modules = string.IsNullOrEmpty(Payload) ? null : Encode(Payload);
        }
    }

    /// <summary>The module matrix with its quiet zone, error correction level M.</summary>
    internal static List<BitArray> Encode(string payload)
    {
        using var generator = new QRCodeGenerator();
        using QRCodeData data = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
        return data.ModuleMatrix;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double side = double.IsInfinity(availableSize.Width) ? 240 : Math.Min(availableSize.Width, 240);
        return _modules is null ? default : new Size(side, side);
    }

    public override void Render(DrawingContext context)
    {
        if (_modules is not { Count: > 0 } modules)
        {
            return;
        }

        double side = Math.Min(Bounds.Width, Bounds.Height);
        int n = modules.Count;
        double cell = Math.Floor(side / n);
        if (cell < 1)
        {
            cell = side / n;
        }

        double offset = (side - (cell * n)) / 2;
        context.FillRectangle(Brushes.White, new Rect(0, 0, side, side));
        for (int y = 0; y < n; y++)
        {
            BitArray row = modules[y];
            for (int x = 0; x < n; x++)
            {
                if (row[x])
                {
                    context.FillRectangle(Brushes.Black, new Rect(offset + (x * cell), offset + (y * cell), cell, cell));
                }
            }
        }
    }
}
