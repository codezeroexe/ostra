using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Ostra.ViewModels;

/// <summary>One thing the Ctrl+K palette can do. <see cref="Hint"/> is a shortcut shown at the right, if any.</summary>
public sealed record PaletteCommand(string Title, string Hint, Action Run);

/// <summary>The Ctrl+K palette: type to filter, arrow keys to move, Enter to run, Esc to close.</summary>
public sealed partial class CommandPaletteViewModel : ObservableObject
{
    private readonly Func<IEnumerable<PaletteCommand>> _commands;

    public CommandPaletteViewModel(Func<IEnumerable<PaletteCommand>> commands)
    {
        _commands = commands;
    }

    public ObservableCollection<PaletteCommand> Items { get; } = new();

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _query = string.Empty;

    [ObservableProperty]
    private PaletteCommand? _selected;

    public void Open()
    {
        Query = string.Empty;
        Filter();
        IsOpen = true;
    }

    [RelayCommand]
    public void Close() => IsOpen = false;

    partial void OnQueryChanged(string value) => Filter();

    private void Filter()
    {
        string[] words = Query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Items.Clear();
        foreach (PaletteCommand c in _commands())
        {
            if (words.All(w => c.Title.Contains(w, StringComparison.OrdinalIgnoreCase)))
            {
                Items.Add(c);
            }
        }

        Selected = Items.FirstOrDefault();
        OnPropertyChanged(nameof(IsBlank));
        OnPropertyChanged(nameof(EmptyTitle));
    }

    /// <summary>Moves the highlight by <paramref name="delta"/> rows, staying inside the list.</summary>
    public void Move(int delta)
    {
        if (Items.Count == 0)
        {
            return;
        }

        int index = Selected is null ? 0 : Items.IndexOf(Selected);
        Selected = Items[Math.Clamp(index + delta, 0, Items.Count - 1)];
    }

    [RelayCommand]
    public void RunSelected()
    {
        PaletteCommand? command = Selected;
        IsOpen = false;
        command?.Run();
    }
}
