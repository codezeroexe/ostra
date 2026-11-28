using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ostra.Core;

namespace Ostra.ViewModels;

/// <summary>Turns the optional PIN lock on, changes the PIN, or removes it.</summary>
public sealed partial class PinViewModel : PageViewModel
{
    private readonly Books _books;
    private readonly Action _changed;

    public PinViewModel(Books books, Action changed)
        : base("PIN lock")
    {
        _books = books;
        _changed = changed;
        HasPin = books.Pin.IsSet;
    }

    [ObservableProperty]
    private bool _hasPin;

    [ObservableProperty]
    private string _currentPin = string.Empty;

    [ObservableProperty]
    private string _newPin = string.Empty;

    [ObservableProperty]
    private string _repeatPin = string.Empty;

    public override void Refresh()
    {
        Clear();
        Status = string.Empty;
        StatusIsError = false;
        HasPin = _books.Pin.IsSet;
    }

    [RelayCommand]
    private void Save()
    {
        if (NewPin.Trim() != RepeatPin.Trim())
        {
            Fail("The two new PINs are not the same.");
            return;
        }

        bool had = _books.Pin.IsSet;
        Change(() => _books.Pin.Set(CurrentPin, NewPin), had ? "PIN changed." : "PIN lock is on.");
    }

    [RelayCommand]
    private void Remove() => Change(() => _books.Pin.Remove(CurrentPin), "PIN removed. Ostra now opens straight away.");

    private void Change(Action change, string done)
    {
        if (Try(change))
        {
            Clear();
            HasPin = _books.Pin.IsSet;
            Ok(done);
            _changed();
        }
    }

    private void Clear() => CurrentPin = NewPin = RepeatPin = string.Empty;
}
