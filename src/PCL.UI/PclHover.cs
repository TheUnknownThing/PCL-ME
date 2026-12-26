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
/// This helper keeps the previous hover target while scrolling and only transfers
/// hover after real pointer movement. Recycled containers whose data context changes
/// while hover is frozen are cleared instead of lighting up their new item.
/// </summary>
public static class PclHover
{
    private static readonly HashSet<InputElement> ActualHovered = [];
    private static readonly HashSet<InputElement> LogicalHovered = [];
    private static readonly Dictionary<InputElement, object?> LogicalContexts = [];
    private static readonly ConditionalWeakTable<InputElement, Listener> Listeners = new();
    private static bool _suppressed;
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
        InputElement.PointerWheelChangedEvent.AddClassHandler(
            typeof(TopLevel),
            OnPointerWheelChanged,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
        InputElement.PointerMovedEvent.AddClassHandler(
            typeof(TopLevel),
            OnPointerMoved,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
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

        if (_suppressed)
        {
            SetPointerOverPseudoClass(element, LogicalHovered.Contains(element));
            return;
        }

        if (LogicalHovered.Add(element))
        {
            LogicalContexts[element] = element.DataContext;
            NotifyListeners(element);
        }
    }

    private static void OnPointerExited(object? sender, RoutedEventArgs e)
    {
        if (sender is not InputElement element)
        {
            return;
        }

        ActualHovered.Remove(element);

        if (_suppressed)
        {
            if (element is TopLevel)
            {
                ResyncToActual();
            }
            else
            {
                SetPointerOverPseudoClass(element, LogicalHovered.Contains(element));
            }

            return;
        }

        if (LogicalHovered.Remove(element))
        {
            LogicalContexts.Remove(element);
            NotifyListeners(element);
        }
    }

    private static void OnPointerWheelChanged(object? sender, RoutedEventArgs e)
    {
        if (sender is TopLevel)
        {
            _suppressed = true;
        }
    }

    private static void OnPointerMoved(object? sender, RoutedEventArgs e)
    {
        if (sender is TopLevel && _suppressed)
        {
            ResyncToActual();
        }
    }

    private static void OnScrollChanged(object? sender, RoutedEventArgs e)
    {
        if (sender is ScrollViewer && e is ScrollChangedEventArgs { OffsetDelta: var offsetDelta } &&
            (offsetDelta.X != 0d || offsetDelta.Y != 0d))
        {
            _suppressed = true;
            PurgeRecycledHover();
        }
    }

    private static void ResyncToActual()
    {
        _suppressed = false;

        var next = new HashSet<InputElement>();
        foreach (var element in ActualHovered)
        {
            if (element.IsAttachedToVisualTree() && element.IsPointerOver)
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
            if (element.IsAttachedToVisualTree() && !contextChanged)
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
            LogicalHovered.Remove(element);
            LogicalContexts.Remove(element);
            SetPointerOverPseudoClass(element, false);
            NotifyListeners(element);
        }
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
