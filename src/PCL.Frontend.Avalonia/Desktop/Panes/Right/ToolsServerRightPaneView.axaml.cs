using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using PCL.Frontend.Avalonia.ViewModels;
using PCL.Frontend.Avalonia.ViewModels.Panes;

namespace PCL.Frontend.Avalonia.Desktop.Panes.Right;

internal sealed partial class ToolsServerRightPaneView : UserControl
{
    public ToolsServerRightPaneView()
    {
        InitializeComponent();
    }

    private LauncherViewModel? ResolveLauncherViewModel()
    {
        return DataContext switch
        {
            LauncherViewModel vm => vm,
            RightPaneViewModel pane => pane.Launcher,
            _ => null
        };
    }

    private void ServerConsoleCommandTextBox_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        if (ResolveLauncherViewModel() is { SendToolsServerCommandCommand: { } cmd } && cmd.CanExecute(null))
        {
            cmd.Execute(null);
            e.Handled = true;
        }
    }

    private void ServerLiveLogConsole_OnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == TextBox.TextProperty && sender is TextBox console && !console.IsFocused)
        {
            var text = console.Text;
            if (!string.IsNullOrEmpty(text))
            {
                console.CaretIndex = text.Length;
            }
        }
    }
}
