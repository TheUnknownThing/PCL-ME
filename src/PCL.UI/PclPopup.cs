using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;

namespace PCL.UI;

/// <summary>
/// Keeps routed bring-into-view requests from escaping a popup into the page that
/// owns its placement target. Popup content is visually hosted in the window overlay
/// layer, but Avalonia continues the event route through the popup's logical parent
/// (for example the ComboBox), so an outer ScrollViewer would otherwise scroll the
/// page to bring a dropdown item into view.
/// </summary>
public static class PclPopup
{
#pragma warning disable CA2255 // Global Avalonia hooks must be installed before any popup is created.
    [ModuleInitializer]
    internal static void InitializeModule() => EnsureInitialized();
#pragma warning restore CA2255

    private static void EnsureInitialized()
    {
        Control.RequestBringIntoViewEvent.AddClassHandler<Popup>(
            static (_, e) => e.Handled = true,
            RoutingStrategies.Bubble,
            handledEventsToo: true);
    }
}
