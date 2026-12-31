using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using PCL.Core.Minecraft.Server;

namespace PCL.Frontend.Avalonia.Workflows;

internal sealed class FrontendServerSessionManager : IDisposable
{
    private const int MaxLogLineCount = 600;
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly object _syncRoot = new();
    private readonly List<string> _logLines = [];
    private ActiveProcessRun? _activeRun;
    private StreamWriter? _standardInput;
    private string? _activeServerId;
    private string? _activeServerName;
    private MinecraftServerProcessState _state = MinecraftServerProcessState.Stopped;
    private int? _lastExitCode;
    private string? _lastExitedServerId;
    private bool _stopRequestedByUser;
    private bool _disposed;

    public event Action? StateChanged;
    public event Action? LogUpdated;
    public event Action<MinecraftServerLogSignal, string>? SignalDetected;
    public event Action<int, bool>? ProcessExited;

    public string? ActiveServerId
    {
        get
        {
            lock (_syncRoot)
            {
                return _activeServerId;
            }
        }
    }

    public string? ActiveServerName
    {
        get
        {
            lock (_syncRoot)
            {
                return _activeServerName;
            }
        }
    }

    public MinecraftServerProcessState State
    {
        get
        {
            lock (_syncRoot)
            {
                return _state;
            }
        }
    }

    public bool IsActive
    {
        get
        {
            lock (_syncRoot)
            {
                return _state is MinecraftServerProcessState.Preparing
                    or MinecraftServerProcessState.Starting
                    or MinecraftServerProcessState.Running
                    or MinecraftServerProcessState.Stopping;
            }
        }
    }

    public int LogLineCount
    {
        get
        {
            lock (_syncRoot)
            {
                return _logLines.Count;
            }
        }
    }

    public int? GetLastExitCodeForServer(string? serverId)
    {
        if (string.IsNullOrWhiteSpace(serverId))
        {
            return null;
        }

        lock (_syncRoot)
        {
            return string.Equals(_lastExitedServerId, serverId, StringComparison.Ordinal)
                ? _lastExitCode
                : null;
        }
    }

    public IReadOnlyList<string> GetLogLinesSnapshot(string? serverId = null)
    {
        lock (_syncRoot)
        {
            if (!string.IsNullOrWhiteSpace(serverId) &&
                !string.Equals(_activeServerId ?? _lastExitedServerId, serverId, StringComparison.Ordinal))
            {
                return [];
            }

            return _logLines.ToArray();
        }
    }

    public void UpdateActiveServerName(string serverId, string newServerName)
    {
        lock (_syncRoot)
        {
            if (string.Equals(_activeServerId, serverId, StringComparison.Ordinal))
            {
                _activeServerName = newServerName;
            }
        }
    }

    public void SetPreparingState(string serverId, string serverName, string? initialLogMessage = null)
    {
        lock (_syncRoot)
        {
            EnsureNotRunning_NoLock();
            _activeServerId = serverId;
            _activeServerName = serverName;
            _stopRequestedByUser = false;
            _state = MinecraftServerProcessState.Preparing;
            if (!string.IsNullOrWhiteSpace(initialLogMessage))
            {
                AppendLogLine_NoLock(initialLogMessage);
            }
        }

        StateChanged?.Invoke();
        if (!string.IsNullOrWhiteSpace(initialLogMessage))
        {
            LogUpdated?.Invoke();
        }
    }

    public void ResetFromPreparingIfIdle(bool faulted = false, string? message = null)
    {
        var logAdded = false;
        lock (_syncRoot)
        {
            if (_activeRun is not null && !HasProcessExitedSafe(_activeRun.Process))
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(message))
            {
                AppendLogLine_NoLock(message);
                logAdded = true;
            }

            _state = faulted ? MinecraftServerProcessState.Faulted : MinecraftServerProcessState.Stopped;
            if (!faulted)
            {
                _activeServerId = null;
                _activeServerName = null;
            }
        }

        if (logAdded)
        {
            LogUpdated?.Invoke();
        }

        StateChanged?.Invoke();
    }

    public string MaterializeStandaloneScript(MinecraftServerLaunchPlan plan, FrontendPlatformAdapter platformAdapter)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(platformAdapter);

        Directory.CreateDirectory(plan.WorkingDirectory);
        var scriptPath = Path.Combine(plan.WorkingDirectory, plan.StandaloneScriptFileName);
        File.WriteAllText(scriptPath, plan.StandaloneScriptContent, Utf8NoBom);
        platformAdapter.EnsureFileExecutable(scriptPath);
        return scriptPath;
    }

    public void StartProcess(
        string serverId,
        string serverName,
        MinecraftServerLaunchPlan plan,
        FrontendPlatformAdapter platformAdapter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serverId);
        ArgumentException.ThrowIfNullOrWhiteSpace(serverName);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(platformAdapter);

        var startInfo = new ProcessStartInfo
        {
            FileName = plan.JavaExecutablePath,
            WorkingDirectory = plan.WorkingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8NoBom,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var argument in plan.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        var process = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = true
        };
        var run = new ActiveProcessRun(serverId, serverName, process);
        process.Exited += (_, _) => run.ExitedSignal.TrySetResult(true);

        lock (_syncRoot)
        {
            if (_activeRun is not null && !HasProcessExitedSafe(_activeRun.Process))
            {
                process.Dispose();
                throw new InvalidOperationException("Another local server session is already running.");
            }

            _activeServerId = serverId;
            _activeServerName = serverName;
            _lastExitCode = null;
            _lastExitedServerId = serverId;
            _stopRequestedByUser = false;
            _state = MinecraftServerProcessState.Starting;

            try
            {
                if (!process.Start())
                {
                    _state = MinecraftServerProcessState.Faulted;
                    process.Dispose();
                    throw new InvalidOperationException("The operating system did not start the Java server process.");
                }
            }
            catch
            {
                _state = MinecraftServerProcessState.Faulted;
                process.Dispose();
                throw;
            }

            _activeRun = run;
            _standardInput = process.StandardInput;
            _standardInput.AutoFlush = true;
            AppendLogLine_NoLock($"[PCL-ME] Starting '{serverName}' ({plan.JavaExecutablePath} {string.Join(' ', plan.Arguments)})");

            var stdoutTask = Task.Run(() => PumpReaderAsync(run, process.StandardOutput, isError: false));
            var stderrTask = Task.Run(() => PumpReaderAsync(run, process.StandardError, isError: true));
            run.CompletionTask = SuperviseProcessRunAsync(run, stdoutTask, stderrTask);
        }

        LogUpdated?.Invoke();
        StateChanged?.Invoke();
    }

    public async Task<bool> SendCommandAsync(string rawCommand)
    {
        var command = MinecraftServerLaunchPlanner.NormalizeConsoleCommand(rawCommand);
        if (string.IsNullOrWhiteSpace(command))
        {
            return false;
        }

        StreamWriter? writer;
        lock (_syncRoot)
        {
            if (_activeRun is null || HasProcessExitedSafe(_activeRun.Process) || _standardInput is null)
            {
                return false;
            }

            writer = _standardInput;
            if (string.Equals(command, "stop", StringComparison.OrdinalIgnoreCase))
            {
                _stopRequestedByUser = true;
                _state = MinecraftServerProcessState.Stopping;
            }

            AppendLogLine_NoLock($"> {command}");
        }

        LogUpdated?.Invoke();
        StateChanged?.Invoke();

        try
        {
            await writer.WriteLineAsync(command).ConfigureAwait(false);
            await writer.FlushAsync().ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public async Task StopAsync(TimeSpan gracefulTimeout)
    {
        ActiveProcessRun? run;
        StreamWriter? writer;
        var transitionedIdleWithoutProcess = false;

        lock (_syncRoot)
        {
            run = _activeRun;
            writer = _standardInput;
            if (run is null)
            {
                if (_state != MinecraftServerProcessState.Stopped || _activeServerId is not null || _activeServerName is not null)
                {
                    _state = MinecraftServerProcessState.Stopped;
                    _activeServerId = null;
                    _activeServerName = null;
                    transitionedIdleWithoutProcess = true;
                }
            }
            else if (HasProcessExitedSafe(run.Process))
            {
                _stopRequestedByUser = true;
            }
            else
            {
                _stopRequestedByUser = true;
                _state = MinecraftServerProcessState.Stopping;
                AppendLogLine_NoLock("[PCL-ME] Sending 'stop' to server...");
            }
        }

        if (run is null)
        {
            if (transitionedIdleWithoutProcess)
            {
                StateChanged?.Invoke();
            }

            return;
        }

        if (HasProcessExitedSafe(run.Process))
        {
            await run.CompletionTask.ConfigureAwait(false);
            FinalizeProcessRun(run);
            return;
        }

        LogUpdated?.Invoke();
        StateChanged?.Invoke();

        try
        {
            if (writer is not null)
            {
                await writer.WriteLineAsync("stop").ConfigureAwait(false);
                await writer.FlushAsync().ConfigureAwait(false);
            }
        }
        catch
        {
            // Fall through to wait/kill if stdin pipe is closed.
        }

        try
        {
            using var cts = new CancellationTokenSource(gracefulTimeout);
            await run.Process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            ForceKillProcess(run.Process);
            WaitForKilledProcessExitSafe(run.Process);
        }
        catch
        {
            ForceKillProcess(run.Process);
            WaitForKilledProcessExitSafe(run.Process);
        }

        await run.CompletionTask.ConfigureAwait(false);
        FinalizeProcessRun(run);
    }

    public void ForceStop()
    {
        ActiveProcessRun? run;
        var transitionedIdleWithoutProcess = false;
        lock (_syncRoot)
        {
            run = _activeRun;
            if (run is null)
            {
                if (_state != MinecraftServerProcessState.Stopped || _activeServerId is not null || _activeServerName is not null)
                {
                    _state = MinecraftServerProcessState.Stopped;
                    _activeServerId = null;
                    _activeServerName = null;
                    transitionedIdleWithoutProcess = true;
                }
            }
            else
            {
                _stopRequestedByUser = true;
                _state = MinecraftServerProcessState.Stopping;
                AppendLogLine_NoLock("[PCL-ME] Force stopping server process...");
            }
        }

        if (run is null)
        {
            if (transitionedIdleWithoutProcess)
            {
                StateChanged?.Invoke();
            }

            return;
        }

        LogUpdated?.Invoke();
        StateChanged?.Invoke();
        ForceKillProcess(run.Process);
    }

    public void ClearLogs()
    {
        lock (_syncRoot)
        {
            _logLines.Clear();
        }

        LogUpdated?.Invoke();
    }

    public void AppendSystemMessage(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        lock (_syncRoot)
        {
            AppendLogLine_NoLock($"[PCL-ME] {message}");
        }

        LogUpdated?.Invoke();
    }

    public string GetVisibleLogText(string emptyPlaceholder)
    {
        lock (_syncRoot)
        {
            if (_logLines.Count == 0)
            {
                return emptyPlaceholder;
            }

            return string.Join(Environment.NewLine, _logLines);
        }
    }

    public static string? TryResolvePrimaryLanIpv4Address()
    {
        try
        {
            foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (networkInterface.OperationalStatus != OperationalStatus.Up ||
                    networkInterface.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                var properties = networkInterface.GetIPProperties();
                foreach (var unicast in properties.UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                    {
                        continue;
                    }

                    var bytes = unicast.Address.GetAddressBytes();
                    // Skip link-local 169.254.x.x
                    if (bytes[0] == 169 && bytes[1] == 254)
                    {
                        continue;
                    }

                    return unicast.Address.ToString();
                }
            }
        }
        catch
        {
            // Ignore network interface inspection issues on restricted sandboxes.
        }

        return null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ActiveProcessRun? run;
        StreamWriter? writer;
        lock (_syncRoot)
        {
            run = _activeRun;
            writer = _standardInput;
            _stopRequestedByUser = true;
        }

        if (run is not null && !HasProcessExitedSafe(run.Process))
        {
            try
            {
                writer?.WriteLine("stop");
                writer?.Flush();
            }
            catch
            {
            }

            try
            {
                if (!run.Process.WaitForExit(3500))
                {
                    ForceKillProcess(run.Process);
                }
            }
            catch
            {
                ForceKillProcess(run.Process);
            }
        }

        if (run is not null)
        {
            FinalizeProcessRun(run);
        }
    }

    private async Task SuperviseProcessRunAsync(ActiveProcessRun run, Task stdoutTask, Task stderrTask)
    {
        try
        {
            await Task.WhenAny(run.ExitedSignal.Task, SafeWaitForExitAsync(run.Process)).ConfigureAwait(false);
        }
        catch
        {
        }

        try
        {
            await Task.WhenAny(Task.WhenAll(stdoutTask, stderrTask), Task.Delay(TimeSpan.FromSeconds(3))).ConfigureAwait(false);
        }
        catch
        {
        }

        FinalizeProcessRun(run);
    }

    private static async Task SafeWaitForExitAsync(Process process)
    {
        try
        {
            await process.WaitForExitAsync().ConfigureAwait(false);
        }
        catch
        {
        }
    }

    private async Task PumpReaderAsync(ActiveProcessRun ownerRun, StreamReader reader, bool isError)
    {
        try
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                var signal = MinecraftServerLaunchPlanner.InspectLogLine(line);
                var stateTransitioned = false;

                lock (_syncRoot)
                {
                    if (!ReferenceEquals(_activeRun, ownerRun))
                    {
                        return;
                    }

                    AppendLogLine_NoLock(isError && !line.StartsWith('[') ? $"[STDERR] {line}" : line);
                    if (signal == MinecraftServerLogSignal.Ready && _state == MinecraftServerProcessState.Starting)
                    {
                        _state = MinecraftServerProcessState.Running;
                        stateTransitioned = true;
                    }
                }

                LogUpdated?.Invoke();
                if (stateTransitioned)
                {
                    StateChanged?.Invoke();
                }

                if (signal != MinecraftServerLogSignal.None)
                {
                    SignalDetected?.Invoke(signal, line);
                }
            }
        }
        catch
        {
            // Stream closed on process exit.
        }
    }

    private void FinalizeProcessRun(ActiveProcessRun run)
    {
        if (Interlocked.Exchange(ref run.Finalized, 1) != 0)
        {
            return;
        }

        var exitCode = 0;
        try
        {
            if (HasProcessExitedSafe(run.Process))
            {
                exitCode = run.Process.ExitCode;
            }
        }
        catch
        {
        }

        bool wasUserStop;
        var stateUpdated = false;
        lock (_syncRoot)
        {
            wasUserStop = _stopRequestedByUser;
            if (ReferenceEquals(_activeRun, run))
            {
                _lastExitedServerId = run.ServerId;
                _lastExitCode = wasUserStop ? 0 : exitCode;
                _activeRun = null;
                _standardInput = null;
                var faulted = !wasUserStop && exitCode != 0;
                _state = faulted ? MinecraftServerProcessState.Faulted : MinecraftServerProcessState.Stopped;
                if (!faulted)
                {
                    _activeServerId = null;
                    _activeServerName = null;
                }

                AppendLogLine_NoLock($"[PCL-ME] Server process exited (code {exitCode}).");
                stateUpdated = true;
            }
        }

        try
        {
            run.Process.Dispose();
        }
        catch
        {
        }

        if (stateUpdated)
        {
            LogUpdated?.Invoke();
            StateChanged?.Invoke();
            ProcessExited?.Invoke(exitCode, wasUserStop);
        }
    }

    private void EnsureNotRunning_NoLock()
    {
        if (_activeRun is not null && !HasProcessExitedSafe(_activeRun.Process))
        {
            throw new InvalidOperationException("Another local server session is already running.");
        }
    }

    private void AppendLogLine_NoLock(string line)
    {
        _logLines.Add(line);
        if (_logLines.Count > MaxLogLineCount)
        {
            _logLines.RemoveRange(0, _logLines.Count - MaxLogLineCount);
        }
    }

    private static void ForceKillProcess(Process process)
    {
        try
        {
            if (!HasProcessExitedSafe(process))
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Ignore races where process exited right before Kill.
        }
    }

    private static void WaitForKilledProcessExitSafe(Process process)
    {
        try
        {
            process.WaitForExit(2000);
        }
        catch
        {
        }
    }

    private static bool HasProcessExitedSafe(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch
        {
            return true;
        }
    }

    private sealed class ActiveProcessRun(string serverId, string serverName, Process process)
    {
        public string ServerId { get; } = serverId;
        public string ServerName { get; } = serverName;
        public Process Process { get; } = process;
        public TaskCompletionSource<bool> ExitedSignal { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task CompletionTask { get; set; } = Task.CompletedTask;
        public int Finalized;
    }
}
