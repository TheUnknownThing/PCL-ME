using PCL.Core.App.Essentials;
using PCL.Frontend.Avalonia.Workflows;
using PCL.Frontend.Avalonia.ViewModels.Panes;

namespace PCL.Frontend.Avalonia.ViewModels;

internal sealed partial class LauncherViewModel
{
    public bool HasSelectedInstance => _hasOptimisticLaunchInstanceName
        ? _optimisticHasSelectedInstance
        : _instanceComposition.Selection.HasSelection;

    public bool ShowLaunchVersionSetupButton => HasSelectedInstance;

    public int LaunchVersionSelectButtonColumnSpan => ShowLaunchVersionSetupButton ? 1 : 3;

    public bool ShowUiFeatureHiddenCard => FrontendUiVisibilityService.ShouldShowFunctionHiddenCard(GetUiVisibilityPreferences());

    public string UiFeatureHiddenCardHeader => _showHiddenItemsOverride
        ? SetupText.Ui.HiddenFeaturesCardHeaderTemporary
        : SetupText.Ui.HiddenFeaturesCardHeader;

    public bool ShowLaunchInstanceManagementButtons => FrontendUiVisibilityService.ShouldShowLaunchInstanceManagement(GetUiVisibilityPreferences());

    public bool IsSelectedInstanceServer => _instanceComposition?.Selection is { HasSelection: true, IsServer: true };

    public bool ShowClientInstanceSetupSections => !IsSelectedInstanceServer;

    public bool ShowLaunchHomepageContent => !IsSelectedInstanceServer;

    public bool ShowInstanceOverviewModsFolderShortcut =>
        !IsSelectedInstanceServer
        || _instanceComposition?.Selection.IsModable == true
        || _instanceComposition?.Selection.ServerCoreKind == PCL.Core.Minecraft.Server.MinecraftServerCoreKind.Paper;

    internal bool IsDownloadServerVisible => FrontendUiVisibilityService.IsRouteVisible(
        new LauncherFrontendRoute(LauncherFrontendPageKey.Download, LauncherFrontendSubpageKey.DownloadServer),
        GetUiVisibilityPreferences());

    private void OpenSelectedInstanceSetup()
    {
        if (!HasSelectedInstance)
        {
            return;
        }

        NavigateTo(
            new LauncherFrontendRoute(LauncherFrontendPageKey.InstanceSetup),
            "Opened instance settings from the launch pane.");
    }

    private FrontendUiVisibilityPreferences GetUiVisibilityPreferences()
    {
        return FrontendUiVisibilityService.BuildPreferences(
            _setupComposition.Ui,
            _showHiddenItemsOverride,
            IgnoreQuiltLoader,
            isServerInstance: IsSelectedInstanceServer,
            isServerModable: IsSelectedInstanceServer && _instanceComposition?.Selection.IsModable == true);
    }

    public void ToggleHiddenItemsOverride()
    {
        _showHiddenItemsOverride = !_showHiddenItemsOverride;
        ReloadToolsComposition();
        RefreshLauncherState(_showHiddenItemsOverride ? "Feature hiding has been temporarily disabled." : "Feature hiding has been re-enabled.");
        RaiseUiVisibilityProperties();
    }

    private void RaiseUiVisibilityProperties()
    {
        RaisePropertyChanged(nameof(HasSelectedInstance));
        RaisePropertyChanged(nameof(ShowLaunchVersionSetupButton));
        RaisePropertyChanged(nameof(LaunchVersionSelectButtonColumnSpan));
        RaisePropertyChanged(nameof(ShowUiFeatureHiddenCard));
        RaisePropertyChanged(nameof(UiFeatureHiddenCardHeader));
        RaisePropertyChanged(nameof(ShowLaunchInstanceManagementButtons));
        RaisePropertyChanged(nameof(ShowInstanceResourceCheckButton));
        RaisePropertyChanged(nameof(IsSelectedInstanceServer));
        RaisePropertyChanged(nameof(ShowClientInstanceSetupSections));
        RaisePropertyChanged(nameof(ShowLaunchHomepageContent));
        RaisePropertyChanged(nameof(ShowInstanceOverviewModsFolderShortcut));
        RefreshVisibleToolboxActions();
        ExtensionSession?.RefreshLocations();
    }
}
