using System;
using System.ComponentModel;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ostra.Desktop.Controls;
using Ostra.ViewModels;

namespace Ostra.Desktop.Views;

/// <summary>
/// Keyboard behaviour for voucher entry (so a clerk never needs the mouse):
/// Enter moves to the next field, Tab or Enter past the last line adds a line,
/// Ctrl+Enter posts, Ctrl+B fills the difference on the current line, F2 switches between quick entry and the
/// full Dr/Cr grid, Esc cancels the confirmation.
/// </summary>
public partial class VoucherEntryView : UserControl
{
    private VoucherEntryViewModel? _vm;

    public VoucherEntryView()
    {
        InitializeComponent();
        AddHandler(Controls.ErrorBox.ActionRequestedEvent, (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is Window { DataContext: MainViewModel main })
            {
                main.OpenYearEndCommand.Execute(null);
            }
        });
        AddHandler(KeyDownEvent, OnKeyDownTunnel, RoutingStrategies.Tunnel);
        DataContextChanged += OnDataContextChanged;
        AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => this.FindControl<TextBox>("DateBox")?.Focus(), DispatcherPriority.Loaded);
        this.FindControl<TextBox>("DateBox")!.LostFocus += (_, _) => _vm?.NormalizeDate();
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmChanged;
            _vm.Posted -= OnPosted;
        }

        _vm = DataContext as VoucherEntryViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmChanged;
            _vm.Posted += OnPosted;
        }
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(VoucherEntryViewModel.IsConfirming) || _vm is null)
        {
            return;
        }

        if (_vm.IsConfirming)
        {
            // Move focus to the confirm button so Enter confirms and Esc cancels.
            Dispatcher.UIThread.Post(() => this.FindControl<Button>("ConfirmButton")?.Focus(), DispatcherPriority.Loaded);
        }
    }

    /// <summary>After a post, the next voucher starts on its first line so Ctrl+Enter keeps working (N1).</summary>
    private void OnPosted(object? sender, EventArgs e) => Dispatcher.UIThread.Post(FocusFirstLine, DispatcherPriority.Loaded);

    private void FocusFirstLine() => LineAccounts().FirstOrDefault()?.Focus();

    private System.Collections.Generic.IEnumerable<AccountPicker> LineAccounts() =>
        this.GetVisualDescendants().OfType<AccountPicker>().Where(p => p.Classes.Contains("line-account"));

    private void OnKeyDownTunnel(object? sender, KeyEventArgs e)
    {
        if (_vm is null)
        {
            return;
        }

        IInputElement? focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        var focusedControl = focused as Control;

        if (e.Key == Key.Enter && (e.KeyModifiers == KeyModifiers.Control || e.KeyModifiers == KeyModifiers.Meta))
        {
            if (_vm.AskPostCommand.CanExecute(null))
            {
                _vm.AskPostCommand.Execute(null);
            }

            e.Handled = true;
            return;
        }

        if (e.Key == Key.B && (e.KeyModifiers == KeyModifiers.Control || e.KeyModifiers == KeyModifiers.Meta))
        {
            if (focusedControl?.DataContext is EntryLineViewModel line)
            {
                _vm.FillDifferenceCommand.Execute(line);
            }

            e.Handled = true;
            return;
        }

        if (e.Key == Key.F2 && e.KeyModifiers == KeyModifiers.None)
        {
            _vm.UseFullGrid = !_vm.UseFullGrid;
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && _vm.IsConfirming)
        {
            _vm.CancelPostCommand.Execute(null);
            this.FindControl<Button>("PostButton")?.Focus();
            e.Handled = true;
            return;
        }

        bool plain = e.KeyModifiers == KeyModifiers.None;
        bool inLineEnd = focusedControl is TextBox { Tag: "last" or "last-full" } tb
            && tb.DataContext is EntryLineViewModel last
            && ReferenceEquals(last, _vm.Lines.LastOrDefault())
            && !last.IsBlank;
        if (plain && inLineEnd && e.Key is Key.Tab or Key.Enter)
        {
            _vm.AddLineCommand.Execute(null);
            Dispatcher.UIThread.Post(() => LineAccounts().LastOrDefault()?.Focus(), DispatcherPriority.Loaded);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter && plain)
        {
            bool isText = focusedControl is TextBox || focusedControl is AutoCompleteBox || focusedControl?.FindAncestorOfType<AutoCompleteBox>() is not null;
            bool open = (focusedControl?.FindAncestorOfType<AutoCompleteBox>() ?? focusedControl as AutoCompleteBox)?.IsDropDownOpen == true;
            if (isText && !open)
            {
                if (focusedControl?.Name == "DateBox")
                {
                    _vm.NormalizeDate();
                }

                if (focusedControl?.Name == "NarrationBox")
                {
                    this.FindControl<Button>("PostButton")?.Focus();
                }
                else
                {
                    TopLevel.GetTopLevel(this)?.FocusManager?.TryMoveFocus(NavigationDirection.Next);
                }

                e.Handled = true;
            }
        }
    }
}
