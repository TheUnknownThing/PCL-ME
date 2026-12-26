using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Threading;
using PCL.Core.App.Essentials;
using PCL.Core.App.Tasks;
using PCL.Core.Minecraft.Launch;
using PCL.Core.Minecraft.Server;
using PCL.Frontend.Avalonia.Desktop.Dialogs;
using PCL.Frontend.Avalonia.Workflows;
using PCL.UI.Controls;

namespace PCL.Frontend.Avalonia.ViewModels;

internal sealed partial class LauncherViewModel
{
    private static readonly string[] ServerGameModeKeys = ["survival", "creative", "adventure", "spectator"];
    private static readonly string[] ServerDifficultyKeys = ["peaceful", "easy", "normal", "hard"];
    private static readonly MinecraftServerCoreKind[] CreateServerCoreKinds =
    [
        MinecraftServerCoreKind.Vanilla,
        MinecraftServerCoreKind.Paper,
        MinecraftServerCoreKind.Fabric
    ];

    private FrontendServerSessionManager? _serverSessionManager;
    private FrontendServerProfile? _selectedServerInstanceProfile;
    private string? _activeRunningServerInstanceDirectory;
    private string? _activeRunningServerInstanceName;
    private bool _toolsServerInitialized;
    private bool _toolsServerCatalogLoaded;
    private bool _isToolsServerBusy;
    private bool _suppressToolsServerSelectionSync;

    private readonly List<string> _toolsServerJavaRuntimePaths = [""];

    private string _toolsServerCreateName = string.Empty;
    private bool _toolsServerCreateNameEditedByUser;
    private int _selectedToolsServerCreateCoreIndex;
    private int _selectedToolsServerCreateVersionIndex;
    private string _toolsServerCreatePortText = "25565";
    private string _toolsServerCreateMemoryMbText = "2048";
    private string _toolsServerCreateLevelName = "world";
    private bool _toolsServerCreateOnlineMode = true;
    private bool _toolsServerCreateAcceptEula;

    private int _selectedToolsServerEditJavaIndex;
    private string _toolsServerEditPortText = "25565";
    private string _toolsServerEditMemoryMbText = "2048";
    private string _toolsServerEditMaxPlayersText = "20";
    private int _selectedToolsServerEditGameModeIndex;
    private int _selectedToolsServerEditDifficultyIndex = 2;
    private string _toolsServerEditLevelName = "world";
    private string _toolsServerEditMotd = "A Minecraft Server";
    private string _toolsServerEditCustomJvmArgs = string.Empty;
    private bool _toolsServerEditOnlineMode = true;
    private bool _toolsServerEditAcceptEula;
    private string _toolsServerCommandInput = string.Empty;
    private string? _cachedToolsServerLanIp;
    private MinecraftServerDiagnosticsReport? _currentToolsServerDiagnostics;

    private ActionCommand? _createToolsServerOnlyCommand;
    private ActionCommand? _createAndStartToolsServerCommand;
    private ActionCommand? _importToolsServerJarCommand;
    private ActionCommand? _importToolsServerFolderCommand;
    private ActionCommand? _toggleToolsServerRunStateCommand;
    private ActionCommand? _restartToolsServerCommand;
    private ActionCommand? _renameToolsServerCommand;
    private ActionCommand? _joinToolsServerWithClientCommand;
    private ActionCommand? _copyToolsServerAddressCommand;
    private ActionCommand? _openToolsServerFolderCommand;
    private ActionCommand? _openToolsServerWorldFolderCommand;
    private ActionCommand? _exportToolsServerScriptCommand;
    private ActionCommand? _sendToolsServerCommandCommand;
    private ActionCommand? _clearToolsServerConsoleCommand;
    private ActionCommand? _viewToolsServerDiagnosticsCommand;
    private ActionCommand? _exportToolsServerDiagnosticsCommand;
    private ActionCommand? _saveToolsServerSettingsCommand;
    private ActionCommand? _switchToActiveBackgroundServerCommand;
    private ActionCommand? _stopActiveBackgroundServerCommand;

    public ObservableCollection<string> ToolsServerCreateVersionOptions { get; } = [];
    public ObservableCollection<string> ToolsServerJavaOptions { get; } = [];

    public ActionCommand CreateToolsServerOnlyCommand =>
        _createToolsServerOnlyCommand ??= new ActionCommand(
            () => _ = CreateServerInstanceCoreAsync(startImmediately: false),
            () => !_isToolsServerBusy);

    public ActionCommand CreateAndStartToolsServerCommand =>
        _createAndStartToolsServerCommand ??= new ActionCommand(
            () => _ = CreateServerInstanceCoreAsync(startImmediately: true),
            () => !_isToolsServerBusy && !ServerSession.IsActive);

    public ActionCommand ImportToolsServerJarCommand =>
        _importToolsServerJarCommand ??= new ActionCommand(
            () => _ = ImportToolsServerJarAsync(),
            () => !_isToolsServerBusy);

    public ActionCommand ImportToolsServerFolderCommand =>
        _importToolsServerFolderCommand ??= new ActionCommand(
            () => _ = ImportToolsServerFolderAsync(),
            () => !_isToolsServerBusy);

    public ActionCommand ToggleToolsServerRunStateCommand =>
        _toggleToolsServerRunStateCommand ??= new ActionCommand(
            () => _ = ToggleToolsServerRunStateAsync(),
            () => HasSelectedToolsServerProfile && (!_isToolsServerBusy || IsSelectedToolsServerActive));

    public ActionCommand RestartToolsServerCommand =>
        _restartToolsServerCommand ??= new ActionCommand(
            () => _ = RestartToolsServerAsync(),
            () => IsSelectedToolsServerProcessInteractive && !_isToolsServerBusy);

    public ActionCommand RenameToolsServerCommand =>
        _renameToolsServerCommand ??= new ActionCommand(
            () => _ = RenameInstanceAsync(),
            () => HasSelectedToolsServerProfile && !_isToolsServerBusy && !IsSelectedToolsServerActive);

    public ActionCommand JoinToolsServerWithClientCommand =>
        _joinToolsServerWithClientCommand ??= new ActionCommand(
            () => _ = JoinToolsServerWithClientAsync(),
            () => HasSelectedToolsServerProfile);

    public ActionCommand CopyToolsServerAddressCommand =>
        _copyToolsServerAddressCommand ??= new ActionCommand(
            () => _ = CopyToolsServerAddressAsync(),
            () => HasSelectedToolsServerProfile);

    public ActionCommand OpenToolsServerFolderCommand =>
        _openToolsServerFolderCommand ??= new ActionCommand(
            OpenToolsServerFolder,
            () => HasSelectedToolsServerProfile);

    public ActionCommand OpenToolsServerWorldFolderCommand =>
        _openToolsServerWorldFolderCommand ??= new ActionCommand(
            OpenToolsServerWorldFolder,
            () => HasSelectedToolsServerProfile);

    public ActionCommand ExportToolsServerScriptCommand =>
        _exportToolsServerScriptCommand ??= new ActionCommand(
            () => _ = ExportToolsServerScriptAsync(),
            () => HasSelectedToolsServerProfile && !_isToolsServerBusy);

    public ActionCommand SendToolsServerCommandCommand =>
        _sendToolsServerCommandCommand ??= new ActionCommand(
            () => _ = SendToolsServerConsoleCommandAsync(),
            () => IsSelectedToolsServerProcessInteractive && !string.IsNullOrWhiteSpace(ToolsServerCommandInput));

    public ActionCommand ClearToolsServerConsoleCommand =>
        _clearToolsServerConsoleCommand ??= new ActionCommand(
            () => ServerSession.ClearLogs());

    public ActionCommand ViewToolsServerDiagnosticsCommand =>
        _viewToolsServerDiagnosticsCommand ??= new ActionCommand(
            () => _ = ViewToolsServerDiagnosticsAsync(),
            () => HasSelectedToolsServerProfile);

    public ActionCommand ExportToolsServerDiagnosticsCommand =>
        _exportToolsServerDiagnosticsCommand ??= new ActionCommand(
            ExportToolsServerDiagnostics,
            () => HasSelectedToolsServerProfile);

    public ActionCommand SaveToolsServerSettingsCommand =>
        _saveToolsServerSettingsCommand ??= new ActionCommand(
            SaveToolsServerSettings,
            () => HasSelectedToolsServerProfile && !_isToolsServerBusy);

    public ActionCommand SwitchToActiveBackgroundServerCommand =>
        _switchToActiveBackgroundServerCommand ??= new ActionCommand(
            SwitchToActiveBackgroundServer,
            () => ShowBackgroundRunningServerBanner);

    public ActionCommand StopActiveBackgroundServerCommand =>
        _stopActiveBackgroundServerCommand ??= new ActionCommand(
            () => _ = ServerSession.StopAsync(TimeSpan.FromSeconds(10)),
            () => _serverSessionManager is { IsActive: true });

    internal FrontendServerSessionManager ServerSession => EnsureServerSessionInitialized();

    public string ToolsServerCreateCardHeader => LT("shell.tools.server.cards.create");
    public string ToolsServerImportCardHeader => LT("shell.tools.server.cards.import");
    public string ToolsServerManageCardHeader => LT("shell.tools.server.cards.manage");
    public string ToolsServerConsoleCardHeader => LT("shell.tools.server.cards.console");
    public string ToolsServerSettingsCardHeader => LT("shell.tools.server.cards.settings");

    public string ToolsServerCreateDescription => LT("shell.tools.server.create.description");
    public string ToolsServerImportDescription => LT("shell.tools.server.create.import_description");
    public string ToolsServerCreateNameLabel => LT("shell.tools.server.create.name_label");
    public string ToolsServerCreateCoreLabel => LT("shell.tools.server.create.core_label");
    public string ToolsServerCreateVersionLabel => LT("shell.tools.server.create.version_label");
    public string ToolsServerCreatePortLabel => LT("shell.tools.server.create.port_label");
    public string ToolsServerCreateMemoryLabel => LT("shell.tools.server.create.memory_label");
    public string ToolsServerCreateLevelNameLabel => LT("shell.tools.server.create.level_name_label");
    public string ToolsServerCreateOnlineModeLabel => LT("shell.tools.server.create.online_mode_label");
    public string ToolsServerCreateEulaLabel => LT("shell.tools.server.create.eula_label");
    public string ToolsServerInstallOnlyButtonText => LT("shell.tools.server.create.install_only_button");
    public string ToolsServerCreateStartButtonText => LT("shell.tools.server.create.start_button");
    public string ToolsServerImportJarButtonText => LT("shell.tools.server.create.import_jar_button");
    public string ToolsServerImportFolderButtonText => LT("shell.tools.server.create.import_folder_button");

    public string ToolsServerLocalAddressLabel => LT("shell.tools.server.manage.local_address_label");
    public string ToolsServerLanAddressLabel => LT("shell.tools.server.manage.lan_address_label");
    public string ToolsServerRestartButtonText => LT("shell.tools.server.manage.restart_button");
    public string ToolsServerRenameButtonText => LT("shell.tools.server.manage.rename_button");
    public string ToolsServerJoinClientButtonText => LT("shell.tools.server.manage.join_client_button");
    public string ToolsServerCopyAddressButtonText => LT("shell.tools.server.manage.copy_address_button");
    public string ToolsServerOpenFolderButtonText => LT("shell.tools.server.manage.open_folder_button");
    public string ToolsServerOpenWorldButtonText => LT("shell.tools.server.manage.open_world_button");
    public string ToolsServerExportScriptButtonText => LT("shell.tools.server.manage.export_script_button");
    public string ToolsServerSwitchToRunningButtonText => LT("shell.tools.server.manage.switch_to_running_button");
    public string ToolsServerStopRunningButtonText => LT("shell.tools.server.manage.stop_button");

    public string ToolsServerConsoleCommandWatermark => LT("shell.tools.server.console.command_watermark");
    public string ToolsServerConsoleSendButtonText => LT("shell.tools.server.console.send_button");
    public string ToolsServerConsoleClearButtonText => LT("shell.tools.server.console.clear_button");
    public string ToolsServerViewDiagnosticsButtonText => LT("shell.tools.server.console.view_diagnostics_button");
    public string ToolsServerExportDiagnosticsButtonText => LT("shell.tools.server.console.export_diagnostics_button");

    public string ToolsServerSettingsJavaLabel => LT("shell.tools.server.settings.java_label");
    public string ToolsServerSettingsPortLabel => LT("shell.tools.server.settings.port_label");
    public string ToolsServerSettingsMemoryLabel => LT("shell.tools.server.settings.memory_label");
    public string ToolsServerSettingsMaxPlayersLabel => LT("shell.tools.server.settings.max_players_label");
    public string ToolsServerSettingsGameModeLabel => LT("shell.tools.server.settings.gamemode_label");
    public string ToolsServerSettingsDifficultyLabel => LT("shell.tools.server.settings.difficulty_label");
    public string ToolsServerSettingsLevelNameLabel => LT("shell.tools.server.settings.level_name_label");
    public string ToolsServerSettingsMotdLabel => LT("shell.tools.server.settings.motd_label");
    public string ToolsServerSettingsJvmArgsLabel => LT("shell.tools.server.settings.jvm_args_label");
    public string ToolsServerSettingsOnlineModeLabel => LT("shell.tools.server.settings.online_mode_label");
    public string ToolsServerSettingsEulaLabel => LT("shell.tools.server.settings.eula_label");
    public string ToolsServerSettingsSaveButtonText => LT("shell.tools.server.settings.save_button");

    public IReadOnlyList<string> ToolsServerCreateCoreOptions =>
    [
        LT("shell.tools.server.cores.vanilla"),
        LT("shell.tools.server.cores.paper"),
        LT("shell.tools.server.cores.fabric")
    ];

    public IReadOnlyList<string> ToolsServerGameModeOptions =>
    [
        LT("shell.tools.server.gamemodes.survival"),
        LT("shell.tools.server.gamemodes.creative"),
        LT("shell.tools.server.gamemodes.adventure"),
        LT("shell.tools.server.gamemodes.spectator")
    ];

    public IReadOnlyList<string> ToolsServerDifficultyOptions =>
    [
        LT("shell.tools.server.difficulties.peaceful"),
        LT("shell.tools.server.difficulties.easy"),
        LT("shell.tools.server.difficulties.normal"),
        LT("shell.tools.server.difficulties.hard")
    ];

    public bool HasSelectedToolsServerProfile => SelectedToolsServerProfile is not null;

    public string ToolsServerCreateName
    {
        get => _toolsServerCreateName;
        set
        {
            if (SetProperty(ref _toolsServerCreateName, value) && !_suppressToolsServerSelectionSync)
            {
                _toolsServerCreateNameEditedByUser = !string.IsNullOrWhiteSpace(value)
                    && !string.Equals(value.Trim(), BuildDefaultNewServerName(), StringComparison.Ordinal);
            }
        }
    }

    public int SelectedToolsServerCreateCoreIndex
    {
        get => _selectedToolsServerCreateCoreIndex;
        set
        {
            if (TryNormalizeSelectionIndex(value, CreateServerCoreKinds.Length, out var normalized)
                && SetProperty(ref _selectedToolsServerCreateCoreIndex, normalized))
            {
                SyncGeneratedServerNameIfNotEdited();
            }
        }
    }

    public int SelectedToolsServerCreateVersionIndex
    {
        get => _selectedToolsServerCreateVersionIndex;
        set
        {
            if (_suppressToolsServerSelectionSync)
            {
                return;
            }

            if (TryNormalizeSelectionIndex(value, ToolsServerCreateVersionOptions.Count, out var normalized)
                && SetProperty(ref _selectedToolsServerCreateVersionIndex, normalized))
            {
                SyncGeneratedServerNameIfNotEdited();
            }
        }
    }

    public string ToolsServerCreatePortText
    {
        get => _toolsServerCreatePortText;
        set => SetProperty(ref _toolsServerCreatePortText, value);
    }

    public string ToolsServerCreateMemoryMbText
    {
        get => _toolsServerCreateMemoryMbText;
        set => SetProperty(ref _toolsServerCreateMemoryMbText, value);
    }

    public string ToolsServerCreateLevelName
    {
        get => _toolsServerCreateLevelName;
        set => SetProperty(ref _toolsServerCreateLevelName, value);
    }

    public bool ToolsServerCreateOnlineMode
    {
        get => _toolsServerCreateOnlineMode;
        set => SetProperty(ref _toolsServerCreateOnlineMode, value);
    }

    public bool ToolsServerCreateAcceptEula
    {
        get => _toolsServerCreateAcceptEula;
        set => SetProperty(ref _toolsServerCreateAcceptEula, value);
    }

    public int SelectedToolsServerEditJavaIndex
    {
        get => _selectedToolsServerEditJavaIndex;
        set
        {
            if (_suppressToolsServerSelectionSync)
            {
                return;
            }

            if (TryNormalizeSelectionIndex(value, ToolsServerJavaOptions.Count, out var normalized))
            {
                SetProperty(ref _selectedToolsServerEditJavaIndex, normalized);
            }
        }
    }

    public string ToolsServerEditPortText
    {
        get => _toolsServerEditPortText;
        set
        {
            if (SetProperty(ref _toolsServerEditPortText, value))
            {
                RaisePropertyChanged(nameof(ToolsServerLocalAddressValue));
                RaisePropertyChanged(nameof(ToolsServerLanAddressValue));
            }
        }
    }

    public string ToolsServerEditMemoryMbText
    {
        get => _toolsServerEditMemoryMbText;
        set => SetProperty(ref _toolsServerEditMemoryMbText, value);
    }

    public string ToolsServerEditMaxPlayersText
    {
        get => _toolsServerEditMaxPlayersText;
        set => SetProperty(ref _toolsServerEditMaxPlayersText, value);
    }

    public int SelectedToolsServerEditGameModeIndex
    {
        get => _selectedToolsServerEditGameModeIndex;
        set
        {
            if (TryNormalizeSelectionIndex(value, ServerGameModeKeys.Length, out var normalized))
            {
                SetProperty(ref _selectedToolsServerEditGameModeIndex, normalized);
            }
        }
    }

    public int SelectedToolsServerEditDifficultyIndex
    {
        get => _selectedToolsServerEditDifficultyIndex;
        set
        {
            if (TryNormalizeSelectionIndex(value, ServerDifficultyKeys.Length, out var normalized))
            {
                SetProperty(ref _selectedToolsServerEditDifficultyIndex, normalized);
            }
        }
    }

    public string ToolsServerEditMotd
    {
        get => _toolsServerEditMotd;
        set => SetProperty(ref _toolsServerEditMotd, value);
    }

    public string ToolsServerEditLevelName
    {
        get => _toolsServerEditLevelName;
        set => SetProperty(ref _toolsServerEditLevelName, value);
    }

    public string ToolsServerEditCustomJvmArgs
    {
        get => _toolsServerEditCustomJvmArgs;
        set => SetProperty(ref _toolsServerEditCustomJvmArgs, value);
    }

    public bool ToolsServerEditOnlineMode
    {
        get => _toolsServerEditOnlineMode;
        set => SetProperty(ref _toolsServerEditOnlineMode, value);
    }

    public bool ToolsServerEditAcceptEula
    {
        get => _toolsServerEditAcceptEula;
        set => SetProperty(ref _toolsServerEditAcceptEula, value);
    }

    public string ToolsServerCommandInput
    {
        get => _toolsServerCommandInput;
        set
        {
            if (SetProperty(ref _toolsServerCommandInput, value))
            {
                _sendToolsServerCommandCommand?.NotifyCanExecuteChanged();
            }
        }
    }

    public bool IsSelectedToolsServerActive =>
        SelectedToolsServerProfile is { } profile
        && _serverSessionManager is { IsActive: true } session
        && string.Equals(session.ActiveServerId, profile.Metadata.Id, StringComparison.Ordinal);

    public bool IsSelectedToolsServerProcessInteractive =>
        IsSelectedToolsServerActive
        && _serverSessionManager is { State: MinecraftServerProcessState.Starting or MinecraftServerProcessState.Running };

    public bool ShowBackgroundRunningServerBanner =>
        !IsSelectedInstanceServer
        && _serverSessionManager is { IsActive: true };

    public string BackgroundRunningServerSummaryText =>
        _serverSessionManager is { IsActive: true } session
            ? LT("shell.tools.server.manage.background_running_banner", ("name", session.ActiveServerName ?? "Server"))
            : string.Empty;

    public string ToolsServerStatusBadgeText
    {
        get
        {
            return ResolveDisplayedServerState() switch
            {
                MinecraftServerProcessState.Preparing => LT("shell.tools.server.status.preparing"),
                MinecraftServerProcessState.Starting => LT("shell.tools.server.status.starting"),
                MinecraftServerProcessState.Running => LT("shell.tools.server.status.running"),
                MinecraftServerProcessState.Stopping => LT("shell.tools.server.status.stopping"),
                MinecraftServerProcessState.Faulted => LT("shell.tools.server.status.faulted"),
                _ => LT("shell.tools.server.status.stopped")
            };
        }
    }

    public IBrush ToolsServerStatusBadgeBrush
    {
        get
        {
            return ResolveDisplayedServerState() switch
            {
                MinecraftServerProcessState.Running => Brush.Parse("#1F8A4C"),
                MinecraftServerProcessState.Preparing or MinecraftServerProcessState.Starting => PclTheme.GetBrush("ColorBrush3", "#1370F3"),
                MinecraftServerProcessState.Stopping => Brush.Parse("#C97A10"),
                MinecraftServerProcessState.Faulted => PclTheme.GetBrush("ColorBrushRedLight", "#D33232"),
                _ => PclTheme.GetBrush("ColorBrushEntrySecondaryIdle", "#778190")
            };
        }
    }

    public string ToolsServerPrimaryActionButtonText
    {
        get
        {
            if (!IsSelectedToolsServerActive)
            {
                return LT("shell.tools.server.manage.start_button");
            }

            return _serverSessionManager?.State == MinecraftServerProcessState.Stopping
                ? LT("shell.tools.server.manage.force_stop_button")
                : LT("shell.tools.server.manage.stop_button");
        }
    }

    public PclButtonColorState ToolsServerPrimaryActionColorType =>
        IsSelectedToolsServerActive ? PclButtonColorState.Red : PclButtonColorState.Highlight;

    public string ToolsServerSelectedSummaryText
    {
        get
        {
            if (SelectedToolsServerProfile is not { } profile)
            {
                return string.Empty;
            }

            var coreTitle = FrontendInstanceCompositionService.ResolveServerCoreDisplayLabel(profile.Metadata, _i18n);
            var coreDetail = string.IsNullOrWhiteSpace(profile.Metadata.CoreVersion)
                || string.Equals(profile.Metadata.CoreVersion, coreTitle, StringComparison.OrdinalIgnoreCase)
                ? coreTitle
                : $"{coreTitle} ({profile.Metadata.CoreVersion})";
            return $"Minecraft {profile.Metadata.MinecraftVersion} • {coreDetail} • {profile.Metadata.DirectoryPath}";
        }
    }

    public string ToolsServerLocalAddressValue => $"127.0.0.1:{ParseServerPortOrDefault(ToolsServerEditPortText)}";

    public string ToolsServerLanAddressValue
    {
        get
        {
            _cachedToolsServerLanIp ??= FrontendServerSessionManager.TryResolvePrimaryLanIpv4Address() ?? string.Empty;
            return string.IsNullOrWhiteSpace(_cachedToolsServerLanIp)
                ? LT("shell.tools.server.manage.lan_unavailable")
                : $"{_cachedToolsServerLanIp}:{ParseServerPortOrDefault(ToolsServerEditPortText)}";
        }
    }

    public string ToolsServerConsoleText =>
        _serverSessionManager?.GetVisibleLogText(LT("shell.tools.server.console.empty"))
        ?? LT("shell.tools.server.console.empty");

    public bool ShowToolsServerDiagnosticsBanner =>
        HasSelectedToolsServerProfile
        && !IsSelectedToolsServerActive
        && _currentToolsServerDiagnostics is { HasCrashOrFault: true };

    public string ToolsServerDiagnosticsHeadlineText
    {
        get
        {
            if (_currentToolsServerDiagnostics is not { HasCrashOrFault: true } report)
            {
                return string.Empty;
            }

            var headline = string.IsNullOrWhiteSpace(report.Headline)
                ? LT("shell.tools.server.status.faulted")
                : report.Headline;
            return LT("shell.tools.server.diagnostics.banner_text", ("headline", headline));
        }
    }

    internal FrontendServerProfile? SelectedToolsServerProfile => _selectedServerInstanceProfile;

    internal void DisposeServerSession()
    {
        _serverSessionManager?.Dispose();
    }

    internal bool IsServerInstanceDirectoryRunning(string? instanceDirectory)
    {
        if (string.IsNullOrWhiteSpace(instanceDirectory) || _serverSessionManager is not { IsActive: true })
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(_activeRunningServerInstanceDirectory) &&
            string.Equals(
                Path.GetFullPath(_activeRunningServerInstanceDirectory),
                Path.GetFullPath(instanceDirectory),
                GetPathComparison()))
        {
            return true;
        }

        var profile = FrontendServerStorageService.TryLoadServerInstance(instanceDirectory);
        return profile is not null
               && string.Equals(_serverSessionManager.ActiveServerId, profile.Metadata.Id, StringComparison.Ordinal);
    }

    internal void SyncSelectedServerInstanceFromComposition()
    {
        if (_instanceComposition.Selection is { HasSelection: true, IsServer: true } selection)
        {
            _selectedServerInstanceProfile = FrontendServerStorageService.TryLoadServerInstance(selection.InstanceDirectory);
        }
        else
        {
            _selectedServerInstanceProfile = null;
        }

        RaisePropertyChanged(nameof(IsSelectedInstanceServer));
        RaisePropertyChanged(nameof(ShowClientInstanceSetupSections));
        RaisePropertyChanged(nameof(ShowLaunchHomepageContent));
        RaisePropertyChanged(nameof(ShowInstanceOverviewModsFolderShortcut));
        RaisePropertyChanged(nameof(ShowLaunchProfileSidebarSummary));
        RaisePropertyChanged(nameof(ShowLaunchProfileSidebarEmptyState));
        RaisePropertyChanged(nameof(HasSelectedToolsServerProfile));

        SyncSelectedToolsServerEditorFields();
        RaiseToolsServerStateProperties();
    }

    private void SwitchToActiveBackgroundServer()
    {
        if (string.IsNullOrWhiteSpace(_activeRunningServerInstanceName))
        {
            return;
        }

        RefreshSelectedInstanceSmoothly(_activeRunningServerInstanceName);
        if (_currentRoute.Page != LauncherFrontendPageKey.Launch)
        {
            NavigateTo(new LauncherFrontendRoute(LauncherFrontendPageKey.Launch), _activeRunningServerInstanceName);
        }
    }

    private void OpenToolsServerPage()
    {
        if (IsSelectedInstanceServer)
        {
            NavigateTo(
                new LauncherFrontendRoute(LauncherFrontendPageKey.Launch),
                _instanceComposition.Selection.InstanceName);
            return;
        }

        NavigateTo(
            new LauncherFrontendRoute(LauncherFrontendPageKey.Download, LauncherFrontendSubpageKey.DownloadServer),
            LT("shell.navigation.subpages.download_server.title"));
    }

    private async Task PromptAndImportServerFromInstanceSelectionAsync()
    {
        var choice = await _launcherActionService.PromptForChoiceAsync(
            LT("shell.instance_select.shortcuts.import_server.title"),
            LT("shell.tools.server.create.import_description"),
            [
                new PclChoiceDialogOption(
                    "jar",
                    LT("shell.tools.server.create.import_jar_button"),
                    LT("shell.tools.server.dialogs.import_jar_title")),
                new PclChoiceDialogOption(
                    "folder",
                    LT("shell.tools.server.create.import_folder_button"),
                    LT("shell.tools.server.dialogs.import_folder_title"))
            ],
            selectedId: "jar");

        if (string.Equals(choice, "jar", StringComparison.Ordinal))
        {
            await ImportToolsServerJarAsync();
        }
        else if (string.Equals(choice, "folder", StringComparison.Ordinal))
        {
            await ImportToolsServerFolderAsync();
        }
    }

    private FrontendServerSessionManager EnsureServerSessionInitialized()
    {
        if (_serverSessionManager is not null)
        {
            return _serverSessionManager;
        }

        var dispatcher = Dispatcher.UIThread;
        var manager = new FrontendServerSessionManager();
        manager.StateChanged += () => dispatcher.Post(RaiseToolsServerStateProperties);
        manager.LogUpdated += () => dispatcher.Post(() => RaisePropertyChanged(nameof(ToolsServerConsoleText)));
        manager.SignalDetected += (signal, _) => dispatcher.Post(() => HandleToolsServerLogSignal(signal));
        manager.ProcessExited += (exitCode, wasUserStop) => dispatcher.Post(() =>
        {
            if (wasUserStop || exitCode == 0)
            {
                _activeRunningServerInstanceDirectory = null;
                _activeRunningServerInstanceName = null;
                AddActivity(
                    LT("shell.navigation.subpages.download_server.title"),
                    LT("shell.tools.server.messages.stopped", ("name", SelectedToolsServerProfile?.Metadata.Name ?? "Server")));
            }
            else
            {
                AddFailureActivity(
                    LT("shell.navigation.subpages.download_server.title"),
                    $"ExitCode: {exitCode}");
            }

            RefreshSelectedToolsServerDiagnostics();
            RaiseToolsServerStateProperties();
        });

        _serverSessionManager = manager;
        return manager;
    }

    internal void InitializeToolsServerSurface(bool activateSurface = true)
    {
        var preferredInstanceVersion = ResolveSelectedClientInstanceVanillaVersion();

        if (!_toolsServerInitialized)
        {
            _toolsServerInitialized = true;
            PopulateServerVersionOptions(FrontendServerCatalogService.GetFallbackReleaseVersions(preferredInstanceVersion), preferredInstanceVersion);
            _suppressToolsServerSelectionSync = true;
            try
            {
                _toolsServerCreateName = BuildDefaultNewServerName();
                _toolsServerCreateNameEditedByUser = false;
            }
            finally
            {
                _suppressToolsServerSelectionSync = false;
            }
            RaisePropertyChanged(nameof(ToolsServerCreateName));
        }

        if (!activateSurface)
        {
            return;
        }

        EnsureServerSessionInitialized();
        if (!_toolsServerCatalogLoaded)
        {
            _toolsServerCatalogLoaded = true;
            _ = RefreshToolsServerVersionCatalogAsync(preferredInstanceVersion, forceRefresh: false);
        }

        SyncGeneratedServerNameIfNotEdited();
    }

    internal void RefreshToolsServerSurface()
    {
        _cachedToolsServerLanIp = null;
        var preferredInstanceVersion = ResolveSelectedClientInstanceVanillaVersion();
        _toolsServerCatalogLoaded = true;
        _ = RefreshToolsServerVersionCatalogAsync(preferredInstanceVersion, forceRefresh: true);
        AddActivity(
            LT("shell.navigation.subpages.download_server.title"),
            LT("shell.tools.test.refresh.activity"));
    }

    private async Task RefreshToolsServerVersionCatalogAsync(string? preferredVersion, bool forceRefresh)
    {
        var dispatcher = Dispatcher.UIThread;
        try
        {
            var currentSelectedVersion = SelectedCreateMinecraftVersion;
            var versions = await FrontendServerCatalogService.GetReleaseMinecraftVersionsAsync(
                SelectedDownloadSourceIndex,
                preferredVersion,
                forceRefresh);
            await dispatcher.InvokeAsync(() =>
            {
                if (_currentRoute is not { Page: LauncherFrontendPageKey.Download, Subpage: LauncherFrontendSubpageKey.DownloadServer })
                {
                    return;
                }

                PopulateServerVersionOptions(
                    versions,
                    string.IsNullOrWhiteSpace(currentSelectedVersion) ? preferredVersion : currentSelectedVersion);
                SyncGeneratedServerNameIfNotEdited();
            });
        }
        catch
        {
            // Offline fallback versions are already populated.
        }
    }

    private void PopulateServerVersionOptions(IReadOnlyList<string> versions, string? preferredSelection)
    {
        if (versions.Count == 0)
        {
            return;
        }

        _suppressToolsServerSelectionSync = true;
        try
        {
            ReplaceItems(ToolsServerCreateVersionOptions, versions);
            var matchIndex = !string.IsNullOrWhiteSpace(preferredSelection)
                ? versions.ToList().FindIndex(v => string.Equals(v, preferredSelection, StringComparison.OrdinalIgnoreCase))
                : 0;
            _selectedToolsServerCreateVersionIndex = matchIndex >= 0 ? matchIndex : 0;
        }
        finally
        {
            _suppressToolsServerSelectionSync = false;
        }

        RaisePropertyChanged(nameof(SelectedToolsServerCreateVersionIndex));
    }

    private void RefreshToolsServerJavaOptions(string? preferredJavaPath = null)
    {
        var currentSelectedPath = preferredJavaPath
            ?? (_selectedToolsServerEditJavaIndex >= 0 && _selectedToolsServerEditJavaIndex < _toolsServerJavaRuntimePaths.Count
                ? _toolsServerJavaRuntimePaths[_selectedToolsServerEditJavaIndex]
                : SelectedToolsServerProfile?.Metadata.JavaExecutablePath ?? string.Empty);

        _toolsServerJavaRuntimePaths.Clear();
        _toolsServerJavaRuntimePaths.Add(string.Empty);

        var displayItems = new List<string>
        {
            LT("shell.tools.server.settings.java_auto")
        };

        foreach (var runtime in LoadAvailableServerJavaRuntimes())
        {
            if (!runtime.IsEnabled)
            {
                continue;
            }

            _toolsServerJavaRuntimePaths.Add(runtime.ExecutablePath);
            var majorLabel = runtime.MajorVersion is { } major ? $"Java {major}" : runtime.DisplayName;
            displayItems.Add($"{majorLabel} — {runtime.ExecutablePath}");
        }

        if (!string.IsNullOrWhiteSpace(currentSelectedPath)
            && !_toolsServerJavaRuntimePaths.Contains(currentSelectedPath, StringComparer.OrdinalIgnoreCase))
        {
            _toolsServerJavaRuntimePaths.Add(currentSelectedPath);
            displayItems.Add(currentSelectedPath);
        }

        _suppressToolsServerSelectionSync = true;
        try
        {
            ReplaceItems(ToolsServerJavaOptions, displayItems);
            var nextIndex = string.IsNullOrWhiteSpace(currentSelectedPath)
                ? 0
                : _toolsServerJavaRuntimePaths.FindIndex(path => string.Equals(path, currentSelectedPath, StringComparison.OrdinalIgnoreCase));
            _selectedToolsServerEditJavaIndex = nextIndex >= 0 ? nextIndex : 0;
        }
        finally
        {
            _suppressToolsServerSelectionSync = false;
        }

        RaisePropertyChanged(nameof(SelectedToolsServerEditJavaIndex));
    }

    private void SyncSelectedToolsServerEditorFields()
    {
        if (SelectedToolsServerProfile is not { } profile)
        {
            _currentToolsServerDiagnostics = null;
            RaisePropertyChanged(nameof(ShowToolsServerDiagnosticsBanner));
            RaisePropertyChanged(nameof(ToolsServerDiagnosticsHeadlineText));
            return;
        }

        EnsureServerSessionInitialized();
        RefreshToolsServerJavaOptions(profile.Metadata.JavaExecutablePath);

        ToolsServerEditPortText = profile.Properties.ServerPort.ToString(CultureInfo.InvariantCulture);
        ToolsServerEditMemoryMbText = profile.Metadata.MaxMemoryMb.ToString(CultureInfo.InvariantCulture);
        ToolsServerEditMaxPlayersText = profile.Properties.MaxPlayers.ToString(CultureInfo.InvariantCulture);
        ToolsServerEditLevelName = profile.Properties.LevelName;
        ToolsServerEditMotd = profile.Properties.Motd;
        ToolsServerEditCustomJvmArgs = profile.Metadata.CustomJvmArguments;
        ToolsServerEditOnlineMode = profile.Properties.OnlineMode;
        ToolsServerEditAcceptEula = profile.Metadata.EulaAccepted;

        var gameModeIndex = Array.IndexOf(ServerGameModeKeys, MinecraftServerPropertiesService.NormalizeGameMode(profile.Properties.GameMode));
        _selectedToolsServerEditGameModeIndex = gameModeIndex >= 0 ? gameModeIndex : 0;
        RaisePropertyChanged(nameof(SelectedToolsServerEditGameModeIndex));

        var difficultyIndex = Array.IndexOf(ServerDifficultyKeys, MinecraftServerPropertiesService.NormalizeDifficulty(profile.Properties.Difficulty));
        _selectedToolsServerEditDifficultyIndex = difficultyIndex >= 0 ? difficultyIndex : 2;
        RaisePropertyChanged(nameof(SelectedToolsServerEditDifficultyIndex));

        RefreshSelectedToolsServerDiagnostics();
    }

    private async Task CreateServerInstanceCoreAsync(bool startImmediately)
    {
        if (_isToolsServerBusy)
        {
            return;
        }

        if (startImmediately && ServerSession.IsActive)
        {
            AvaloniaHintBus.Show(
                LT("shell.tools.server.messages.another_running", ("name", ServerSession.ActiveServerName ?? "Server")),
                AvaloniaHintTheme.Info);
            return;
        }

        var acceptedEula = ToolsServerCreateAcceptEula;
        if (startImmediately && !acceptedEula)
        {
            acceptedEula = await PromptForServerEulaAgreementAsync();
            if (!acceptedEula)
            {
                return;
            }
        }

        var coreKind = CreateServerCoreKinds[Math.Clamp(SelectedToolsServerCreateCoreIndex, 0, CreateServerCoreKinds.Length - 1)];
        var mcVersion = SelectedCreateMinecraftVersion;
        var serverName = string.IsNullOrWhiteSpace(ToolsServerCreateName)
            ? BuildDefaultNewServerName()
            : ToolsServerCreateName.Trim();
        var port = ParseServerPortOrDefault(ToolsServerCreatePortText);
        var memoryMb = ParseServerMemoryMbOrDefault(ToolsServerCreateMemoryMbText);
        var launcherDirectory = ResolveCurrentActiveLauncherDirectory();

        SetToolsServerBusy(true);
        string? createdDirectory = null;
        var profileSaved = false;
        try
        {
            createdDirectory = FrontendServerStorageService.AllocateServerInstanceDirectory(
                launcherDirectory,
                serverName);
            var allocatedInstanceName = Path.GetFileName(createdDirectory);

            var taskTitle = LT(
                "shell.tools.server.tasks.download_core_title",
                ("core", LocalizeServerCoreKind(coreKind)),
                ("version", mcVersion));

            ServerSession.ClearLogs();
            ServerSession.AppendSystemMessage(taskTitle);

            var downloadPlan = await FrontendServerCatalogService.PrepareCoreDownloadAsync(
                coreKind,
                mcVersion,
                createdDirectory,
                SelectedDownloadSourceIndex);

            var downloadTask = new FrontendManagedServerCoreDownloadTask(
                _i18n,
                taskTitle,
                downloadPlan,
                _launcherActionService.GetDownloadTransferOptions());
            TaskCenter.Register(downloadTask, start: false);
            await downloadTask.ExecuteAsync();

            var metadata = new MinecraftServerMetadata(
                Id: Guid.NewGuid().ToString("N"),
                Name: allocatedInstanceName,
                DirectoryPath: createdDirectory,
                CoreKind: coreKind,
                MinecraftVersion: mcVersion,
                CoreVersion: downloadPlan.CoreVersion,
                LaunchTarget: downloadPlan.TargetFileName,
                MaxMemoryMb: memoryMb,
                MinMemoryMb: Math.Min(512, memoryMb),
                JavaExecutablePath: string.Empty,
                CustomJvmArguments: string.Empty,
                UseNoGui: true,
                EulaAccepted: acceptedEula);

            var levelName = MinecraftServerPropertiesService.NormalizeLevelName(ToolsServerCreateLevelName);
            var properties = new MinecraftServerPropertiesSnapshot(
                ServerPort: port,
                OnlineMode: ToolsServerCreateOnlineMode,
                MaxPlayers: 20,
                GameMode: "survival",
                Difficulty: "normal",
                Motd: $"{allocatedInstanceName} - Powered by PCL-ME",
                LevelName: levelName);

            var savedProfile = FrontendServerStorageService.SaveServerInstance(createdDirectory, metadata, properties);
            profileSaved = true;

            _toolsServerCreateNameEditedByUser = false;
            SyncGeneratedServerNameIfNotEdited();
            ToolsServerCreateLevelName = "world";
            ToolsServerCreateAcceptEula = false;

            SelectAndActivateServerInstance(savedProfile);

            var createdMsg = LT("shell.tools.server.messages.created", ("name", savedProfile.Metadata.Name));
            AvaloniaHintBus.Show(createdMsg, AvaloniaHintTheme.Success);
            AddActivity(LT("shell.navigation.subpages.download_server.title"), createdMsg);

            NavigateTo(new LauncherFrontendRoute(LauncherFrontendPageKey.Launch), savedProfile.Metadata.Name);

            if (startImmediately)
            {
                await StartSelectedToolsServerCoreAsync(savedProfile, downloadPlan.RequiredJavaMajorVersion);
            }
        }
        catch (OperationCanceledException)
        {
            ServerSession.ResetFromPreparingIfIdle();
            if (!profileSaved)
            {
                CleanupEmptyServerDirectory(createdDirectory);
            }
        }
        catch (Exception ex)
        {
            ServerSession.ResetFromPreparingIfIdle(faulted: profileSaved, message: $"[PCL-ME] {ex.Message}");
            RefreshSelectedToolsServerDiagnostics();
            if (!profileSaved)
            {
                CleanupEmptyServerDirectory(createdDirectory);
            }

            AvaloniaHintBus.Show(ex.Message, AvaloniaHintTheme.Error);
            AddFailureActivity(LT("shell.navigation.subpages.download_server.title"), ex.Message);
        }
        finally
        {
            SetToolsServerBusy(false);
        }
    }

    private async Task ImportToolsServerJarAsync()
    {
        if (_isToolsServerBusy)
        {
            return;
        }

        string? selectedFile;
        try
        {
            selectedFile = await _launcherActionService.PickOpenFileAsync(
                LT("shell.tools.server.dialogs.import_jar_title"),
                "JAR",
                "*.jar");
        }
        catch (Exception ex)
        {
            AddFailureActivity(LT("shell.navigation.subpages.download_server.title"), ex.Message);
            return;
        }

        if (string.IsNullOrWhiteSpace(selectedFile))
        {
            return;
        }

        ImportToolsServerFromPath(selectedFile);
    }

    private async Task ImportToolsServerFolderAsync()
    {
        if (_isToolsServerBusy)
        {
            return;
        }

        string? selectedFolder;
        try
        {
            selectedFolder = await _launcherActionService.PickFolderAsync(
                LT("shell.tools.server.dialogs.import_folder_title"));
        }
        catch (Exception ex)
        {
            AddFailureActivity(LT("shell.navigation.subpages.download_server.title"), ex.Message);
            return;
        }

        if (string.IsNullOrWhiteSpace(selectedFolder))
        {
            return;
        }

        ImportToolsServerFromPath(selectedFolder);
    }

    internal FrontendServerProfile? ImportToolsServerFromPath(string targetPath, string? customName = null)
    {
        try
        {
            var launcherDirectory = ResolveCurrentActiveLauncherDirectory();
            var imported = FrontendServerStorageService.ImportIntoLauncherDirectory(
                launcherDirectory,
                targetPath,
                customName);

            SelectAndActivateServerInstance(imported);

            var importedMsg = LT("shell.tools.server.messages.imported", ("name", imported.Metadata.Name));
            AvaloniaHintBus.Show(importedMsg, AvaloniaHintTheme.Success);
            AddActivity(LT("shell.navigation.subpages.download_server.title"), importedMsg);

            NavigateTo(new LauncherFrontendRoute(LauncherFrontendPageKey.Launch), imported.Metadata.Name);
            return imported;
        }
        catch (Exception ex)
        {
            AvaloniaHintBus.Show(ex.Message, AvaloniaHintTheme.Error);
            AddFailureActivity(LT("shell.navigation.subpages.download_server.title"), ex.Message);
            return null;
        }
    }

    private void SelectAndActivateServerInstance(FrontendServerProfile profile)
    {
        var instanceName = Path.GetFileName(profile.ResolvedInstanceDirectory);
        _launcherActionService.PersistLocalValue("LaunchInstanceSelect", instanceName);
        ClearOptimisticLaunchInstanceName(raiseProperties: false);
        ReloadInstanceComposition();
        RefreshLaunchState();
        _selectedServerInstanceProfile = FrontendServerStorageService.TryLoadServerInstance(profile.ResolvedInstanceDirectory) ?? profile;
        SyncSelectedToolsServerEditorFields();
        RaiseLaunchInstanceDisplayProperties();
        RaiseToolsServerStateProperties();
    }

    internal async Task ToggleToolsServerRunStateAsync()
    {
        if (SelectedToolsServerProfile is not { } profile)
        {
            return;
        }

        if (IsSelectedToolsServerActive)
        {
            if (ServerSession.State == MinecraftServerProcessState.Stopping)
            {
                ServerSession.ForceStop();
                return;
            }

            await ServerSession.StopAsync(TimeSpan.FromSeconds(10));
            return;
        }

        if (ServerSession.IsActive)
        {
            AvaloniaHintBus.Show(
                LT("shell.tools.server.messages.another_running", ("name", ServerSession.ActiveServerName ?? "Server")),
                AvaloniaHintTheme.Info);
            return;
        }

        SetToolsServerBusy(true);
        try
        {
            var updatedProfile = BuildAndPersistEditedServerProfile(profile);
            await StartSelectedToolsServerCoreAsync(updatedProfile);
        }
        catch (OperationCanceledException)
        {
            ServerSession.ResetFromPreparingIfIdle();
        }
        catch (Exception ex)
        {
            ServerSession.ResetFromPreparingIfIdle(faulted: true, message: $"[PCL-ME] {ex.Message}");
            RefreshSelectedToolsServerDiagnostics();
            AvaloniaHintBus.Show(ex.Message, AvaloniaHintTheme.Error);
            AddFailureActivity(LT("shell.navigation.subpages.download_server.title"), ex.Message);
        }
        finally
        {
            SetToolsServerBusy(false);
        }
    }

    private async Task RestartToolsServerAsync()
    {
        if (_isToolsServerBusy || SelectedToolsServerProfile is not { } profile || !IsSelectedToolsServerProcessInteractive)
        {
            return;
        }

        SetToolsServerBusy(true);
        try
        {
            var updatedProfile = BuildAndPersistEditedServerProfile(profile);
            var restartingMessage = LT("shell.tools.server.messages.restarting", ("name", updatedProfile.Metadata.Name));
            ServerSession.AppendSystemMessage(restartingMessage);
            AddActivity(LT("shell.navigation.subpages.download_server.title"), restartingMessage);

            await ServerSession.StopAsync(TimeSpan.FromSeconds(12));
            await StartSelectedToolsServerCoreAsync(updatedProfile);
        }
        catch (OperationCanceledException)
        {
            ServerSession.ResetFromPreparingIfIdle();
        }
        catch (Exception ex)
        {
            ServerSession.ResetFromPreparingIfIdle(faulted: true, message: $"[PCL-ME] {ex.Message}");
            RefreshSelectedToolsServerDiagnostics();
            AvaloniaHintBus.Show(ex.Message, AvaloniaHintTheme.Error);
            AddFailureActivity(LT("shell.navigation.subpages.download_server.title"), ex.Message);
        }
        finally
        {
            SetToolsServerBusy(false);
        }
    }

    private async Task StartSelectedToolsServerCoreAsync(
        FrontendServerProfile profile,
        int? manifestRequiredJavaMajor = null)
    {
        var metadata = profile.Metadata;
        var properties = profile.Properties;

        if (!metadata.EulaAccepted && !MinecraftServerPropertiesService.ReadEulaAcceptedFromFile(
                Path.Combine(metadata.DirectoryPath, FrontendServerStorageService.EulaFileName)))
        {
            var accepted = await PromptForServerEulaAgreementAsync();
            if (!accepted)
            {
                return;
            }

            ToolsServerEditAcceptEula = true;
            metadata = metadata with { EulaAccepted = true };
            profile = FrontendServerStorageService.SaveServerInstance(profile.ResolvedInstanceDirectory, metadata, properties);
            _selectedServerInstanceProfile = profile;
        }
        else
        {
            MinecraftServerPropertiesService.WriteEulaFile(
                Path.Combine(metadata.DirectoryPath, FrontendServerStorageService.EulaFileName),
                accepted: true);
        }

        ServerSession.SetPreparingState(metadata.Id, metadata.Name);
        var javaPath = await ResolveOrDownloadJavaForServerAsync(metadata, manifestRequiredJavaMajor);
        if (string.IsNullOrWhiteSpace(javaPath))
        {
            ServerSession.ResetFromPreparingIfIdle();
            return;
        }

        var launchPlan = MinecraftServerLaunchPlanner.BuildLaunchPlan(
            metadata,
            javaPath,
            MinecraftServerLaunchPlanner.DetectCurrentPlatform());

        _activeRunningServerInstanceDirectory = profile.ResolvedInstanceDirectory;
        _activeRunningServerInstanceName = Path.GetFileName(profile.ResolvedInstanceDirectory);

        ServerSession.StartProcess(
            metadata.Id,
            metadata.Name,
            launchPlan,
            _launcherActionService.PlatformAdapter);

        IncrementServerInstanceLaunchCount(profile.ResolvedInstanceDirectory);

        AddActivity(
            LT("shell.navigation.subpages.download_server.title"),
            LT("shell.tools.server.messages.started", ("name", metadata.Name)));
    }

    private void IncrementServerInstanceLaunchCount(string instanceDirectory)
    {
        try
        {
            var instanceConfig = FrontendRuntimePaths.OpenInstanceConfigProvider(instanceDirectory);
            var currentCount = instanceConfig.Exists("VersionLaunchCount")
                ? instanceConfig.Get<int>("VersionLaunchCount")
                : 0;
            _launcherActionService.PersistInstanceValue(instanceDirectory, "VersionLaunchCount", Math.Max(0, currentCount) + 1);
        }
        catch
        {
        }
    }

    private async Task<string?> ResolveOrDownloadJavaForServerAsync(
        MinecraftServerMetadata metadata,
        int? manifestRequiredJavaMajor)
    {
        if (!string.IsNullOrWhiteSpace(metadata.JavaExecutablePath) && File.Exists(metadata.JavaExecutablePath))
        {
            return metadata.JavaExecutablePath;
        }

        var requirement = MinecraftServerLaunchPlanner.EvaluateJavaRequirement(
            metadata.MinecraftVersion,
            metadata.CoreKind,
            manifestRequiredJavaMajor);

        var compatibleRuntime = SelectBestServerJavaRuntime(LoadAvailableServerJavaRuntimes(), requirement);
        if (compatibleRuntime is not null)
        {
            return compatibleRuntime.ExecutablePath;
        }

        await FrontendJavaInventoryService.WarmPortableJavaScanCacheAsync();
        compatibleRuntime = SelectBestServerJavaRuntime(LoadAvailableServerJavaRuntimes(), requirement);
        if (compatibleRuntime is not null)
        {
            return compatibleRuntime.ExecutablePath;
        }

        var recommendedMajor = Math.Max(8, requirement.RecommendedMajorVersion);
        var confirmed = await _launcherActionService.ConfirmAsync(
            LT("shell.tools.server.dialogs.missing_java.title"),
            LT(
                "shell.tools.server.dialogs.missing_java.message",
                ("mc_version", metadata.MinecraftVersion),
                ("java_version", recommendedMajor)),
            LT(
                "shell.tools.server.dialogs.missing_java.download_button",
                ("java_version", recommendedMajor)));
        if (!confirmed)
        {
            return null;
        }

        var installPlan = await _launcherActionService.PrepareJavaRuntimeDownloadAsync(recommendedMajor);
        var result = await ExecuteManagedJavaRuntimeDownloadAsync(
            $"{SetupText.Java.DownloadButton} — {installPlan.DisplayName}",
            installPlan);
        var executablePath = _launcherActionService.GetJavaExecutablePath(result.RuntimeDirectory);
        var resolvedRuntime = await Task.Run(() => FrontendJavaInventoryService.TryResolveRuntime(
            executablePath,
            isEnabled: true,
            fallbackDisplayName: installPlan.DisplayName));
        resolvedRuntime ??= FrontendJavaInventoryService.CreateStoredRuntime(
            executablePath,
            installPlan.DisplayName,
            installPlan.VersionName,
            isEnabled: true,
            is64Bit: Is64BitMachineType(installPlan.RuntimeArchitecture),
            isJre: installPlan.IsJre,
            brand: installPlan.Brand,
            architecture: installPlan.RuntimeArchitecture);
        RegisterMaterializedJavaRuntime(resolvedRuntime);
        RefreshToolsServerJavaOptions();
        return executablePath;
    }

    private IReadOnlyList<FrontendStoredJavaRuntime> LoadAvailableServerJavaRuntimes()
    {
        var localConfig = _launcherActionService.RuntimePaths.OpenLocalConfigProvider();
        var rawJson = localConfig.Exists("LaunchArgumentJavaUser")
            ? localConfig.Get<string>("LaunchArgumentJavaUser")
            : "[]";
        var runtimes = FrontendJavaInventoryService.ParseAvailableRuntimes(rawJson).ToList();
        var seen = new HashSet<string>(runtimes.Select(r => r.ExecutablePath), StringComparer.OrdinalIgnoreCase);

        foreach (var candidate in _launcherActionService.GetDefaultJavaDetectionCandidates())
        {
            if (string.IsNullOrWhiteSpace(candidate) || !File.Exists(candidate) || !seen.Add(candidate))
            {
                continue;
            }

            if (FrontendJavaInventoryService.TryResolveRuntime(candidate) is { } hostRuntime)
            {
                runtimes.Add(hostRuntime);
            }
        }

        return runtimes;
    }

    private static FrontendStoredJavaRuntime? SelectBestServerJavaRuntime(
        IReadOnlyList<FrontendStoredJavaRuntime> runtimes,
        MinecraftLaunchJavaRequirementResult requirement)
    {
        return runtimes
            .Where(runtime => runtime.IsEnabled
                              && File.Exists(runtime.ExecutablePath)
                              && MinecraftServerLaunchPlanner.IsJavaMajorCompatible(runtime.MajorVersion, requirement))
            .OrderByDescending(runtime => runtime.MajorVersion == requirement.RecommendedMajorVersion)
            .ThenByDescending(runtime => runtime.Is64Bit ?? true)
            .ThenByDescending(runtime => runtime.MajorVersion ?? 0)
            .FirstOrDefault();
    }

    private void SaveToolsServerSettings()
    {
        if (SelectedToolsServerProfile is not { } profile)
        {
            return;
        }

        try
        {
            var updated = BuildAndPersistEditedServerProfile(profile);
            ReloadInstanceComposition(reloadDependentCompositions: false, initializeAllSurfaces: true);
            AvaloniaHintBus.Show(
                LT("shell.tools.server.messages.saved", ("name", updated.Metadata.Name)),
                AvaloniaHintTheme.Success);
            AddActivity(
                LT("shell.navigation.subpages.download_server.title"),
                LT("shell.tools.server.messages.saved", ("name", updated.Metadata.Name)));
        }
        catch (Exception ex)
        {
            AvaloniaHintBus.Show(ex.Message, AvaloniaHintTheme.Error);
            AddFailureActivity(LT("shell.navigation.subpages.download_server.title"), ex.Message);
        }
    }

    private FrontendServerProfile BuildAndPersistEditedServerProfile(FrontendServerProfile current)
    {
        var selectedJavaPath = _selectedToolsServerEditJavaIndex >= 0
                               && _selectedToolsServerEditJavaIndex < _toolsServerJavaRuntimePaths.Count
            ? _toolsServerJavaRuntimePaths[_selectedToolsServerEditJavaIndex]
            : current.Metadata.JavaExecutablePath;

        var maxMemory = ParseServerMemoryMbOrDefault(ToolsServerEditMemoryMbText);
        var updatedMetadata = current.Metadata with
        {
            MaxMemoryMb = maxMemory,
            MinMemoryMb = Math.Min(512, maxMemory),
            JavaExecutablePath = selectedJavaPath,
            CustomJvmArguments = ToolsServerEditCustomJvmArgs?.Trim() ?? string.Empty,
            EulaAccepted = ToolsServerEditAcceptEula
        };

        var normalizedLevelName = MinecraftServerPropertiesService.NormalizeLevelName(ToolsServerEditLevelName);
        ToolsServerEditLevelName = normalizedLevelName;

        var updatedProperties = new MinecraftServerPropertiesSnapshot(
            ServerPort: ParseServerPortOrDefault(ToolsServerEditPortText),
            OnlineMode: ToolsServerEditOnlineMode,
            MaxPlayers: ParseServerMaxPlayersOrDefault(ToolsServerEditMaxPlayersText),
            GameMode: ServerGameModeKeys[Math.Clamp(SelectedToolsServerEditGameModeIndex, 0, ServerGameModeKeys.Length - 1)],
            Difficulty: ServerDifficultyKeys[Math.Clamp(SelectedToolsServerEditDifficultyIndex, 0, ServerDifficultyKeys.Length - 1)],
            Motd: ToolsServerEditMotd ?? string.Empty,
            LevelName: normalizedLevelName);

        var saved = FrontendServerStorageService.SaveServerInstance(
            current.ResolvedInstanceDirectory,
            updatedMetadata,
            updatedProperties);
        _selectedServerInstanceProfile = saved;
        RaiseToolsServerStateProperties();
        return saved;
    }

    private async Task ExportToolsServerScriptAsync()
    {
        if (SelectedToolsServerProfile is not { } profile)
        {
            return;
        }

        try
        {
            var updated = BuildAndPersistEditedServerProfile(profile);
            var javaPath = !string.IsNullOrWhiteSpace(updated.Metadata.JavaExecutablePath)
                ? updated.Metadata.JavaExecutablePath
                : SelectBestServerJavaRuntime(
                      LoadAvailableServerJavaRuntimes(),
                      MinecraftServerLaunchPlanner.EvaluateJavaRequirement(
                          updated.Metadata.MinecraftVersion,
                          updated.Metadata.CoreKind))?.ExecutablePath
                  ?? _launcherActionService.PlatformAdapter.GetJavaExecutableFileName();

            var plan = MinecraftServerLaunchPlanner.BuildLaunchPlan(
                updated.Metadata,
                javaPath,
                MinecraftServerLaunchPlanner.DetectCurrentPlatform());
            var scriptPath = ServerSession.MaterializeStandaloneScript(plan, _launcherActionService.PlatformAdapter);
            var message = LT("shell.tools.server.messages.script_exported", ("path", scriptPath));
            AvaloniaHintBus.Show(message, AvaloniaHintTheme.Success);
            AddActivity(LT("shell.navigation.subpages.download_server.title"), message);
        }
        catch (Exception ex)
        {
            AvaloniaHintBus.Show(ex.Message, AvaloniaHintTheme.Error);
            AddFailureActivity(LT("shell.navigation.subpages.download_server.title"), ex.Message);
        }

        await Task.CompletedTask;
    }

    private async Task CopyToolsServerAddressAsync()
    {
        var address = ToolsServerLocalAddressValue;
        try
        {
            await _launcherActionService.SetClipboardTextAsync(address);
            var message = LT("shell.tools.server.messages.address_copied", ("address", address));
            AvaloniaHintBus.Show(message, AvaloniaHintTheme.Success);
            AddActivity(LT("shell.navigation.subpages.download_server.title"), message);
        }
        catch (Exception ex)
        {
            AddFailureActivity(LT("shell.navigation.subpages.download_server.title"), ex.Message);
        }
    }

    private void OpenToolsServerFolder()
    {
        if (SelectedToolsServerProfile is not { } profile)
        {
            return;
        }

        Directory.CreateDirectory(profile.Metadata.DirectoryPath);
        if (_launcherActionService.TryOpenExternalTarget(profile.Metadata.DirectoryPath, out var error))
        {
            AddActivity(LT("shell.navigation.subpages.download_server.title"), profile.Metadata.DirectoryPath);
        }
        else
        {
            AddFailureActivity(LT("shell.navigation.subpages.download_server.title"), error ?? profile.Metadata.DirectoryPath);
        }
    }

    internal void OpenToolsServerWorldFolder()
    {
        if (SelectedToolsServerProfile is not { } profile)
        {
            return;
        }

        var worldDirectory = MinecraftServerPropertiesService.ResolveWorldDirectoryPath(
            profile.Metadata.DirectoryPath,
            ToolsServerEditLevelName);
        Directory.CreateDirectory(worldDirectory);
        if (_launcherActionService.TryOpenExternalTarget(worldDirectory, out var error))
        {
            AddActivity(LT("shell.navigation.subpages.download_server.title"), worldDirectory);
        }
        else
        {
            AddFailureActivity(LT("shell.navigation.subpages.download_server.title"), error ?? worldDirectory);
        }
    }

    private void RefreshSelectedToolsServerDiagnostics()
    {
        if (SelectedToolsServerProfile is not { } profile)
        {
            _currentToolsServerDiagnostics = null;
        }
        else
        {
            _currentToolsServerDiagnostics = MinecraftServerDiagnosticsService.Inspect(
                profile.Metadata.DirectoryPath,
                _serverSessionManager?.GetLogLinesSnapshot(profile.Metadata.Id),
                _serverSessionManager?.GetLastExitCodeForServer(profile.Metadata.Id));
        }

        RaisePropertyChanged(nameof(ShowToolsServerDiagnosticsBanner));
        RaisePropertyChanged(nameof(ToolsServerDiagnosticsHeadlineText));
    }

    private async Task ViewToolsServerDiagnosticsAsync()
    {
        if (SelectedToolsServerProfile is not { } profile)
        {
            return;
        }

        RefreshSelectedToolsServerDiagnostics();
        var detail = _currentToolsServerDiagnostics?.DetailExcerpt;
        var body = string.IsNullOrWhiteSpace(detail)
            ? LT("shell.tools.server.diagnostics.empty")
            : detail;
        await ShowInAppAlertAsync(
            LT("shell.tools.server.diagnostics.dialog_title", ("name", profile.Metadata.Name)),
            body,
            T("common.actions.confirm"));
    }

    private void ExportToolsServerDiagnostics()
    {
        if (SelectedToolsServerProfile is not { } profile)
        {
            return;
        }

        try
        {
            RefreshSelectedToolsServerDiagnostics();
            var archivePath = Path.Combine(
                profile.Metadata.DirectoryPath,
                "diagnostics",
                $"server-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
            var exportedPath = MinecraftServerDiagnosticsService.ExportArchive(
                profile.Metadata.DirectoryPath,
                archivePath,
                profile.Metadata,
                _serverSessionManager?.GetLogLinesSnapshot(profile.Metadata.Id),
                _serverSessionManager?.GetLastExitCodeForServer(profile.Metadata.Id));

            var message = LT("shell.tools.server.messages.diagnostics_exported", ("path", exportedPath));
            AvaloniaHintBus.Show(message, AvaloniaHintTheme.Success);
            AddActivity(LT("shell.navigation.subpages.download_server.title"), message);
        }
        catch (Exception ex)
        {
            AvaloniaHintBus.Show(ex.Message, AvaloniaHintTheme.Error);
            AddFailureActivity(LT("shell.navigation.subpages.download_server.title"), ex.Message);
        }
    }

    private async Task JoinToolsServerWithClientAsync()
    {
        var launcherDirectory = ResolveCurrentActiveLauncherDirectory();
        var versionsDir = Path.Combine(launcherDirectory, "versions");
        var clientSnapshots = Directory.Exists(versionsDir)
            ? Directory.EnumerateDirectories(versionsDir, "*", SearchOption.TopDirectoryOnly)
                .Select(dir => BuildInstanceSelectionSnapshot(dir, string.Empty))
                .Where(s => s is { IsServer: false, IsBroken: false })
                .Select(s => s!)
                .OrderByDescending(s => s.IsStarred)
                .ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToArray()
            : [];

        if (clientSnapshots.Length == 0)
        {
            var msg = LT("shell.tools.server.messages.no_client_instance");
            AvaloniaHintBus.Show(msg, AvaloniaHintTheme.Info);
            AddActivity(LT("shell.navigation.subpages.download_server.title"), msg);
            return;
        }

        string? targetClientName;
        if (clientSnapshots.Length == 1)
        {
            targetClientName = clientSnapshots[0].Name;
        }
        else
        {
            targetClientName = await _launcherActionService.PromptForChoiceAsync(
                LT("shell.tools.server.manage.join_client_button"),
                LT("shell.tools.server.dialogs.pick_client_prompt"),
                clientSnapshots.Select(s => new PclChoiceDialogOption(s.Name, s.Name, s.Subtitle)).ToArray(),
                selectedId: clientSnapshots[0].Name);
        }

        if (string.IsNullOrWhiteSpace(targetClientName))
        {
            return;
        }

        var address = ToolsServerLocalAddressValue;
        try
        {
            RefreshSelectedInstanceSmoothly(targetClientName);
            await AwaitLatestSelectedInstanceRefreshAsync();
            InstanceServerAutoJoin = address;
            RefreshLaunchState();
            NavigateTo(new LauncherFrontendRoute(LauncherFrontendPageKey.Launch), address);
            await HandleLaunchRequestedAsync();
        }
        catch (Exception ex)
        {
            AddFailureActivity(LT("shell.navigation.subpages.download_server.title"), ex.Message);
        }
    }

    private async Task SendToolsServerConsoleCommandAsync()
    {
        var commandText = ToolsServerCommandInput;
        if (string.IsNullOrWhiteSpace(commandText))
        {
            return;
        }

        if (await ServerSession.SendCommandAsync(commandText))
        {
            ToolsServerCommandInput = string.Empty;
        }
    }

    private async Task<bool> PromptForServerEulaAgreementAsync()
    {
        return await _launcherActionService.ConfirmAsync(
            LT("shell.tools.server.dialogs.eula.title"),
            LT("shell.tools.server.dialogs.eula.message"),
            LT("shell.tools.server.dialogs.eula.accept_button"));
    }

    private void HandleToolsServerLogSignal(MinecraftServerLogSignal signal)
    {
        switch (signal)
        {
            case MinecraftServerLogSignal.Ready:
            {
                var readyMessage = LT("shell.tools.server.messages.ready", ("address", ToolsServerLocalAddressValue));
                AvaloniaHintBus.Show(readyMessage, AvaloniaHintTheme.Success);
                AddActivity(LT("shell.navigation.subpages.download_server.title"), readyMessage);
                break;
            }
            case MinecraftServerLogSignal.PortBindFailed:
            {
                var portMessage = LT(
                    "shell.tools.server.messages.port_bind_failed",
                    ("port", ParseServerPortOrDefault(ToolsServerEditPortText)));
                AvaloniaHintBus.Show(portMessage, AvaloniaHintTheme.Error);
                AddFailureActivity(LT("shell.navigation.subpages.download_server.title"), portMessage);
                break;
            }
        }
    }

    private void RefreshToolsServerLocalization()
    {
        RaisePropertyChanged(nameof(ToolsServerCreateCardHeader));
        RaisePropertyChanged(nameof(ToolsServerImportCardHeader));
        RaisePropertyChanged(nameof(ToolsServerManageCardHeader));
        RaisePropertyChanged(nameof(ToolsServerConsoleCardHeader));
        RaisePropertyChanged(nameof(ToolsServerSettingsCardHeader));
        RaisePropertyChanged(nameof(ToolsServerCreateDescription));
        RaisePropertyChanged(nameof(ToolsServerImportDescription));
        RaisePropertyChanged(nameof(ToolsServerCreateNameLabel));
        RaisePropertyChanged(nameof(ToolsServerCreateCoreLabel));
        RaisePropertyChanged(nameof(ToolsServerCreateVersionLabel));
        RaisePropertyChanged(nameof(ToolsServerCreatePortLabel));
        RaisePropertyChanged(nameof(ToolsServerCreateMemoryLabel));
        RaisePropertyChanged(nameof(ToolsServerCreateLevelNameLabel));
        RaisePropertyChanged(nameof(ToolsServerCreateOnlineModeLabel));
        RaisePropertyChanged(nameof(ToolsServerCreateEulaLabel));
        RaisePropertyChanged(nameof(ToolsServerInstallOnlyButtonText));
        RaisePropertyChanged(nameof(ToolsServerCreateStartButtonText));
        RaisePropertyChanged(nameof(ToolsServerImportJarButtonText));
        RaisePropertyChanged(nameof(ToolsServerImportFolderButtonText));
        RaisePropertyChanged(nameof(ToolsServerLocalAddressLabel));
        RaisePropertyChanged(nameof(ToolsServerLanAddressLabel));
        RaisePropertyChanged(nameof(ToolsServerRestartButtonText));
        RaisePropertyChanged(nameof(ToolsServerRenameButtonText));
        RaisePropertyChanged(nameof(ToolsServerJoinClientButtonText));
        RaisePropertyChanged(nameof(ToolsServerCopyAddressButtonText));
        RaisePropertyChanged(nameof(ToolsServerOpenFolderButtonText));
        RaisePropertyChanged(nameof(ToolsServerOpenWorldButtonText));
        RaisePropertyChanged(nameof(ToolsServerExportScriptButtonText));
        RaisePropertyChanged(nameof(ToolsServerSwitchToRunningButtonText));
        RaisePropertyChanged(nameof(ToolsServerStopRunningButtonText));
        RaisePropertyChanged(nameof(ToolsServerConsoleCommandWatermark));
        RaisePropertyChanged(nameof(ToolsServerConsoleSendButtonText));
        RaisePropertyChanged(nameof(ToolsServerConsoleClearButtonText));
        RaisePropertyChanged(nameof(ToolsServerViewDiagnosticsButtonText));
        RaisePropertyChanged(nameof(ToolsServerExportDiagnosticsButtonText));
        RaisePropertyChanged(nameof(ToolsServerSettingsJavaLabel));
        RaisePropertyChanged(nameof(ToolsServerSettingsPortLabel));
        RaisePropertyChanged(nameof(ToolsServerSettingsMemoryLabel));
        RaisePropertyChanged(nameof(ToolsServerSettingsMaxPlayersLabel));
        RaisePropertyChanged(nameof(ToolsServerSettingsGameModeLabel));
        RaisePropertyChanged(nameof(ToolsServerSettingsDifficultyLabel));
        RaisePropertyChanged(nameof(ToolsServerSettingsLevelNameLabel));
        RaisePropertyChanged(nameof(ToolsServerSettingsMotdLabel));
        RaisePropertyChanged(nameof(ToolsServerSettingsJvmArgsLabel));
        RaisePropertyChanged(nameof(ToolsServerSettingsOnlineModeLabel));
        RaisePropertyChanged(nameof(ToolsServerSettingsEulaLabel));
        RaisePropertyChanged(nameof(ToolsServerSettingsSaveButtonText));
        RaisePropertyChanged(nameof(ToolsServerCreateCoreOptions));
        RaisePropertyChanged(nameof(SelectedToolsServerCreateCoreIndex));
        RaisePropertyChanged(nameof(ToolsServerGameModeOptions));
        RaisePropertyChanged(nameof(SelectedToolsServerEditGameModeIndex));
        RaisePropertyChanged(nameof(ToolsServerDifficultyOptions));
        RaisePropertyChanged(nameof(SelectedToolsServerEditDifficultyIndex));

        if (_toolsServerCatalogLoaded || SelectedToolsServerProfile is not null)
        {
            RefreshToolsServerJavaOptions();
        }

        if (_toolsServerInitialized)
        {
            SyncGeneratedServerNameIfNotEdited();
        }

        RaiseToolsServerStateProperties();
    }

    private void RaiseToolsServerStateProperties()
    {
        RaisePropertyChanged(nameof(IsSelectedToolsServerActive));
        RaisePropertyChanged(nameof(IsSelectedToolsServerProcessInteractive));
        RaisePropertyChanged(nameof(ShowBackgroundRunningServerBanner));
        RaisePropertyChanged(nameof(BackgroundRunningServerSummaryText));
        RaisePropertyChanged(nameof(ToolsServerStatusBadgeText));
        RaisePropertyChanged(nameof(ToolsServerStatusBadgeBrush));
        RaisePropertyChanged(nameof(ToolsServerPrimaryActionButtonText));
        RaisePropertyChanged(nameof(ToolsServerPrimaryActionColorType));
        RaisePropertyChanged(nameof(LaunchButtonTitle));
        RaisePropertyChanged(nameof(ToolsServerSelectedSummaryText));
        RaisePropertyChanged(nameof(ToolsServerLocalAddressValue));
        RaisePropertyChanged(nameof(ToolsServerLanAddressValue));
        RaisePropertyChanged(nameof(ToolsServerConsoleText));
        RaisePropertyChanged(nameof(ShowToolsServerDiagnosticsBanner));
        RaisePropertyChanged(nameof(ToolsServerDiagnosticsHeadlineText));

        _launchCommand?.NotifyCanExecuteChanged();
        _createToolsServerOnlyCommand?.NotifyCanExecuteChanged();
        _createAndStartToolsServerCommand?.NotifyCanExecuteChanged();
        _importToolsServerJarCommand?.NotifyCanExecuteChanged();
        _importToolsServerFolderCommand?.NotifyCanExecuteChanged();
        _toggleToolsServerRunStateCommand?.NotifyCanExecuteChanged();
        _restartToolsServerCommand?.NotifyCanExecuteChanged();
        _renameToolsServerCommand?.NotifyCanExecuteChanged();
        _joinToolsServerWithClientCommand?.NotifyCanExecuteChanged();
        _copyToolsServerAddressCommand?.NotifyCanExecuteChanged();
        _openToolsServerFolderCommand?.NotifyCanExecuteChanged();
        _openToolsServerWorldFolderCommand?.NotifyCanExecuteChanged();
        _exportToolsServerScriptCommand?.NotifyCanExecuteChanged();
        _sendToolsServerCommandCommand?.NotifyCanExecuteChanged();
        _viewToolsServerDiagnosticsCommand?.NotifyCanExecuteChanged();
        _exportToolsServerDiagnosticsCommand?.NotifyCanExecuteChanged();
        _saveToolsServerSettingsCommand?.NotifyCanExecuteChanged();
        _switchToActiveBackgroundServerCommand?.NotifyCanExecuteChanged();
        _stopActiveBackgroundServerCommand?.NotifyCanExecuteChanged();
    }

    private void SetToolsServerBusy(bool value)
    {
        _isToolsServerBusy = value;
        RaiseToolsServerStateProperties();
    }

    private MinecraftServerProcessState ResolveDisplayedServerState()
    {
        if (SelectedToolsServerProfile is not { } profile || _serverSessionManager is null)
        {
            return MinecraftServerProcessState.Stopped;
        }

        return string.Equals(_serverSessionManager.ActiveServerId, profile.Metadata.Id, StringComparison.Ordinal)
            ? _serverSessionManager.State
            : MinecraftServerProcessState.Stopped;
    }

    private string LocalizeServerCoreKind(MinecraftServerCoreKind kind)
    {
        return kind switch
        {
            MinecraftServerCoreKind.Vanilla => LT("shell.tools.server.cores.vanilla"),
            MinecraftServerCoreKind.Paper => LT("shell.tools.server.cores.paper"),
            MinecraftServerCoreKind.Fabric => LT("shell.tools.server.cores.fabric"),
            MinecraftServerCoreKind.ForgeArgs => LT("shell.tools.server.cores.forge_args"),
            _ => LT("shell.tools.server.cores.custom_jar")
        };
    }

    private string SelectedCreateMinecraftVersion =>
        _selectedToolsServerCreateVersionIndex >= 0
        && _selectedToolsServerCreateVersionIndex < ToolsServerCreateVersionOptions.Count
            ? ToolsServerCreateVersionOptions[_selectedToolsServerCreateVersionIndex]
            : "1.21.4";

    private string ResolveCurrentActiveLauncherDirectory()
    {
        if (!string.IsNullOrWhiteSpace(_instanceComposition.Selection.LauncherDirectory))
        {
            return _instanceComposition.Selection.LauncherDirectory;
        }

        var localConfig = _launcherActionService.RuntimePaths.OpenLocalConfigProvider();
        var raw = localConfig.Exists("LaunchFolderSelect")
            ? localConfig.Get<string>("LaunchFolderSelect")
            : FrontendLauncherPathService.DefaultLauncherFolderRaw;
        return ResolveLauncherFolder(raw, _launcherActionService.RuntimePaths);
    }

    private string? ResolveSelectedClientInstanceVanillaVersion()
    {
        if (!_instanceComposition.Selection.HasSelection ||
            _instanceComposition.Selection.IsServer ||
            string.IsNullOrWhiteSpace(_instanceComposition.Selection.LauncherDirectory) ||
            string.IsNullOrWhiteSpace(_instanceComposition.Selection.InstanceName))
        {
            return null;
        }

        try
        {
            var profile = FrontendVersionManifestInspector.ReadProfile(
                _instanceComposition.Selection.LauncherDirectory,
                _instanceComposition.Selection.InstanceName);
            return string.IsNullOrWhiteSpace(profile.VanillaVersion) ? null : profile.VanillaVersion;
        }
        catch
        {
            return null;
        }
    }

    private void SyncGeneratedServerNameIfNotEdited()
    {
        if (_toolsServerCreateNameEditedByUser)
        {
            return;
        }

        _suppressToolsServerSelectionSync = true;
        try
        {
            _toolsServerCreateName = BuildDefaultNewServerName();
        }
        finally
        {
            _suppressToolsServerSelectionSync = false;
        }

        RaisePropertyChanged(nameof(ToolsServerCreateName));
    }

    private string BuildDefaultNewServerName()
    {
        var coreKind = CreateServerCoreKinds[Math.Clamp(_selectedToolsServerCreateCoreIndex, 0, CreateServerCoreKinds.Length - 1)];
        var coreLabel = coreKind switch
        {
            MinecraftServerCoreKind.Paper => "Paper",
            MinecraftServerCoreKind.Fabric => "Fabric",
            _ => "Vanilla"
        };
        return $"{coreLabel} {SelectedCreateMinecraftVersion} Server";
    }

    private static int ParseServerPortOrDefault(string? rawPort)
    {
        return int.TryParse(rawPort?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
               && parsed is >= 1 and <= 65535
            ? parsed
            : 25565;
    }

    private static int ParseServerMemoryMbOrDefault(string? rawMemory)
    {
        return int.TryParse(rawMemory?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? Math.Clamp(parsed, 512, 131072)
            : 2048;
    }

    private static int ParseServerMaxPlayersOrDefault(string? rawMaxPlayers)
    {
        return int.TryParse(rawMaxPlayers?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? Math.Clamp(parsed, 1, 100000)
            : 20;
    }

    private static void CleanupEmptyServerDirectory(string? directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
        {
            return;
        }

        try
        {
            if (!Directory.EnumerateFileSystemEntries(directoryPath).Any())
            {
                Directory.Delete(directoryPath, recursive: false);
            }
        }
        catch
        {
        }
    }
}

internal sealed class FrontendManagedServerCoreDownloadTask(
    II18nService i18n,
    string title,
    FrontendServerCoreDownloadPlan plan,
    FrontendDownloadTransferOptions transferOptions)
    : ITask, ITaskProgressive, ITaskProgressStatus, ITaskCancelable
{
    private readonly CancellationTokenSource _cancellation = new();
    private TaskProgressStatusSnapshot _progressStatus = new("0%", i18n.T("launch.dialog.download_speed.zero"), 1, null);
    private double _progress;

    public string Title { get; } = title;

    public TaskProgressStatusSnapshot ProgressStatus => _progressStatus;

    public event TaskStateEvent StateChanged = delegate { };
    public event TaskProgressEvent ProgressChanged = delegate { };
    public event TaskProgressStatusEvent ProgressStatusChanged = delegate { };

    public void Cancel()
    {
        if (_cancellation.IsCancellationRequested)
        {
            return;
        }

        _cancellation.Cancel();
        StateChanged(TaskState.Running, i18n.T("download.install.workflow.tasks.canceling"));
    }

    public async Task ExecuteAsync(CancellationToken cancelToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancelToken, _cancellation.Token);
        StateChanged(TaskState.Running, plan.TargetFileName);

        try
        {
            await FrontendServerCatalogService.DownloadCoreAsync(
                plan,
                transferOptions,
                (bytes, speed) =>
                {
                    _progress = Math.Clamp(bytes / (45d * 1024d * 1024d), 0.05d, 0.95d);
                    ProgressChanged(_progress);
                    _progressStatus = new TaskProgressStatusSnapshot(
                        $"{Math.Round(_progress * 100, 0)}%",
                        speed > 0 ? $"{FormatSpeed(speed)}/s" : i18n.T("launch.dialog.download_speed.zero"),
                        1,
                        null);
                    ProgressStatusChanged(_progressStatus);
                },
                linked.Token);

            _progress = 1d;
            ProgressChanged(1d);
            _progressStatus = new TaskProgressStatusSnapshot("100%", i18n.T("launch.dialog.download_speed.zero"), 0, null);
            ProgressStatusChanged(_progressStatus);
            StateChanged(TaskState.Success, plan.TargetFilePath);
        }
        catch (OperationCanceledException)
        {
            StateChanged(TaskState.Canceled, i18n.T("download.install.workflow.tasks.canceled"));
            throw;
        }
        catch (Exception ex)
        {
            StateChanged(TaskState.Failed, ex.Message);
            throw;
        }
    }

    private static string FormatSpeed(double bytesPerSecond)
    {
        return bytesPerSecond switch
        {
            >= 1024d * 1024d => $"{bytesPerSecond / (1024d * 1024d):0.##} MB",
            >= 1024d => $"{bytesPerSecond / 1024d:0.#} KB",
            _ => $"{bytesPerSecond:0} B"
        };
    }
}
