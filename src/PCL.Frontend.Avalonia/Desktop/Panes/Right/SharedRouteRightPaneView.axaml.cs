using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using PCL.UI;

namespace PCL.Frontend.Avalonia.Desktop.Panes.Right;

internal sealed partial class SharedRouteRightPaneView : UserControl
{
    private readonly Border? _liveLogSurface;
    private readonly TextBox? _liveLogConsole;

    public SharedRouteRightPaneView()
    {
        InitializeComponent();
        _liveLogSurface = this.FindControl<Border>("LiveLogSurface");
        _liveLogConsole = this.FindControl<TextBox>("LiveLogConsole");
        if (_liveLogConsole is not null)
        {
            PclHover.Subscribe(_liveLogConsole, UpdateLiveLogHover);
        }
    }

    private void LiveLogConsole_OnGotFocus(object? sender, GotFocusEventArgs e)
    {
        _liveLogSurface?.Classes.Add("focused");
    }

    private void LiveLogConsole_OnLostFocus(object? sender, RoutedEventArgs e)
    {
        _liveLogSurface?.Classes.Remove("focused");
    }

    private void UpdateLiveLogHover()
    {
        if (_liveLogSurface is null || _liveLogConsole is null)
        {
            return;
        }

        if (PclHover.IsHovered(_liveLogConsole))
        {
            _liveLogSurface.Classes.Add("pointerover");
        }
        else
        {
            _liveLogSurface.Classes.Remove("pointerover");
        }
    }
}
