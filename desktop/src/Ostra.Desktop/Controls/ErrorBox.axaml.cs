using Avalonia.Controls;
using Avalonia.Interactivity;
using Ostra.ViewModels;

namespace Ostra.Desktop.Controls;

/// <summary>The red box for a failed action, placed beside the button that failed. Binds to the page's Problem.</summary>
public partial class ErrorBox : UserControl
{
    public ErrorBox()
    {
        InitializeComponent();
    }

    /// <summary>Bubbles up for actions only the view can do, such as opening a file picker.</summary>
    public static readonly RoutedEvent<RoutedEventArgs> ActionRequestedEvent =
        RoutedEvent.Register<ErrorBox, RoutedEventArgs>("ActionRequested", RoutingStrategies.Bubble);

    private void Act(object? sender, RoutedEventArgs e)
    {
        if (DataContext is PageViewModel { Problem.Act: { } act })
        {
            act();
        }
        else
        {
            RaiseEvent(new RoutedEventArgs(ActionRequestedEvent));
        }
    }
}
