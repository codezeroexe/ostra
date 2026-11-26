using System;
using Avalonia.Controls;
using Varavu.ViewModels;

namespace Varavu.Desktop.Controls;

/// <summary>
/// Type-ahead account picker: typing "groc", "5102" or "bank" narrows the list, Down opens it,
/// Enter takes the highlighted account. The filter lives in the view model library so it is tested.
/// </summary>
public sealed class AccountPicker : AutoCompleteBox
{
    public AccountPicker()
    {
        FilterMode = AutoCompleteFilterMode.Custom;
        ItemFilter = AccountOption.Matches;
        MinimumPrefixLength = 0;
        MaxDropDownHeight = 260;
        IsTextCompletionEnabled = true;
    }

    protected override Type StyleKeyOverride => typeof(AutoCompleteBox);
}
