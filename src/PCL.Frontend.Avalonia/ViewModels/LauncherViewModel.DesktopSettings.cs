using PCL.Frontend.Avalonia.Models;

namespace PCL.Frontend.Avalonia.ViewModels;

internal sealed partial class LauncherViewModel
{
    private static readonly WindowCloseAction[] CloseActionOrder = [WindowCloseAction.MinimizeToTray, WindowCloseAction.Exit];
    private bool _keepRunningInTray;
    private int _selectedWindowCloseActionIndex;
    private bool _singleInstance;
    public IReadOnlyList<string> CloseActionOptions => SetupText.LauncherMisc.CloseActionOptions;
    public bool KeepRunningInTray
    {
        get => _keepRunningInTray;
        set
        {
            if (SetProperty(ref _keepRunningInTray, value))
            {
                RaisePropertyChanged(nameof(CanConfigureSingleInstance));
                RaisePropertyChanged(nameof(EffectiveSingleInstance));
            }
        }
    }
    public int SelectedCloseActionIndex
    {
        get => _selectedWindowCloseActionIndex;
        set
        {
            if (TryNormalizeSelectionIndex(value, CloseActionOptions.Count, out var index)
                && SetProperty(ref _selectedWindowCloseActionIndex, index))
            {
                RaisePropertyChanged(nameof(CanConfigureSingleInstance));
                RaisePropertyChanged(nameof(EffectiveSingleInstance));
            }
        }
    }
    public bool SingleInstance
    {
        get => _singleInstance;
        set
        {
            if (SetProperty(ref _singleInstance, value))
            {
                RaisePropertyChanged(nameof(EffectiveSingleInstance));
            }
        }
    }
    public bool CanConfigureSingleInstance =>
        !KeepRunningInTray && CloseActionOrder[_selectedWindowCloseActionIndex] != WindowCloseAction.MinimizeToTray;
    public bool EffectiveSingleInstance
    {
        get => !CanConfigureSingleInstance || _singleInstance;
        set
        {
            if (CanConfigureSingleInstance)
            {
                SingleInstance = value;
            }
        }
    }
    internal FrontendDesktopSettings DesktopSettings =>
        new(KeepRunningInTray, CloseActionOrder[SelectedCloseActionIndex], SingleInstance);
    private void InitializeDesktopSettings()
    {
        var settings = _setupComposition.LauncherMisc.Desktop;
        _keepRunningInTray = settings.KeepRunningInTray;
        _selectedWindowCloseActionIndex = Math.Max(0, Array.IndexOf(CloseActionOrder, settings.CloseAction));
        _singleInstance = settings.SingleInstance;
        RaisePropertyChanged(nameof(KeepRunningInTray));
        RaisePropertyChanged(nameof(SelectedCloseActionIndex));
        RaisePropertyChanged(nameof(SingleInstance));
        RaisePropertyChanged(nameof(CanConfigureSingleInstance));
        RaisePropertyChanged(nameof(EffectiveSingleInstance));
    }
}
