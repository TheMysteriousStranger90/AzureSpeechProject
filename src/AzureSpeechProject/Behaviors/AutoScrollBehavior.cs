using Avalonia;
using Avalonia.Controls;

namespace AzureSpeechProject.Behaviors;

/// <summary>
/// Keeps a <see cref="ScrollViewer"/> pinned to the bottom while its content grows (new transcript lines, live text),
/// like a chat or a log view. It follows only when the user is already at the bottom, so scrolling up to reread
/// earlier text is not interrupted. Usage: <c>behaviors:AutoScrollBehavior.IsEnabled="True"</c>.
/// </summary>
internal static class AutoScrollBehavior
{
    /// <summary>How close (in pixels) to the bottom still counts as "at the bottom".</summary>
    private const double BottomTolerance = 24;

    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<ScrollViewer, bool>("IsEnabled", typeof(AutoScrollBehavior));

    // Field initializer (not a static constructor, see CA1810) that wires the handler once for all ScrollViewers.
    private static readonly IDisposable IsEnabledSubscription =
        IsEnabledProperty.Changed.AddClassHandler<ScrollViewer>(OnIsEnabledChanged);

    public static bool GetIsEnabled(ScrollViewer element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.GetValue(IsEnabledProperty);
    }

    public static void SetIsEnabled(ScrollViewer element, bool value)
    {
        ArgumentNullException.ThrowIfNull(element);
        // Reading the field documents that the subscription must exist before the value changes (it does: any
        // static access runs the field initializers) and keeps the analyzers from flagging it as unread.
        _ = IsEnabledSubscription;
        element.SetValue(IsEnabledProperty, value);
    }

    private static void OnIsEnabledChanged(ScrollViewer viewer, AvaloniaPropertyChangedEventArgs e)
    {
        viewer.ScrollChanged -= OnScrollChanged;
        if (e.NewValue is true)
        {
            viewer.ScrollChanged += OnScrollChanged;
        }
    }

    private static void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (sender is not ScrollViewer viewer || e.ExtentDelta.Y <= 0)
        {
            return;
        }

        // The offset has not moved yet, so compare it with the extent as it was before the content grew.
        var previousExtentHeight = viewer.Extent.Height - e.ExtentDelta.Y;
        var wasAtBottom = viewer.Offset.Y + viewer.Viewport.Height >= previousExtentHeight - BottomTolerance;

        if (wasAtBottom)
        {
            viewer.ScrollToEnd();
        }
    }
}
