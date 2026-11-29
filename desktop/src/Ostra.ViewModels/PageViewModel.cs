using CommunityToolkit.Mvvm.ComponentModel;

namespace Ostra.ViewModels;

/// <summary>A screen in the sidebar. Pages report results and errors through <see cref="Status"/>.</summary>
public abstract partial class PageViewModel : ObservableObject
{
    protected PageViewModel(string title)
    {
        Title = title;
    }

    public string Title { get; }

    /// <summary>True on the pages that show the New entry button at the top right.</summary>
    public virtual bool ShowsNewEntry => false;

    /// <summary>A count shown beside the page in the sidebar. Empty shows nothing.</summary>
    [ObservableProperty]
    private string _badge = string.Empty;

    [ObservableProperty]
    private string _status = string.Empty;

    [ObservableProperty]
    private bool _statusIsError;

    /// <summary>Called when the page is shown, so it can reload from the database.</summary>
    public virtual void Refresh()
    {
    }

    protected void Ok(string message)
    {
        Status = message;
        StatusIsError = false;
    }

    protected void Fail(string message)
    {
        Status = message;
        StatusIsError = true;
    }

    /// <summary>Runs an action and turns any failure into a status message instead of a crash.</summary>
    protected bool Try(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Fail(ex.Message);
            return false;
        }
    }
}
