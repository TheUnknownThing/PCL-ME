using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using PCL.Core.App.I18n;
using PCL.Core.App.Essentials;
using PCL.Frontend.Avalonia.Cli;
using PCL.Frontend.Avalonia.Models;
using PCL.Frontend.Avalonia.Workflows;

namespace PCL.Frontend.Avalonia.ViewModels;

internal sealed partial class LauncherViewModel
{
    private static readonly string LauncherRootDirectory = FrontendLauncherAssetLocator.RootDirectory;
    private static readonly string LaunchAvatarImageFilePath = GetLauncherAssetPath("Images", "Heads", "PCL-Community.png");
    private static readonly string LaunchNewsImageFilePath = GetLauncherAssetPath("Images", "Backgrounds", "server_bg.png");
    private static readonly string UpdateAvailableIconFilePath = GetLauncherAssetPath("Images", "icon.png");
    private static readonly string UpdateCurrentIconFilePath = GetLauncherAssetPath("Images", "icon.png");
    private readonly AvaloniaCommandOptions _options;
    private readonly II18nService _i18n;
    private readonly IReadOnlyList<string> _launcherLocaleKeys;
    private readonly IReadOnlyList<string> _launcherLocaleOptions;
    private readonly LauncherActionService _launcherActionService;
    private LauncherComposition _launcherComposition;
    private FrontendSetupComposition _setupComposition;
    private SetupLocalizationCatalog _setupText;
    private FrontendInstanceComposition _instanceComposition;
    private FrontendInstanceCompositionService.LoadMode _instanceCompositionLoadMode = FrontendInstanceCompositionService.LoadMode.Full;
    private FrontendToolsComposition _toolsComposition = new(
        new FrontendToolsHelpState([]),
        new FrontendToolsTestState([], string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, false, 0, string.Empty));
    private FrontendSetupUpdateStatus _updateStatus = null!;
    private FrontendSetupFeedbackSnapshot? _feedbackSnapshot;
    private StartupAvaloniaPlan _startupPlan;
    private FrontendLaunchComposition _launchComposition;
    private CrashAvaloniaPlan _activeCrashPlan;
    private readonly Dictionary<AvaloniaPromptLaneKind, List<PromptCardViewModel>> _promptCatalog;
    private sealed record NavigationTarget(LauncherFrontendRoute Route, string? ExtensionPageId);
    private readonly List<NavigationTarget> _routeAncestors = [];
    private readonly ActionCommand _backCommand;
    private readonly ActionCommand _homeCommand;
    private readonly ActionCommand _togglePromptOverlayCommand;
    private readonly ActionCommand _dismissPromptOverlayCommand;
    private readonly ActionCommand _openTaskManagerShortcutCommand;
    private readonly ActionCommand _launchCommand;
    private readonly ActionCommand _cancelLaunchCommand;
    private readonly ActionCommand _versionSelectCommand;
    private readonly ActionCommand _versionSetupCommand;
    private readonly ActionCommand _toggleLaunchMigrationCommand;
    private readonly ActionCommand _toggleLaunchNewsCommand;
    private readonly ActionCommand _dismissLaunchCommunityHintCommand;
    private readonly ActionCommand _selectLaunchProfileCommand;
    private readonly ActionCommand _addLaunchProfileCommand;
    private readonly ActionCommand _createOfflineLaunchProfileCommand;
    private readonly ActionCommand _loginMicrosoftLaunchProfileCommand;
    private readonly ActionCommand _loginAuthlibLaunchProfileCommand;
    private readonly ActionCommand _refreshLaunchProfileCommand;
    private readonly ActionCommand _editLaunchProfileCommand;
    private readonly ActionCommand _backLaunchProfileCommand;
    private readonly ActionCommand _submitOfflineLaunchProfileCommand;
    private readonly ActionCommand _submitMicrosoftLaunchProfileCommand;
    private readonly ActionCommand _copyMicrosoftDeviceCodeCommand;
    private readonly ActionCommand _openMicrosoftDeviceLinkCommand;
    private readonly ActionCommand _submitAuthlibLaunchProfileCommand;
    private readonly ActionCommand _useLittleSkinLaunchProfileCommand;
    private readonly ActionCommand _openFeedbackCommand;
    private readonly ActionCommand _exportLogCommand;
    private readonly ActionCommand _exportAllLogsCommand;
    private readonly ActionCommand _openLogDirectoryCommand;
    private readonly ActionCommand _cleanLogsCommand;
    private readonly ActionCommand _downloadUpdateCommand;
    private readonly ActionCommand _showUpdateDetailCommand;
    private readonly ActionCommand _checkUpdateAgainCommand;
    private readonly ActionCommand _openFullChangelogCommand;
    private readonly ActionCommand _resetGameManageSettingsCommand;
    private readonly ActionCommand _resetLauncherMiscSettingsCommand;
    private readonly ActionCommand _exportSettingsCommand;
    private readonly ActionCommand _importSettingsCommand;
    private readonly ActionCommand _openSettingsFolderCommand;
    private readonly ActionCommand _applyProxySettingsCommand;
    private readonly ActionCommand _testProxyConnectionCommand;
    private readonly ActionCommand _addJavaRuntimeCommand;
    private readonly ActionCommand _downloadJavaRuntimeCommand;
    private readonly ActionCommand _selectAutoJavaCommand;
    private readonly ActionCommand _resetUiSettingsCommand;
    private readonly ActionCommand _openSnapshotBuildCommand;
    private readonly ActionCommand _backgroundOpenFolderCommand;
    private readonly ActionCommand _backgroundRefreshCommand;
    private readonly ActionCommand _backgroundClearCommand;
    private readonly ActionCommand _changeLogoImageCommand;
    private readonly ActionCommand _deleteLogoImageCommand;
    private readonly ActionCommand _refreshHomepageCommand;
    private readonly ActionCommand _generateHomepageTutorialFileCommand;
    private readonly ActionCommand _viewHomepageTutorialCommand;
    private readonly ActionCommand _toggleLaunchAdvancedOptionsCommand;
    private readonly ActionCommand _openPysioWebsiteCommand;
    private readonly ActionCommand _selectDownloadFolderCommand;
    private readonly ActionCommand _startCustomDownloadCommand;
    private readonly ActionCommand _openCustomDownloadFolderCommand;
    private readonly ActionCommand _saveOfficialSkinCommand;
    private readonly ActionCommand _previewAchievementCommand;
    private readonly ActionCommand _saveAchievementCommand;
    private readonly ActionCommand _queryMinecraftServerCommand;
    private readonly ActionCommand _selectHeadSkinCommand;
    private readonly ActionCommand _saveHeadCommand;
    private readonly ActionCommand _manageDownloadFavoriteTargetCommand;
    private readonly ActionCommand _resetInstanceExportOptionsCommand;
    private readonly ActionCommand _importInstanceExportConfigCommand;
    private readonly ActionCommand _saveInstanceExportConfigCommand;
    private readonly ActionCommand _openInstanceExportGuideCommand;
    private readonly ActionCommand _startInstanceExportCommand;
    private readonly ActionCommand _setLittleSkinCommand;
    private readonly ActionCommand _createInstanceProfileCommand;
    private readonly ActionCommand _openGlobalLaunchSettingsCommand;
    private readonly ActionCommand _refreshInstanceSelectionCommand;
    private readonly ActionCommand _clearInstanceSelectionSearchCommand;
    private readonly ActionCommand _addInstanceSelectionFolderCommand;
    private readonly ActionCommand _importInstanceSelectionPackCommand;
    private readonly ActionCommand _openInstanceSelectionDownloadCommand;
    private readonly ActionCommand _refreshTaskManagerCommand;
    private readonly ActionCommand _refreshGameLogCommand;
    private readonly ActionCommand _clearGameLogCommand;
    private LauncherFrontendRoute _currentRoute;
    private LauncherFrontendNavigationView? _currentNavigation;
    private AvaloniaPromptLaneKind _selectedPromptLane;
    private string _eyebrow = string.Empty;
    private string _title = string.Empty;
    private string _description = string.Empty;
    private string _status = string.Empty;
    private string _breadcrumbTrail = string.Empty;
    private string _surfaceMeta = string.Empty;
    private string _promptInboxTitle = string.Empty;
    private string _promptInboxSummary = string.Empty;
    private string _promptEmptyState = string.Empty;
    private double _standardSidebarAutoWidth = 152;
    private bool _canGoBack;
    private bool _canGoHome;
    private bool _isPromptOverlayOpen;
    private bool _isLaunchMigrationExpanded = true;
    private bool _isLaunchNewsExpanded = true;
    private LauncherAnnouncement? _currentLaunchAnnouncement;
    private bool _isLaunchInProgress;
    private bool _isLaunchProfileActionInProgress;
    private bool _isLaunchProfileRefreshInProgress;
    private LaunchProfileSurfaceKind _launchProfileSurface = LaunchProfileSurfaceKind.Auto;
    private int _launchProfileCompositionRefreshVersion;
    private bool _pendingLaunchAfterPrompt;
    private bool _showLaunchLog;
    private readonly List<string> _launchLogLines = [];
    private string _launchLogVisibleText = string.Empty;
    private int _launchLogVisibleStartIndex;
    private bool _isLaunchLogViewportPinned = true;
    private readonly object _pendingLaunchLogLock = new();
    private readonly List<string> _pendingLaunchLogLines = [];
    private int _pendingLaunchLogFlushScheduled;
    private string? _latestLaunchScriptPath;
    private string? _latestLaunchSessionSummaryPath;
    private string? _latestLaunchRawOutputLogPath;
    private readonly HashSet<string> _dismissedStartupPromptIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _dismissedLaunchPromptIds = new(StringComparer.Ordinal);
    private string _launchPromptContextKey = string.Empty;
    private string _helpSearchQuery = string.Empty;
    private int _selectedUpdateChannelIndex;
    private int _selectedUpdateModeIndex;
    private bool _isCheckingUpdate;
    private bool _isDownloadingLauncherUpdate;
    private string _lastUpdateCheckSignature = string.Empty;
    private bool _isRefreshingFeedback;
    private DateTimeOffset _lastFeedbackRefreshUtc;
    private string _toolDownloadUrl = "https://example.invalid/files/demo-pack.zip";
    private string _toolDownloadUserAgent = "PCL-ME-Avalonia/1.0";
    private string _toolDownloadFolder = "/Users/demo/Downloads/PCL";
    private string _toolDownloadName = "demo-pack.zip";
    private string _officialSkinPlayerName = "Steve";
    private string _launchOfflineUserName = string.Empty;
    private int _selectedLaunchOfflineUuidModeIndex;
    private string _launchOfflineCustomUuid = string.Empty;
    private string _launchOfflineStatusText = string.Empty;
    private string _launchMicrosoftStatusText = string.Empty;
    private string _launchMicrosoftDeviceCode = string.Empty;
    private string _launchMicrosoftVerificationUrl = string.Empty;
    private string _launchAuthlibServer = "https://littleskin.cn/api/yggdrasil";
    private string _launchAuthlibLoginName = string.Empty;
    private string _launchAuthlibPassword = string.Empty;
    private string _launchAuthlibStatusText = string.Empty;
    private string _achievementBlockId = "diamond_sword";
    private string _achievementTitle = "Achievement Get!";
    private string _achievementFirstLine = "Time to Strike!";
    private string _achievementSecondLine = "PCL Frontend Avalonia";
    private bool _showAchievementPreview;
    private int _selectedHeadSizeIndex;
    private string _selectedHeadSkinPath = string.Empty;
    private string _downloadInstallName = string.Empty;
    private string _downloadCatalogIntroTitle = string.Empty;
    private string _downloadCatalogIntroBody = string.Empty;
    private string _downloadCatalogLoadingText = string.Empty;
    private string _downloadFavoriteSearchQuery = string.Empty;
    private int _selectedDownloadFavoriteTargetIndex;
    private string _downloadFavoriteWarningText = string.Empty;
    private bool _showDownloadFavoriteWarning;
    private readonly HashSet<string> _downloadFavoriteSelectedProjectIds = new(StringComparer.OrdinalIgnoreCase);
    private string _downloadFavoriteSelectionTargetId = string.Empty;
    private bool _suppressDownloadFavoriteSelectionChanged;
    private CancellationTokenSource? _downloadCatalogRefreshCts;
    private int _downloadCatalogRefreshVersion;
    private CancellationTokenSource? _downloadFavoriteRefreshCts;
    private int _downloadFavoriteRefreshVersion;
    private bool _isDownloadCatalogLoading;
    private bool _isDownloadFavoriteLoading;
    private bool _isDownloadResourceLoading;
    private readonly Dictionary<LauncherFrontendSubpageKey, FrontendDownloadResourceState> _downloadResourceRuntimeStates = new();
    private int _communityProjectRefreshVersion;
    private bool _isCommunityProjectLoading;
    private string _communityProjectLoadingText = string.Empty;
    private string _selectedCommunityProjectTitleHint = string.Empty;
    private int _selectedLaunchIsolationIndex = 1;
    private string _launchWindowTitle = "{}{name} | Player: {user} | Signed in via {login}";
    private string _launchCustomInfo = "PCL";
    private int _selectedLaunchVisibilityIndex = 4;
    private int _selectedLaunchPriorityIndex = 1;
    private int _selectedLaunchWindowTypeIndex = 1;
    private string _launchWindowWidth = "854";
    private string _launchWindowHeight = "480";
    private bool _useAutomaticRamAllocation = true;
    private double _customRamAllocation = 3;
    private double _launchUsedRamGb;
    private double _launchTotalRamGb;
    private double _launchAutomaticAllocatedRamGb;
    private int _launchMemoryRefreshVersion;
    private bool _isLaunchAdvancedOptionsExpanded;
    private int _selectedLaunchRendererIndex;
    private string _launchWrapperCommand = string.Empty;
    private string _launchJvmArguments = "-XX:+UseG1GC -XX:+UnlockExperimentalVMOptions";
    private string _launchGameArguments = string.Empty;
    private string _launchBeforeCommand = string.Empty;
    private string _launchEnvironmentVariables = string.Empty;
    private bool _waitForLaunchBeforeCommand;
    private bool _forceX11OnWaylandForLaunch;
    private bool _disableJavaLaunchWrapper;
    private bool _disableRetroWrapper;
    private bool _requireDedicatedGpu = true;
    private bool _useJavaExecutable;
    private int _selectedLaunchPreferredIpStackIndex;
    private int _selectedDownloadSourceIndex;
    private int _selectedVersionSourceIndex;
    private double _downloadThreadLimit = 63;
    private double _downloadSpeedLimit = 42;
    private double _downloadTimeoutSeconds = 8;
    private bool _autoSelectNewInstance = true;
    private int _selectedCommunityDownloadSourceIndex = 1;
    private int _selectedFileNameFormatIndex = 1;
    private int _selectedModLocalNameStyleIndex;
    private bool _ignoreQuiltLoader;
    private bool _autoSwitchGameLanguageToChinese = true;
    private bool _detectClipboardResourceLinks = true;
    private int _selectedLauncherLocaleIndex;
    private int _selectedSystemActivityIndex;
    private double _maxRealTimeLogValue = 13;
    private bool _disableHardwareAcceleration;
    private bool _isLaunchBlockedByPrompt;
    private bool _ignoreJavaCompatibilityWarningOnce;
    private int _selectedSecureDnsModeIndex = (int)FrontendSecureDnsMode.System;
    private int _selectedSecureDnsProviderIndex;
    private int _selectedHttpProxyTypeIndex;
    private string _httpProxyAddress = string.Empty;
    private string _httpProxyUsername = string.Empty;
    private string _httpProxyPassword = string.Empty;
    private double _debugAnimationSpeed = 30;
    private bool _debugModeEnabled;
    private int _selectedDarkModeIndex = 2;
    private int _selectedLightColorIndex;
    private int _selectedDarkColorIndex;
    private string _customLightThemeColorHex = string.Empty;
    private string _customDarkThemeColorHex = string.Empty;
    private double _launcherOpacity = 360;
    private double _uiScaleFactor = FrontendStartupScalingService.DefaultUiScaleFactor;
    private int _selectedUiScaleFactorIndex = FrontendStartupScalingService.ResolveClosestScaleFactorIndex(FrontendStartupScalingService.DefaultUiScaleFactor);
    private bool _suppressUiScalePersistence;
    private int _uiScaleConfirmationVersion;
    private bool _showLauncherLogo = true;
    private bool _lockWindowSize;
    private bool _showLaunchingHint = true;
    private int _selectedGlobalFontIndex;
    private int _selectedMotdFontIndex;
    private bool _backgroundColorful = true;
    private double _backgroundOpacity = 1000;
    private double _backgroundBlur;
    private int _selectedBackgroundSuitIndex;
    private int _selectedLogoTypeIndex = 1;
    private bool _logoAlignLeft = true;
    private string _logoText = "Plain Craft Launcher";
    private int _selectedHomepageTypeIndex = 1;
    private string _homepageUrl = "https://example.invalid/homepage.json";
    private int _selectedHomepagePresetIndex = 11;
    private bool _showHiddenItemsOverride;
    private Bitmap? _titleBarLogoImage;
    private string _selectedJavaRuntimeKey = "auto";
    private bool _suppressSetupPersistence;
    private bool _suppressInstancePersistence;
    private bool _suppressToolsPersistence;
    private bool _isTestingProxyConnection;
    private string _proxyTestFeedbackText = string.Empty;
    private bool _isProxyTestFeedbackSuccess;
    private Task _selectedInstanceRefreshTask = Task.CompletedTask;
    private bool _hasOptimisticLaunchInstanceName;
    private string _optimisticLaunchInstanceName = string.Empty;
    private bool _optimisticHasSelectedInstance;

    public static LauncherViewModel CreateBootstrap(
        AvaloniaCommandOptions options,
        LauncherActionService launcherActionService,
        II18nService i18nService)
    {
        return new LauncherViewModel(options, launcherActionService, i18nService);
    }

    private LauncherViewModel(
        AvaloniaCommandOptions options,
        LauncherActionService launcherActionService,
        II18nService i18nService)
    {
        _options = options;
        _i18n = i18nService;
        _setupText = CreateSetupLocalizationCatalog();
        _launcherLocaleKeys = _i18n.AvailableLocales;
        _launcherLocaleOptions = _launcherLocaleKeys.Select(FormatLauncherLocaleOption).ToArray();
        _launcherActionService = launcherActionService;
        _updateStatus = FrontendSetupUpdateStatusService.CreateDefault(_i18n);
        _selectedHeadSkinPath = _i18n.T("shell.tools.test.head.no_skin_selected");
        _launcherActionService.ConfirmPresenter = ShowInAppConfirmationAsync;
        _launcherActionService.TextInputPresenter = ShowInAppTextInputAsync;
        _launcherActionService.ChoicePresenter = ShowInAppChoiceAsync;
        _launcherComposition = LauncherCompositionService.Compose(options);
        _setupComposition = FrontendSetupCompositionService.ComposeInitial(
            launcherActionService.RuntimePaths,
            i18nService,
            LauncherFrontendSubpageKey.Default);
        _currentRoute = NormalizeRoute(_launcherComposition.NavigationRequest.CurrentRoute);
        if (_currentRoute.Page == LauncherFrontendPageKey.Setup)
        {
            _setupComposition = FrontendSetupCompositionService.ComposeActiveSurface(
                launcherActionService.RuntimePaths,
                i18nService,
                _setupComposition,
                _currentRoute.Subpage);
        }
        var initialInstanceLoadMode = _currentRoute.Page == LauncherFrontendPageKey.InstanceSetup
            ? ShouldShowInstanceResourceLoadingForRoute(_currentRoute)
                ? FrontendInstanceCompositionService.LoadMode.Lightweight
                : ResolveInstanceCompositionLoadMode(_currentRoute)
            : FrontendInstanceCompositionService.LoadMode.Lightweight;
        _instanceComposition = FrontendInstanceCompositionService.Compose(launcherActionService.RuntimePaths, initialInstanceLoadMode, _i18n);
        _instanceCompositionLoadMode = initialInstanceLoadMode;
        _toolsComposition = FrontendToolsCompositionService.Compose(launcherActionService.RuntimePaths, _i18n);
        ReloadVersionSavesComposition();
        ReloadDownloadComposition();
        _startupPlan = new StartupAvaloniaPlan(
            LauncherStartupWorkflowService.BuildPlan(_launcherComposition.StartupWorkflowRequest),
            _launcherComposition.StartupConsentResult);
        _launchComposition = FrontendLaunchCompositionService.Compose(options, launcherActionService.RuntimePaths, i18n: _i18n);
        _launchPromptContextKey = BuildLaunchPromptContextKey(_launchComposition, _instanceComposition.Selection.InstanceDirectory);
        _activeCrashPlan = FrontendCrashCompositionService.CreateDeferredPlan(launcherActionService.RuntimePaths, _i18n);
        _selectedPromptLane = AvaloniaPromptLaneKind.Startup;
        _backCommand = new ActionCommand(NavigateBack, () => CanGoBack);
        _homeCommand = new ActionCommand(NavigateHome, () => CanGoHome);
        _togglePromptOverlayCommand = new ActionCommand(TogglePromptOverlay);
        _dismissPromptOverlayCommand = new ActionCommand(() => SetPromptOverlayOpen(false));
        _openTaskManagerShortcutCommand = new ActionCommand(() => NavigateTo(
            new LauncherFrontendRoute(LauncherFrontendPageKey.TaskManager),
            "Opened Task Manager from the bottom-right shortcut.",
            RouteNavigationBehavior.Child));
        _launchCommand = new ActionCommand(
            () => _ = HandleLaunchRequestedAsync(),
            () => IsSelectedInstanceServer
                ? (!_isToolsServerBusy || IsSelectedToolsServerActive)
                : (!_isLaunchInProgress && HasSelectedInstance));
        _cancelLaunchCommand = new ActionCommand(HandleCancelLaunchRequested, () => IsLaunchDialogVisible);
        _versionSelectCommand = new ActionCommand(() => NavigateTo(new LauncherFrontendRoute(LauncherFrontendPageKey.InstanceSelect), "Opened instance selection from the launch pane."));
        _versionSetupCommand = new ActionCommand(OpenSelectedInstanceSetup);
        _toggleLaunchMigrationCommand = new ActionCommand(ToggleLaunchMigrationCard);
        _toggleLaunchNewsCommand = new ActionCommand(ToggleLaunchNewsCard);
        _dismissLaunchCommunityHintCommand = new ActionCommand(DismissCurrentLaunchAnnouncement);
        _selectLaunchProfileCommand = new ActionCommand(() => _ = SelectLaunchProfileAsync(), () => !_isLaunchProfileActionInProgress);
        _addLaunchProfileCommand = new ActionCommand(() => _ = AddLaunchProfileAsync(), () => !_isLaunchProfileActionInProgress);
        _createOfflineLaunchProfileCommand = new ActionCommand(() => _ = CreateOfflineLaunchProfileAsync(), () => !_isLaunchProfileActionInProgress);
        _loginMicrosoftLaunchProfileCommand = new ActionCommand(() => _ = LoginMicrosoftLaunchProfileAsync(), () => !_isLaunchProfileActionInProgress);
        _loginAuthlibLaunchProfileCommand = new ActionCommand(() => _ = LoginAuthlibLaunchProfileAsync(), () => !_isLaunchProfileActionInProgress);
        _refreshLaunchProfileCommand = new ActionCommand(() => _ = RefreshSelectedLaunchProfileAsync(), () => !_isLaunchProfileActionInProgress && !_isLaunchInProgress && CanRefreshLaunchProfile);
        _editLaunchProfileCommand = new ActionCommand(EditSelectedLaunchProfile, () => !_isLaunchProfileActionInProgress && !_isLaunchInProgress && CanEditLaunchProfile);
        _backLaunchProfileCommand = new ActionCommand(BackLaunchProfileSurface, () => !_isLaunchProfileActionInProgress || IsLaunchMicrosoftLoginInProgress);
        _submitOfflineLaunchProfileCommand = new ActionCommand(() => _ = SubmitOfflineLaunchProfileAsync(), () => !_isLaunchProfileActionInProgress);
        _submitMicrosoftLaunchProfileCommand = new ActionCommand(() => _ = SubmitMicrosoftLaunchProfileAsync(), () => !_isLaunchProfileActionInProgress);
        _openMicrosoftDeviceLinkCommand = new ActionCommand(OpenMicrosoftDeviceLink, () => HasLaunchMicrosoftVerificationUrl);
        _copyMicrosoftDeviceCodeCommand = new ActionCommand(() => _ = CopyMicrosoftDeviceCodeAsync(), () => HasLaunchMicrosoftDeviceCode);
        _submitAuthlibLaunchProfileCommand = new ActionCommand(() => _ = SubmitAuthlibLaunchProfileAsync(), () => !_isLaunchProfileActionInProgress);
        _useLittleSkinLaunchProfileCommand = new ActionCommand(ApplyLittleSkinLaunchProfilePreset, () => !_isLaunchProfileActionInProgress);
        _openFeedbackCommand = CreateLinkCommand("Open feedback", "https://github.com/TheUnknownThing/PCL-ME/issues");
        _exportLogCommand = new ActionCommand(() => ExportLauncherLogs(includeAllLogs: false));
        _exportAllLogsCommand = new ActionCommand(() => ExportLauncherLogs(includeAllLogs: true));
        _openLogDirectoryCommand = new ActionCommand(OpenLauncherLogDirectory);
        _cleanLogsCommand = new ActionCommand(CleanLauncherLogs);
        _downloadUpdateCommand = new ActionCommand(DownloadAvailableUpdate);
        _showUpdateDetailCommand = new ActionCommand(ShowAvailableUpdateDetail);
        _checkUpdateAgainCommand = new ActionCommand(() => _ = CheckForLauncherUpdatesAsync(forceRefresh: true, isUserInitiated: true));
        _openFullChangelogCommand = CreateLinkCommand("View changelog", "https://github.com/TheUnknownThing/PCL-ME/releases");
        _resetGameManageSettingsCommand = new ActionCommand(ResetGameManageSurface);
        _resetLauncherMiscSettingsCommand = new ActionCommand(ResetLauncherMiscSurface);
        _exportSettingsCommand = new ActionCommand(ExportSettingsSnapshot);
        _importSettingsCommand = new ActionCommand(() => _ = ImportSettingsAsync());
        _openSettingsFolderCommand = new ActionCommand(OpenSettingsSnapshotFolder);
        _applyProxySettingsCommand = new ActionCommand(ApplyProxySettings);
        _testProxyConnectionCommand = new ActionCommand(() => _ = TestProxyConnectionAsync(), () => !_isTestingProxyConnection);
        _addJavaRuntimeCommand = new ActionCommand(() => _ = AddJavaRuntimeAsync());
        _downloadJavaRuntimeCommand = new ActionCommand(() => _ = DownloadJavaRuntimeAsync(), () => !_isJavaRuntimeDownloadInProgress);
        _selectAutoJavaCommand = new ActionCommand(() => SelectJavaRuntime("auto"));
        _resetUiSettingsCommand = new ActionCommand(ResetUiSurface);
        _openSnapshotBuildCommand = CreateLinkCommand("Get official snapshot build", "https://afdian.com/a/LTCat");
        _backgroundOpenFolderCommand = new ActionCommand(OpenBackgroundFolder);
        _backgroundRefreshCommand = new ActionCommand(RefreshBackgroundAssets);
        _backgroundClearCommand = new ActionCommand(ClearBackgroundAssets);
        _changeLogoImageCommand = new ActionCommand(() => _ = ChangeLogoImageAsync());
        _deleteLogoImageCommand = new ActionCommand(DeleteLogoImage);
        _refreshHomepageCommand = new ActionCommand(RefreshHomepageContent);
        _generateHomepageTutorialFileCommand = new ActionCommand(GenerateHomepageTutorialFile);
        _viewHomepageTutorialCommand = new ActionCommand(ViewHomepageTutorial);
        _toggleLaunchAdvancedOptionsCommand = new ActionCommand(() => IsLaunchAdvancedOptionsExpanded = !IsLaunchAdvancedOptionsExpanded);
        _openPysioWebsiteCommand = CreateLinkCommand("Pysio's Home", "https://pysio.online/");
        _selectDownloadFolderCommand = new ActionCommand(() => _ = SelectDownloadFolderAsync());
        _startCustomDownloadCommand = new ActionCommand(() => _ = StartCustomDownloadAsync());
        _openCustomDownloadFolderCommand = new ActionCommand(OpenCustomDownloadFolder);
        _saveOfficialSkinCommand = new ActionCommand(SaveOfficialSkin);
        _previewAchievementCommand = new ActionCommand(() => _ = PreviewAchievementAsync());
        _saveAchievementCommand = new ActionCommand(() => _ = SaveAchievementAsync());
        _queryMinecraftServerCommand = new ActionCommand(() => _ = QueryMinecraftServerAsync());
        _selectHeadSkinCommand = new ActionCommand(() => _ = SelectHeadSkinAsync());
        _saveHeadCommand = new ActionCommand(() => _ = SaveHeadAsync());
        _resetDownloadResourceFiltersCommand = new ActionCommand(ResetDownloadResourceFilters);
        _searchDownloadResourceCommand = new ActionCommand(SearchDownloadResource);
        _installDownloadResourceModPackCommand = new ActionCommand(InstallDownloadResourceModPack);
        _firstDownloadResourcePageCommand = new ActionCommand(GoToFirstDownloadResourcePage, () => CanGoToPreviousDownloadResourcePage);
        _previousDownloadResourcePageCommand = new ActionCommand(GoToPreviousDownloadResourcePage, () => CanGoToPreviousDownloadResourcePage);
        _nextDownloadResourcePageCommand = new ActionCommand(GoToNextDownloadResourcePage, () => CanGoToNextDownloadResourcePage);
        _manageDownloadFavoriteTargetCommand = new ActionCommand(() => _ = ManageDownloadFavoriteTargetsAsync());
        _resetInstanceExportOptionsCommand = new ActionCommand(ResetInstanceExportOptions);
        _importInstanceExportConfigCommand = new ActionCommand(() => _ = ImportInstanceExportConfigAsync());
        _saveInstanceExportConfigCommand = new ActionCommand(() => _ = SaveInstanceExportConfigAsync());
        _openInstanceExportGuideCommand = new ActionCommand(() => _ = OpenInstanceExportGuideAsync());
        _startInstanceExportCommand = new ActionCommand(() => _ = StartInstanceExportAsync(), () => CanStartInstanceExport);
        _setLittleSkinCommand = new ActionCommand(() =>
        {
            SelectedInstanceServerLoginRequireIndex = 2;
            InstanceServerAuthServer = "https://littleskin.cn/api/yggdrasil";
            AddActivity(T("launch.profile.authlib.activities.use_littleskin"), InstanceServerAuthServer);
        });
        _createInstanceProfileCommand = new ActionCommand(() => _ = CreateInstanceProfileAsync());
        _openGlobalLaunchSettingsCommand = new ActionCommand(() => NavigateTo(new LauncherFrontendRoute(LauncherFrontendPageKey.Setup, LauncherFrontendSubpageKey.SetupLaunch), "Opened the shared launch settings from instance settings."));
        _refreshInstanceSelectionCommand = new ActionCommand(RefreshInstanceSelectionSurface);
        _clearInstanceSelectionSearchCommand = new ActionCommand(() => InstanceSelectionSearchQuery = string.Empty);
        _addInstanceSelectionFolderCommand = new ActionCommand(() => _ = AddInstanceSelectionFolderAsync());
        _importInstanceSelectionPackCommand = new ActionCommand(() => _ = ImportInstanceSelectionPackAsync());
        _openInstanceSelectionDownloadCommand = new ActionCommand(() => NavigateTo(
            new LauncherFrontendRoute(LauncherFrontendPageKey.Download, LauncherFrontendSubpageKey.DownloadInstall),
            LT("shell.instance_select.empty.open_download_activity")));
        _refreshTaskManagerCommand = new ActionCommand(RefreshTaskManagerSurface);
        _refreshGameLogCommand = new ActionCommand(RefreshGameLogSurface);
        _clearGameLogCommand = new ActionCommand(ClearGameLogSurface);

        ScenarioLabel = $"Scenario: {options.Scenario}";
        EnvironmentLabel = _launcherComposition.EnvironmentLabel;
        InputLabel = _launcherComposition.InputLabel;

        _promptCatalog = BuildPromptCatalog(options.Scenario);
        _i18n.Changed += HandleI18nChanged;
        FrontendAppearanceService.AppearanceChanged += HandleWelcomeAppearanceChanged;
        PropertyChanged += (_, args) => PersistSetupSetting(args.PropertyName);
        PropertyChanged += (_, args) => PersistInstanceSetting(args.PropertyName);
        PropertyChanged += (_, args) => PersistToolsSetting(args.PropertyName);
        PropertyChanged += (_, args) => HandleReactiveSettingChange(args.PropertyName);
        ApplyToolsComposition(_toolsComposition);
        InitializeDownloadInstallSurface();
        ApplySetupComposition(_setupComposition, initializeAllSurfaces: false);
        ApplyInstanceComposition(_instanceComposition, initializeAllSurfaces: false);
        InitializeStepOneSurfaces();
        InitializePromptLanes();
        RefreshHelpTopics();
        if (ShouldShowInstanceResourceLoadingForRoute(_currentRoute))
        {
            QueueSelectedInstanceStateRefresh(Interlocked.Increment(ref _instanceSelectionRefreshVersion));
        }

        RefreshLauncherState("Launcher initialized from portable frontend contracts.");
        _ = WarmPortableJavaSearchAsync();
        if (_currentRoute.Page == LauncherFrontendPageKey.Setup && _currentRoute.Subpage == LauncherFrontendSubpageKey.SetupUpdate)
        {
            _ = CheckForLauncherUpdatesAsync(forceRefresh: false);
        }
    }

    private async Task WarmPortableJavaSearchAsync()
    {
        var dispatcher = Dispatcher.UIThread;
        try
        {
            await FrontendJavaInventoryService.WarmPortableJavaScanCacheAsync();
            await dispatcher.InvokeAsync(() =>
            {
                if (_currentRoute.Page == LauncherFrontendPageKey.Setup
                    && _currentRoute.Subpage == LauncherFrontendSubpageKey.SetupJava)
                {
                    ReloadActiveSetupSurface();
                }

                RefreshLaunchState();
                RefreshLauncherState("Portable Java search cache refreshed.");
            });
        }
        catch
        {
            // Java search warm-up is best-effort and should never block shell startup.
        }
    }

}
