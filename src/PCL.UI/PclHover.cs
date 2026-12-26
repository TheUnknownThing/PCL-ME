using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace PCL.UI;

/// <summary>
/// Tracks logical pointer-over state for PCL controls.
/// Avalonia re-runs hit testing whenever the scene under the pointer is invalidated,
/// so scrolling content moves a new element under a stationary pointer and raises
/// <see cref="InputElement.PointerEntered"/> / <see cref="InputElement.PointerExited"/>.
/// Logical hover only changes in response to real pointer movement (or the pointer
/// entering/leaving the window), never to synthetic pointer-over transitions from
/// scene invalidation, scrolling, or layout changes. Recycled containers whose data
/// context changes while hover is frozen are cleared instead of lighting up their
/// new item.
/// </summary>
public static class PclHover
{
    private static readonly HashSet<InputElement> ActualHovered = [];
    private static readonly HashSet<InputElement> LogicalHovered = [];
    private static readonly Dictionary<InputElement, object?> LogicalContexts = [];
    private static readonly ConditionalWeakTable<InputElement, Listener> Listeners = new();
    private static bool _initialized;

#pragma warning disable CA2255 // Global Avalonia input hooks must be installed before the first control is created.
    [ModuleInitializer]
    internal static void InitializeModule() => EnsureInitialized();
#pragma warning restore CA2255

    private static void EnsureInitialized()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        InputElement.PointerEnteredEvent.AddClassHandler(
            typeof(InputElement),
            OnPointerEntered,
            RoutingStrategies.Direct,
            handledEventsToo: true);
        InputElement.PointerExitedEvent.AddClassHandler(
            typeof(InputElement),
            OnPointerExited,
            RoutingStrategies.Direct,
            handledEventsToo: true);
        InputElement.PointerMovedEvent.AddClassHandler(
            typeof(TopLevel),
            OnPointerMoved,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
        InputElement.PointerPressedEvent.AddClassHandler(
            typeof(TopLevel),
            OnPointerPressed,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
        StyledElement.DataContextProperty.Changed.AddClassHandler<StyledElement>(OnDataContextChanged);
        ScrollViewer.ScrollChangedEvent.AddClassHandler(
            typeof(ScrollViewer),
            OnScrollChanged,
            RoutingStrategies.Bubble,
            handledEventsToo: true);
    }

    public static bool IsHovered(InputElement element)
    {
        EnsureInitialized();
        return LogicalHovered.Contains(element);
    }

    public static IDisposable Subscribe(InputElement element, Action onChanged)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(onChanged);
        EnsureInitialized();

        var listener = Listeners.GetValue(element, static _ => new Listener());
        listener.Handlers.Add(onChanged);
        return new Subscription(listener, onChanged);
    }

    private static void OnPointerEntered(object? sender, RoutedEventArgs e)
    {
        if (sender is not InputElement element)
        {
            return;
        }

        ActualHovered.Add(element);
        SetPointerOverPseudoClass(element, LogicalHovered.Contains(element));

        if (element is TopLevel)
        {
            ResyncToActual();
        }
    }

    private static void OnPointerExited(object? sender, RoutedEventArgs e)
    {
        if (sender is not InputElement element)
        {
            return;
        }

        ActualHovered.Remove(element);
        if (!element.IsAttachedToVisualTree()
            || !element.IsEffectivelyVisible
            || !element.IsEffectivelyEnabled)
        {
            ClearLogicalHover(element);
            if (element is TopLevel)
            {
                ResyncToActual();
            }

            return;
        }

        SetPointerOverPseudoClass(element, LogicalHovered.Contains(element));

        if (element is TopLevel)
        {
            ResyncToActual();
        }
    }

    private static void OnPointerMoved(object? sender, RoutedEventArgs e)
    {
        if (sender is TopLevel)
        {
            ResyncToActual();
        }
    }

    private static void OnPointerPressed(object? sender, RoutedEventArgs e)
    {
        if (sender is TopLevel)
        {
            ResyncToActual();
        }
    }

    private static void OnDataContextChanged(StyledElement element, AvaloniaPropertyChangedEventArgs e)
    {
        if (LogicalHovered.Count == 0 || element is not InputElement input || !LogicalHovered.Contains(input))
        {
            return;
        }

        if (LogicalContexts.TryGetValue(input, out var context)
            && !Equals(context, input.DataContext))
        {
            ClearLogicalHover(input);
        }
    }

    private static void OnScrollChanged(object? sender, RoutedEventArgs e)
    {
        if (sender is ScrollViewer && e is ScrollChangedEventArgs { OffsetDelta: var offsetDelta } &&
            (offsetDelta.X != 0d || offsetDelta.Y != 0d))
        {
            PurgeRecycledHover();
        }
    }

    private static void ResyncToActual()
    {
        var next = new HashSet<InputElement>();
        foreach (var element in ActualHovered)
        {
            if (element.IsAttachedToVisualTree()
                && element.IsEffectivelyVisible
                && element.IsEffectivelyEnabled
                && element.IsPointerOver)
            {
                next.Add(element);
            }
        }

        ActualHovered.RemoveWhere(element => !next.Contains(element));

        var changed = new HashSet<InputElement>();
        foreach (var element in LogicalHovered)
        {
            if (!next.Contains(element))
            {
                SetPointerOverPseudoClass(element, false);
                changed.Add(element);
            }
        }

        foreach (var element in next)
        {
            if (!LogicalHovered.Contains(element))
            {
                SetPointerOverPseudoClass(element, true);
                changed.Add(element);
            }
        }

        LogicalHovered.Clear();
        LogicalContexts.Clear();
        foreach (var element in next)
        {
            LogicalHovered.Add(element);
            LogicalContexts[element] = element.DataContext;
        }

        foreach (var element in changed)
        {
            NotifyListeners(element);
        }
    }

    private static void PurgeRecycledHover()
    {
        if (LogicalHovered.Count == 0)
        {
            return;
        }

        List<InputElement>? cleared = null;
        foreach (var element in LogicalHovered)
        {
            var contextChanged = LogicalContexts.TryGetValue(element, out var context)
                && !Equals(context, element.DataContext);
            if (element.IsAttachedToVisualTree()
                && element.IsEffectivelyVisible
                && element.IsEffectivelyEnabled
                && !contextChanged)
            {
                continue;
            }

            cleared ??= [];
            cleared.Add(element);
        }

        if (cleared is null)
        {
            return;
        }

        foreach (var element in cleared)
        {
            ClearLogicalHover(element);
        }
    }

    private static void ClearLogicalHover(InputElement element)
    {
        if (!LogicalHovered.Remove(element))
        {
            return;
        }

        LogicalContexts.Remove(element);
        SetPointerOverPseudoClass(element, false);
        NotifyListeners(element);
    }

    private static void SetPointerOverPseudoClass(StyledElement element, bool value)
    {
        var pseudoClasses = (IPseudoClasses)element.Classes;
        if (value)
        {
            pseudoClasses.Add(":pointerover");
        }
        else
        {
            pseudoClasses.Remove(":pointerover");
        }
    }

    private static void NotifyListeners(InputElement element)
    {
        if (!Listeners.TryGetValue(element, out var listener) || listener.Handlers.Count == 0)
        {
            return;
        }

        var handlers = listener.Handlers.ToArray();
        foreach (var handler in handlers)
        {
            handler();
        }
    }

    private sealed class Listener
    {
        public List<Action> Handlers { get; } = [];
    }

    private sealed class Subscription(Listener listener, Action handler) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            listener.Handlers.Remove(handler);
        }
    }
}
