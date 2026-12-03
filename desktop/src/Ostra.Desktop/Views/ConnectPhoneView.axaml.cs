using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Ostra.ViewModels;

namespace Ostra.Desktop.Views;

public partial class ConnectPhoneView : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private ConnectPhoneViewModel? _vm;

    public ConnectPhoneView()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => _vm?.Tick();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Watch(DataContext as ConnectPhoneViewModel);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Watch(DataContext as ConnectPhoneViewModel);
        _timer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _timer.Stop();
        Watch(null);
        base.OnDetachedFromVisualTree(e);
    }

    private void Watch(ConnectPhoneViewModel? vm)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnChanged;
        }

        _vm = vm;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnChanged;
        }

        ShowCode();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ConnectPhoneViewModel.QrPng))
        {
            ShowCode();
        }
    }

    private void ShowCode()
    {
        if (_vm?.QrPng is { } png)
        {
            using var stream = new MemoryStream(png);
            Qr.Source = new Bitmap(stream);
        }
        else
        {
            Qr.Source = null;
        }
    }
}
