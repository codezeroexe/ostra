using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Ostra.ViewModels;

/// <summary>A failed action, shown as a red box beside what was pressed.</summary>
public sealed record Problem(string Title, string Body, string? ActionText = null, Action? Act = null)
{
    public bool HasAction => ActionText is not null;
}

/// <summary>A slow job, shown as a card over the window while it runs.</summary>
public sealed record BusyState(string Title, string Body, string Button);

public abstract partial class PageViewModel : ObservableObject
{
    protected PageViewModel(string title) { Title = title; }

    public string Title { get; }

    /// <summary>Whether the New entry button shows on this page.</summary>
    public virtual bool ShowsNewEntry => false;

    /// <summary>Short count shown beside the page's name in the sidebar; empty shows nothing.</summary>
    [ObservableProperty]
    private string _badge = string.Empty;

    [ObservableProperty]
    private string _status = string.Empty;

    [ObservableProperty]
    private bool _statusIsError;

    [ObservableProperty]
    private Problem? _problem;

    [ObservableProperty]
    private BusyState? _busy;

    /// <summary>True when the page could not read the books; the window covers it with a Try again box.</summary>
    [ObservableProperty]
    private bool _loadFailed;

    /// <summary>
    /// Set by the app so a slow job starts after the busy card has been drawn. Left null in tests, where the job runs at once.
    /// </summary>
    public static Action<Action>? Defer { get; set; }

    public virtual void Refresh() { }

    /// <summary>Refreshes, turning a failure into the "This page could not be shown" cover instead of closing the app.</summary>
    public void TryRefresh()
    {
        try
        {
            Refresh();
            LoadFailed = false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LoadFailed = true;
        }
    }

    [RelayCommand]
    private void Retry() => TryRefresh();

    protected void Run(BusyState state, Action work)
    {
        if (Defer is null)
        {
            work();
            return;
        }

        if (Busy is not null)
        {
            return;
        }

        Busy = state;
        Defer(() =>
        {
            try
            {
                work();
            }
            finally
            {
                Busy = null;
            }
        });
    }

    protected void Ok(string message)
    {
        Status = message;
        StatusIsError = false;
        Problem = null;
    }

    protected void Fail(string message) => Fail(new Problem("That did not work", message), message);

    protected void Fail(Problem problem, string? status = null)
    {
        Status = status ?? problem.Body;
        StatusIsError = true;
        Problem = problem;
    }

    // Many places clear the status by hand; the box goes with it.
    partial void OnStatusIsErrorChanged(bool value)
    {
        if (!value)
        {
            Problem = null;
        }
    }

    partial void OnStatusChanged(string value)
    {
        if (value.Length == 0)
        {
            Problem = null;
        }
    }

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
