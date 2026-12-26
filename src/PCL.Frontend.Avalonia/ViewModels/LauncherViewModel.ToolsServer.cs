using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Threading;
using PCL.Core.App.Essentials;
using PCL.Core.App.Tasks;
using PCL.Core.Minecraft.Launch;
using PCL.Core.Minecraft.Server;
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
    private bool _toolsServerInitialized;
    private bool _toolsServerCatalogLoaded;
    private bool _isToolsServerBusy;
    private bool _isToolsServerCreateExpanded = true;
    private bool _suppressToolsServerSelectionSync;

    private readonly List<FrontendServerProfile> _toolsServerProfiles = [];
    private readonly List<string> _toolsServerJavaRuntimePaths = [""];
    private int _selectedToolsServerProfileIndex = -1;

    private string _toolsServerCreateName = string.Empty;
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
    private ActionCommand? _deleteToolsServerCommand;
    private ActionCommand? _sendToolsServerCommandCommand;
    private ActionCommand? _clearToolsServerConsoleCommand;
    private ActionCommand? _viewToolsServerDiagnosticsCommand;
    private ActionCommand? _exportToolsServerDiagnosticsCommand;
    private ActionCommand? _saveToolsServerSettingsCommand;

    public ObservableCollection<string> ToolsServerProfileDisplayOptions { get; } = [];
    public ObservableCollection<string> ToolsServerCreateVersionOptions { get; } = [];
    public ObservableCollection<string> ToolsServerJavaOptions { get; } = [];

    public ActionCommand CreateAndStartToolsServerCommand =>
        _createAndStartToolsServerCommand ??= new ActionCommand(
            () => _ = CreateAndStartToolsServerAsync(),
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
            () => HasSelectedToolsServerProfile && (!_isToolsServerBusy || ServerSession.IsActive));

    public ActionCommand RestartToolsServerCommand =>
        _restartToolsServerCommand ??= new ActionCommand(
            () => _ = RestartToolsServerAsync(),
            () => IsSelectedToolsServerProcessInteractive && !_isToolsServerBusy);

    public ActionCommand RenameToolsServerCommand =>
        _renameToolsServerCommand ??= new ActionCommand(
            () => _ = RenameToolsServerAsync(),
            () => HasSelectedToolsServerProfile && !_isToolsServerBusy);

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

    public ActionCommand DeleteToolsServerCommand =>
        _deleteToolsServerCommand ??= new ActionCommand(
            () => _ = DeleteToolsServerAsync(),
            () => HasSelectedToolsServerProfile && !_isToolsServerBusy && !IsSelectedToolsServerActive);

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

    internal FrontendServerSessionManager ServerSession => EnsureServerSessionInitialized();

    public string ToolsServerCreateCardHeader => LT("shell.tools.server.cards.create");
    public string ToolsServerManageCardHeader => LT("shell.tools.server.cards.manage");
    public string ToolsServerConsoleCardHeader => LT("shell.tools.server.cards.console");
    public string ToolsServerSettingsCardHeader => LT("shell.tools.server.cards.settings");

    public string ToolsServerCreateDescription => LT("shell.tools.server.create.description");
    public string ToolsServerCreateNameLabel => LT("shell.tools.server.create.name_label");
    public string ToolsServerCreateCoreLabel => LT("shell.tools.server.create.core_label");
    public string ToolsServerCreateVersionLabel => LT("shell.tools.server.create.version_label");
    public string ToolsServerCreatePortLabel => LT("shell.tools.server.create.port_label");
    public string ToolsServerCreateMemoryLabel => LT("shell.tools.server.create.memory_label");
    public string ToolsServerCreateLevelNameLabel => LT("shell.tools.server.create.level_name_label");
    public string ToolsServerCreateOnlineModeLabel => LT("shell.tools.server.create.online_mode_label");
    public string ToolsServerCreateEulaLabel => LT("shell.tools.server.create.eula_label");
    public string ToolsServerCreateStartButtonText => LT("shell.tools.server.create.start_button");
    public string ToolsServerImportJarButtonText => LT("shell.tools.server.create.import_jar_button");
    public string ToolsServerImportFolderButtonText => LT("shell.tools.server.create.import_folder_button");

    public string ToolsServerManageServerLabel => LT("shell.tools.server.manage.server_label");
    public string ToolsServerLocalAddressLabel => LT("shell.tools.server.manage.local_address_label");
    public string ToolsServerLanAddressLabel => LT("shell.tools.server.manage.lan_address_label");
    public string ToolsServerRestartButtonText => LT("shell.tools.server.manage.restart_button");
    public string ToolsServerRenameButtonText => LT("shell.tools.server.manage.rename_button");
    public string ToolsServerJoinClientButtonText => LT("shell.tools.server.manage.join_client_button");
    public string ToolsServerCopyAddressButtonText => LT("shell.tools.server.manage.copy_address_button");
    public string ToolsServerOpenFolderButtonText => LT("shell.tools.server.manage.open_folder_button");
    public string ToolsServerOpenWorldButtonText => LT("shell.tools.server.manage.open_world_button");
    public string ToolsServerExportScriptButtonText => LT("shell.tools.server.manage.export_script_button");
    public string ToolsServerDeleteButtonText => LT("shell.tools.server.manage.delete_button");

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

    public bool HasSavedServers => _toolsServerProfiles.Count > 0;
    public bool HasSelectedToolsServerProfile => SelectedToolsServerProfile is not null;

    public bool IsToolsServerCreateExpanded
    {
        get => !HasSavedServers || _isToolsServerCreateExpanded;
        set => SetProperty(ref _isToolsServerCreateExpanded, value);
    }

    public string ToolsServerCreateName
    {
        get => _toolsServerCreateName;
        set => SetProperty(ref _toolsServerCreateName, value);
    }

    public int SelectedToolsServerCreateCoreIndex
    {
        get => _selectedToolsServerCreateCoreIndex;
        set
        {
            if (TryNormalizeSelectionIndex(value, CreateServerCoreKinds.Length, out var normalized))
            {
                SetProperty(ref _selectedToolsServerCreateCoreIndex, normalized);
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

            if (TryNormalizeSelectionIndex(value, ToolsServerCreateVersionOptions.Count, out var normalized))
            {
                SetProperty(ref _selectedToolsServerCreateVersionIndex, normalized);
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

    public int SelectedToolsServerProfileIndex
    {
        get => _selectedToolsServerProfileIndex;
        set
        {
            if (_suppressToolsServerSelectionSync)
            {
                return;
            }

            if (_toolsServerProfiles.Count == 0)
            {
                SetProperty(ref _selectedToolsServerProfileIndex, -1);
                return;
            }

            if (!TryNormalizeSelectionIndex(value, _toolsServerProfiles.Count, out var normalized))
            {
                return;
            }

            if (SetProperty(ref _selectedToolsServerProfileIndex, normalized))
            {
                var selected = SelectedToolsServerProfile;
                FrontendServerStorageService.PersistSelectedServerId(
                    _launcherActionService.RuntimePaths,
                    selected?.Metadata.Id);
                SyncSelectedToolsServerEditorFields();
                RaiseToolsServerStateProperties();
            }
        }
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
        && ServerSession.IsActive
        && string.Equals(ServerSession.ActiveServerId, profile.Metadata.Id, StringComparison.Ordinal);

    public bool IsSelectedToolsServerProcessInteractive =>
        IsSelectedToolsServerActive
        && ServerSession.State is MinecraftServerProcessState.Starting or MinecraftServerProcessState.Running;

    public string ToolsServerStatusBadgeText
    {
        get
        {
            var effectiveState = ResolveDisplayedServerState();
            return effectiveState switch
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

            return ServerSession.State == MinecraftServerProcessState.Stopping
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

            var coreTitle = LocalizeServerCoreKind(profile.Metadata.CoreKind);
            var coreDetail = string.IsNullOrWhiteSpace(profile.Metadata.CoreVersion)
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

    public string ToolsServerConsoleText => ServerSession.GetVisibleLogText(LT("shell.tools.server.console.empty"));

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

    internal FrontendServerProfile? SelectedToolsServerProfile =>
        _selectedToolsServerProfileIndex >= 0 && _selectedToolsServerProfileIndex < _toolsServerProfiles.Count
            ? _toolsServerProfiles[_selectedToolsServerProfileIndex]
            : null;

    internal void DisposeServerSession()
    {
        _serverSessionManager?.Dispose();
    }

    private void OpenToolsServerPage()
    {
        NavigateTo(
            new LauncherFrontendRoute(LauncherFrontendPageKey.Tools, LauncherFrontendSubpageKey.ToolsServer),
            LT("shell.navigation.subpages.tools_server.title"));
    }

    private FrontendServerSessionManager EnsureServerSessionInitialized()
    {
        if (_serverSessionManager is not null)
        {
            return _serverSessionManager;
        }

        var manager = new FrontendServerSessionManager();
        manager.StateChanged += () => Dispatcher.UIThread.Post(RaiseToolsServerStateProperties);
        manager.LogUpdated += () => Dispatcher.UIThread.Post(() => RaisePropertyChanged(nameof(ToolsServerConsoleText)));
        manager.SignalDetected += (signal, _) => Dispatcher.UIThread.Post(() => HandleToolsServerLogSignal(signal));
        manager.ProcessExited += (exitCode, wasUserStop) => Dispatcher.UIThread.Post(() =>
        {
            RefreshSelectedToolsServerDiagnostics();
            if (wasUserStop || exitCode == 0)
            {
                AddActivity(
                    LT("shell.navigation.subpages.tools_server.title"),
                    LT("shell.tools.server.messages.stopped", ("name", SelectedToolsServerProfile?.Metadata.Name ?? "Server")));
            }
            else
            {
                AddFailureActivity(
                    LT("shell.navigation.subpages.tools_server.title"),
                    $"ExitCode: {exitCode}");
            }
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
            if (string.IsNullOrWhiteSpace(_toolsServerCreateName))
            {
                _toolsServerCreateName = BuildDefaultNewServerName();
            }

            PopulateServerVersionOptions(FrontendServerCatalogService.GetFallbackReleaseVersions(preferredInstanceVersion), preferredInstanceVersion);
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

        RefreshToolsServerJavaOptions();
        ReloadToolsServerProfiles(preferredSelectedId: FrontendServerStorageService.ReadSelectedServerId(_launcherActionService.RuntimePaths));
    }

    internal void RefreshToolsServerSurface()
    {
        _cachedToolsServerLanIp = null;
        var preferredInstanceVersion = ResolveSelectedClientInstanceVanillaVersion();
        RefreshToolsServerJavaOptions();
        ReloadToolsServerProfiles(preferredSelectedId: SelectedToolsServerProfile?.Metadata.Id);
        _ = RefreshToolsServerVersionCatalogAsync(preferredInstanceVersion, forceRefresh: true);
        AddActivity(
            LT("shell.navigation.subpages.tools_server.title"),
            LT("shell.tools.test.refresh.activity"));
    }

    private async Task RefreshToolsServerVersionCatalogAsync(string? preferredVersion, bool forceRefresh)
    {
        try
        {
            var currentSelectedVersion = SelectedCreateMinecraftVersion;
            var versions = await FrontendServerCatalogService.GetReleaseMinecraftVersionsAsync(
                SelectedDownloadSourceIndex,
                preferredVersion,
                forceRefresh);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (_currentRoute is not { Page: LauncherFrontendPageKey.Tools, Subpage: LauncherFrontendSubpageKey.ToolsServer })
                {
                    return;
                }

                PopulateServerVersionOptions(
                    versions,
                    string.IsNullOrWhiteSpace(currentSelectedVersion) ? preferredVersion : currentSelectedVersion);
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

    internal void ReloadToolsServerProfiles(string? preferredSelectedId = null)
    {
        var loaded = FrontendServerStorageService.LoadProfiles(_launcherActionService.RuntimePaths);
        _toolsServerProfiles.Clear();
        _toolsServerProfiles.AddRange(loaded);

        _suppressToolsServerSelectionSync = true;
        try
        {
            ReplaceItems(
                ToolsServerProfileDisplayOptions,
                _toolsServerProfiles.Select(FormatServerProfileDisplayOption));

            if (_toolsServerProfiles.Count == 0)
            {
                _selectedToolsServerProfileIndex = -1;
                _isToolsServerCreateExpanded = true;
            }
            else
            {
                var targetId = preferredSelectedId ?? ServerSession.ActiveServerId;
                var matchIndex = !string.IsNullOrWhiteSpace(targetId)
                    ? _toolsServerProfiles.FindIndex(p => string.Equals(p.Metadata.Id, targetId, StringComparison.Ordinal))
                    : 0;
                _selectedToolsServerProfileIndex = matchIndex >= 0 ? matchIndex : 0;
                FrontendServerStorageService.PersistSelectedServerId(
                    _launcherActionService.RuntimePaths,
                    SelectedToolsServerProfile?.Metadata.Id);
            }
        }
        finally
        {
            _suppressToolsServerSelectionSync = false;
        }

        RaisePropertyChanged(nameof(HasSavedServers));
        RaisePropertyChanged(nameof(HasSelectedToolsServerProfile));
        RaisePropertyChanged(nameof(SelectedToolsServerProfileIndex));
        RaisePropertyChanged(nameof(IsToolsServerCreateExpanded));
        SyncSelectedToolsServerEditorFields();
        RaiseToolsServerStateProperties();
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

    private async Task CreateAndStartToolsServerAsync()
    {
        if (_isToolsServerBusy)
        {
            return;
        }

        if (ServerSession.IsActive)
        {
            AvaloniaHintBus.Show(
                LT("shell.tools.server.messages.another_running", ("name", ServerSession.ActiveServerName ?? "Server")),
                AvaloniaHintTheme.Info);
            return;
        }

        var acceptedEula = ToolsServerCreateAcceptEula || await PromptForServerEulaAgreementAsync();
        if (!acceptedEula)
        {
            return;
        }

        var coreKind = CreateServerCoreKinds[Math.Clamp(SelectedToolsServerCreateCoreIndex, 0, CreateServerCoreKinds.Length - 1)];
        var mcVersion = SelectedCreateMinecraftVersion;
        var serverName = string.IsNullOrWhiteSpace(ToolsServerCreateName)
            ? $"{LocalizeServerCoreKind(coreKind)} {mcVersion}"
            : ToolsServerCreateName.Trim();
        var port = ParseServerPortOrDefault(ToolsServerCreatePortText);
        var memoryMb = ParseServerMemoryMbOrDefault(ToolsServerCreateMemoryMbText);

        SetToolsServerBusy(true);
        string? createdDirectory = null;
        var profileSaved = false;
        try
        {
            createdDirectory = FrontendServerStorageService.AllocateManagedServerDirectory(
                _launcherActionService.RuntimePaths,
                serverName);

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
                Name: serverName,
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
                EulaAccepted: true);

            var levelName = MinecraftServerPropertiesService.NormalizeLevelName(ToolsServerCreateLevelName);
            var properties = new MinecraftServerPropertiesSnapshot(
                ServerPort: port,
                OnlineMode: ToolsServerCreateOnlineMode,
                MaxPlayers: 20,
                GameMode: "survival",
                Difficulty: "normal",
                Motd: $"{serverName} - Powered by PCL-ME",
                LevelName: levelName);

            var savedProfile = FrontendServerStorageService.SaveProfile(metadata, properties, isManagedDirectory: true);
            profileSaved = true;
            _isToolsServerCreateExpanded = false;
            ToolsServerCreateName = BuildDefaultNewServerName();
            ToolsServerCreateLevelName = "world";
            ToolsServerCreateAcceptEula = false;
            ReloadToolsServerProfiles(preferredSelectedId: savedProfile.Metadata.Id);

            AddActivity(
                LT("shell.navigation.subpages.tools_server.title"),
                LT("shell.tools.server.messages.created", ("name", savedProfile.Metadata.Name)));

            await StartSelectedToolsServerCoreAsync(savedProfile, downloadPlan.RequiredJavaMajorVersion);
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
            AddFailureActivity(LT("shell.navigation.subpages.tools_server.title"), ex.Message);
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
            AddFailureActivity(LT("shell.navigation.subpages.tools_server.title"), ex.Message);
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
            AddFailureActivity(LT("shell.navigation.subpages.tools_server.title"), ex.Message);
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
            var imported = FrontendServerStorageService.ImportExistingTarget(
                _launcherActionService.RuntimePaths,
                targetPath,
                customName);
            _isToolsServerCreateExpanded = false;
            ReloadToolsServerProfiles(preferredSelectedId: imported.Metadata.Id);
            AvaloniaHintBus.Show(
                LT("shell.tools.server.messages.imported", ("name", imported.Metadata.Name)),
                AvaloniaHintTheme.Success);
            AddActivity(
                LT("shell.navigation.subpages.tools_server.title"),
                LT("shell.tools.server.messages.imported", ("name", imported.Metadata.Name)));
            return imported;
        }
        catch (Exception ex)
        {
            AvaloniaHintBus.Show(ex.Message, AvaloniaHintTheme.Error);
            AddFailureActivity(LT("shell.navigation.subpages.tools_server.title"), ex.Message);
            return null;
        }
    }

    private async Task ToggleToolsServerRunStateAsync()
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
            AddFailureActivity(LT("shell.navigation.subpages.tools_server.title"), ex.Message);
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
            AddActivity(LT("shell.navigation.subpages.tools_server.title"), restartingMessage);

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
            AddFailureActivity(LT("shell.navigation.subpages.tools_server.title"), ex.Message);
        }
        finally
        {
            SetToolsServerBusy(false);
        }
    }

    private async Task RenameToolsServerAsync()
    {
        if (_isToolsServerBusy || SelectedToolsServerProfile is not { } profile)
        {
            return;
        }

        string? inputName;
        try
        {
            inputName = await _launcherActionService.PromptForTextAsync(
                LT("shell.tools.server.dialogs.rename.title"),
                LT("shell.tools.server.dialogs.rename.prompt"),
                profile.Metadata.Name,
                LT("shell.tools.server.manage.rename_button"));
        }
        catch (Exception ex)
        {
            AddFailureActivity(LT("shell.navigation.subpages.tools_server.title"), ex.Message);
            return;
        }

        var trimmed = inputName?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed) ||
            string.Equals(trimmed, profile.Metadata.Name, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            var renamed = FrontendServerStorageService.RenameProfile(profile, trimmed);
            ServerSession.UpdateActiveServerName(renamed.Metadata.Id, renamed.Metadata.Name);
            UpdateCachedToolsServerProfile(renamed);
            var message = LT("shell.tools.server.messages.renamed", ("name", renamed.Metadata.Name));
            AvaloniaHintBus.Show(message, AvaloniaHintTheme.Success);
            AddActivity(LT("shell.navigation.subpages.tools_server.title"), message);
        }
        catch (Exception ex)
        {
            AvaloniaHintBus.Show(ex.Message, AvaloniaHintTheme.Error);
            AddFailureActivity(LT("shell.navigation.subpages.tools_server.title"), ex.Message);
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
            profile = FrontendServerStorageService.SaveProfile(metadata, properties, profile.IsManagedDirectory);
            UpdateCachedToolsServerProfile(profile);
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

        ServerSession.StartProcess(
            metadata.Id,
            metadata.Name,
            launchPlan,
            _launcherActionService.PlatformAdapter);

        AddActivity(
            LT("shell.navigation.subpages.tools_server.title"),
            LT("shell.tools.server.messages.started", ("name", metadata.Name)));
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
            AvaloniaHintBus.Show(
                LT("shell.tools.server.messages.saved", ("name", updated.Metadata.Name)),
                AvaloniaHintTheme.Success);
            AddActivity(
                LT("shell.navigation.subpages.tools_server.title"),
                LT("shell.tools.server.messages.saved", ("name", updated.Metadata.Name)));
        }
        catch (Exception ex)
        {
            AvaloniaHintBus.Show(ex.Message, AvaloniaHintTheme.Error);
            AddFailureActivity(LT("shell.navigation.subpages.tools_server.title"), ex.Message);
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

        var saved = FrontendServerStorageService.SaveProfile(
            updatedMetadata,
            updatedProperties,
            current.IsManagedDirectory);
        UpdateCachedToolsServerProfile(saved);
        return saved;
    }

    private void UpdateCachedToolsServerProfile(FrontendServerProfile updated)
    {
        var index = _toolsServerProfiles.FindIndex(p => string.Equals(p.Metadata.Id, updated.Metadata.Id, StringComparison.Ordinal));
        if (index < 0)
        {
            return;
        }

        _toolsServerProfiles[index] = updated;
        if (index < ToolsServerProfileDisplayOptions.Count)
        {
            _suppressToolsServerSelectionSync = true;
            try
            {
                ToolsServerProfileDisplayOptions[index] = FormatServerProfileDisplayOption(updated);
            }
            finally
            {
                _suppressToolsServerSelectionSync = false;
            }
        }

        RaiseToolsServerStateProperties();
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
            AddActivity(LT("shell.navigation.subpages.tools_server.title"), message);
        }
        catch (Exception ex)
        {
            AvaloniaHintBus.Show(ex.Message, AvaloniaHintTheme.Error);
            AddFailureActivity(LT("shell.navigation.subpages.tools_server.title"), ex.Message);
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
            AddActivity(LT("shell.navigation.subpages.tools_server.title"), message);
        }
        catch (Exception ex)
        {
            AddFailureActivity(LT("shell.navigation.subpages.tools_server.title"), ex.Message);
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
            AddActivity(LT("shell.navigation.subpages.tools_server.title"), profile.Metadata.DirectoryPath);
        }
        else
        {
            AddFailureActivity(LT("shell.navigation.subpages.tools_server.title"), error ?? profile.Metadata.DirectoryPath);
        }
    }

    private void OpenToolsServerWorldFolder()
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
            AddActivity(LT("shell.navigation.subpages.tools_server.title"), worldDirectory);
        }
        else
        {
            AddFailureActivity(LT("shell.navigation.subpages.tools_server.title"), error ?? worldDirectory);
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
                ServerSession.GetLogLinesSnapshot(profile.Metadata.Id),
                ServerSession.GetLastExitCodeForServer(profile.Metadata.Id));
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
                ServerSession.GetLogLinesSnapshot(profile.Metadata.Id),
                ServerSession.GetLastExitCodeForServer(profile.Metadata.Id));

            var message = LT("shell.tools.server.messages.diagnostics_exported", ("path", exportedPath));
            AvaloniaHintBus.Show(message, AvaloniaHintTheme.Success);
            AddActivity(LT("shell.navigation.subpages.tools_server.title"), message);
        }
        catch (Exception ex)
        {
            AvaloniaHintBus.Show(ex.Message, AvaloniaHintTheme.Error);
            AddFailureActivity(LT("shell.navigation.subpages.tools_server.title"), ex.Message);
        }
    }

    private async Task JoinToolsServerWithClientAsync()
    {
        if (!_instanceComposition.Selection.HasSelection)
        {
            var msg = LT("shell.tools.server.messages.no_client_instance");
            AvaloniaHintBus.Show(msg, AvaloniaHintTheme.Info);
            AddActivity(LT("shell.navigation.subpages.tools_server.title"), msg);
            return;
        }

        var address = ToolsServerLocalAddressValue;
        try
        {
            InstanceServerAutoJoin = address;
            RefreshLaunchState();
            NavigateTo(
                new LauncherFrontendRoute(LauncherFrontendPageKey.Launch),
                address);
            await HandleLaunchRequestedAsync();
        }
        catch (Exception ex)
        {
            AddFailureActivity(LT("shell.navigation.subpages.tools_server.title"), ex.Message);
        }
    }

    private async Task DeleteToolsServerAsync()
    {
        if (SelectedToolsServerProfile is not { } profile || IsSelectedToolsServerActive)
        {
            return;
        }

        var confirmed = await _launcherActionService.ConfirmAsync(
            LT("shell.tools.server.dialogs.delete.title"),
            LT(
                "shell.tools.server.dialogs.delete.message",
                ("name", profile.Metadata.Name),
                ("path", profile.Metadata.DirectoryPath)),
            LT("shell.tools.server.manage.delete_button"),
            isDanger: true);
        if (!confirmed)
        {
            return;
        }

        try
        {
            FrontendServerStorageService.DeleteServer(
                _launcherActionService.RuntimePaths,
                profile,
                deleteFilesIfExternal: false);
            ReloadToolsServerProfiles();
            var message = LT("shell.tools.server.messages.deleted", ("name", profile.Metadata.Name));
            AvaloniaHintBus.Show(message, AvaloniaHintTheme.Info);
            AddActivity(LT("shell.navigation.subpages.tools_server.title"), message);
        }
        catch (Exception ex)
        {
            AvaloniaHintBus.Show(ex.Message, AvaloniaHintTheme.Error);
            AddFailureActivity(LT("shell.navigation.subpages.tools_server.title"), ex.Message);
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
                AddActivity(LT("shell.navigation.subpages.tools_server.title"), readyMessage);
                break;
            }
            case MinecraftServerLogSignal.PortBindFailed:
            {
                var portMessage = LT(
                    "shell.tools.server.messages.port_bind_failed",
                    ("port", ParseServerPortOrDefault(ToolsServerEditPortText)));
                AvaloniaHintBus.Show(portMessage, AvaloniaHintTheme.Error);
                AddFailureActivity(LT("shell.navigation.subpages.tools_server.title"), portMessage);
                break;
            }
        }
    }

    private void RefreshToolsServerLocalization()
    {
        RaisePropertyChanged(nameof(ToolsServerCreateCardHeader));
        RaisePropertyChanged(nameof(ToolsServerManageCardHeader));
        RaisePropertyChanged(nameof(ToolsServerConsoleCardHeader));
        RaisePropertyChanged(nameof(ToolsServerSettingsCardHeader));
        RaisePropertyChanged(nameof(ToolsServerCreateDescription));
        RaisePropertyChanged(nameof(ToolsServerCreateNameLabel));
        RaisePropertyChanged(nameof(ToolsServerCreateCoreLabel));
        RaisePropertyChanged(nameof(ToolsServerCreateVersionLabel));
        RaisePropertyChanged(nameof(ToolsServerCreatePortLabel));
        RaisePropertyChanged(nameof(ToolsServerCreateMemoryLabel));
        RaisePropertyChanged(nameof(ToolsServerCreateLevelNameLabel));
        RaisePropertyChanged(nameof(ToolsServerCreateOnlineModeLabel));
        RaisePropertyChanged(nameof(ToolsServerCreateEulaLabel));
        RaisePropertyChanged(nameof(ToolsServerCreateStartButtonText));
        RaisePropertyChanged(nameof(ToolsServerImportJarButtonText));
        RaisePropertyChanged(nameof(ToolsServerImportFolderButtonText));
        RaisePropertyChanged(nameof(ToolsServerManageServerLabel));
        RaisePropertyChanged(nameof(ToolsServerLocalAddressLabel));
        RaisePropertyChanged(nameof(ToolsServerLanAddressLabel));
        RaisePropertyChanged(nameof(ToolsServerRestartButtonText));
        RaisePropertyChanged(nameof(ToolsServerRenameButtonText));
        RaisePropertyChanged(nameof(ToolsServerJoinClientButtonText));
        RaisePropertyChanged(nameof(ToolsServerCopyAddressButtonText));
        RaisePropertyChanged(nameof(ToolsServerOpenFolderButtonText));
        RaisePropertyChanged(nameof(ToolsServerOpenWorldButtonText));
        RaisePropertyChanged(nameof(ToolsServerExportScriptButtonText));
        RaisePropertyChanged(nameof(ToolsServerDeleteButtonText));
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

        if (_toolsServerCatalogLoaded)
        {
            RefreshToolsServerJavaOptions();
            _suppressToolsServerSelectionSync = true;
            try
            {
                ReplaceItems(
                    ToolsServerProfileDisplayOptions,
                    _toolsServerProfiles.Select(FormatServerProfileDisplayOption));
            }
            finally
            {
                _suppressToolsServerSelectionSync = false;
            }

            RaisePropertyChanged(nameof(SelectedToolsServerProfileIndex));
        }

        RaiseToolsServerStateProperties();
    }

    private void RaiseToolsServerStateProperties()
    {
        RaisePropertyChanged(nameof(IsSelectedToolsServerActive));
        RaisePropertyChanged(nameof(IsSelectedToolsServerProcessInteractive));
        RaisePropertyChanged(nameof(ToolsServerStatusBadgeText));
        RaisePropertyChanged(nameof(ToolsServerStatusBadgeBrush));
        RaisePropertyChanged(nameof(ToolsServerPrimaryActionButtonText));
        RaisePropertyChanged(nameof(ToolsServerPrimaryActionColorType));
        RaisePropertyChanged(nameof(ToolsServerSelectedSummaryText));
        RaisePropertyChanged(nameof(ToolsServerLocalAddressValue));
        RaisePropertyChanged(nameof(ToolsServerLanAddressValue));
        RaisePropertyChanged(nameof(ToolsServerConsoleText));
        RaisePropertyChanged(nameof(ShowToolsServerDiagnosticsBanner));
        RaisePropertyChanged(nameof(ToolsServerDiagnosticsHeadlineText));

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
        _deleteToolsServerCommand?.NotifyCanExecuteChanged();
        _sendToolsServerCommandCommand?.NotifyCanExecuteChanged();
        _viewToolsServerDiagnosticsCommand?.NotifyCanExecuteChanged();
        _exportToolsServerDiagnosticsCommand?.NotifyCanExecuteChanged();
        _saveToolsServerSettingsCommand?.NotifyCanExecuteChanged();
    }

    private void SetToolsServerBusy(bool value)
    {
        _isToolsServerBusy = value;
        RaiseToolsServerStateProperties();
    }

    private MinecraftServerProcessState ResolveDisplayedServerState()
    {
        if (SelectedToolsServerProfile is not { } profile)
        {
            return MinecraftServerProcessState.Stopped;
        }

        return string.Equals(ServerSession.ActiveServerId, profile.Metadata.Id, StringComparison.Ordinal)
            ? ServerSession.State
            : MinecraftServerProcessState.Stopped;
    }

    private string FormatServerProfileDisplayOption(FrontendServerProfile profile)
    {
        return $"{profile.Metadata.Name} ({LocalizeServerCoreKind(profile.Metadata.CoreKind)} {profile.Metadata.MinecraftVersion})";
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

    private string? ResolveSelectedClientInstanceVanillaVersion()
    {
        if (!_instanceComposition.Selection.HasSelection ||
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

    private string BuildDefaultNewServerName()
    {
        var baseDefault = LT("shell.tools.server.create.name_default");
        return _instanceComposition.Selection.HasSelection && !string.IsNullOrWhiteSpace(_instanceComposition.Selection.InstanceName)
            ? $"{_instanceComposition.Selection.InstanceName} Server"
            : baseDefault;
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
