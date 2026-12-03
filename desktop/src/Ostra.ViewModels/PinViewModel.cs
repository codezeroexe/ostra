using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ostra.Core;

namespace Ostra.ViewModels;

public sealed record IdleChoice(int Minutes, string Label)
{
    public override string ToString() => Label;
}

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

    private const string IdleKey = "idle_lock_minutes";

    [ObservableProperty]
    private bool _hasPin;

    public IReadOnlyList<IdleChoice> IdleChoices { get; } =
    [
        new(0, "Off"), new(1, "After 1 minute"), new(5, "After 5 minutes"), new(15, "After 15 minutes"), new(30, "After 30 minutes"),
    ];

    /// <summary>Minutes without a key press or pointer move before Ostra locks; 0 (the default) is never.</summary>
    public int IdleMinutes => int.TryParse(_books.Settings.Get(IdleKey), out int minutes) ? minutes : 0;

    public IdleChoice Idle
    {
        get => IdleChoices.FirstOrDefault(c => c.Minutes == IdleMinutes) ?? IdleChoices[0];
        set
        {
            if (value is not null && value.Minutes != IdleMinutes)
            {
                _books.Settings.Set(IdleKey, value.Minutes.ToString(System.Globalization.CultureInfo.InvariantCulture));
                OnPropertyChanged();
            }
        }
    }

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
        OnPropertyChanged(nameof(Idle));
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
