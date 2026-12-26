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
    private Process? _process;
    private StreamWriter? _standardInput;
    private string? _activeServerId;
    private string? _activeServerName;
    private MinecraftServerProcessState _state = MinecraftServerProcessState.Stopped;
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
            if (_process is not null)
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

        MaterializeStandaloneScript(plan, platformAdapter);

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

        lock (_syncRoot)
        {
            if (_process is not null && !HasProcessExitedSafe(_process))
            {
                throw new InvalidOperationException("Another local server session is already running.");
            }

            _activeServerId = serverId;
            _activeServerName = serverName;
            _stopRequestedByUser = false;
            _state = MinecraftServerProcessState.Starting;

            if (!process.Start())
            {
                _state = MinecraftServerProcessState.Faulted;
                throw new InvalidOperationException("The operating system did not start the Java server process.");
            }

            _process = process;
            _standardInput = process.StandardInput;
            _standardInput.AutoFlush = true;
            AppendLogLine_NoLock($"[PCL-ME] Starting '{serverName}' ({plan.JavaExecutablePath} {string.Join(' ', plan.Arguments)})");
        }

        process.Exited += (_, _) => HandleProcessExited(process);
        _ = Task.Run(() => PumpReaderAsync(process, process.StandardOutput, isError: false));
        _ = Task.Run(() => PumpReaderAsync(process, process.StandardError, isError: true));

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
            if (_process is null || HasProcessExitedSafe(_process) || _standardInput is null)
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
        Process? process;
        StreamWriter? writer;
        lock (_syncRoot)
        {
            process = _process;
            writer = _standardInput;
            if (process is null || HasProcessExitedSafe(process))
            {
                _process = null;
                _standardInput = null;
                _state = MinecraftServerProcessState.Stopped;
                _activeServerId = null;
                _activeServerName = null;
                return;
            }

            _stopRequestedByUser = true;
            _state = MinecraftServerProcessState.Stopping;
            AppendLogLine_NoLock("[PCL-ME] Sending 'stop' to server...");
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
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            ForceKillProcess(process);
        }
        catch
        {
            ForceKillProcess(process);
        }
    }

    public void ForceStop()
    {
        Process? process;
        lock (_syncRoot)
        {
            process = _process;
            if (process is null)
            {
                _state = MinecraftServerProcessState.Stopped;
                _activeServerId = null;
                _activeServerName = null;
                return;
            }

            _stopRequestedByUser = true;
            _state = MinecraftServerProcessState.Stopping;
            AppendLogLine_NoLock("[PCL-ME] Force stopping server process...");
        }

        LogUpdated?.Invoke();
        StateChanged?.Invoke();
        ForceKillProcess(process);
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
        Process? process;
        StreamWriter? writer;
        lock (_syncRoot)
        {
            process = _process;
            writer = _standardInput;
            _stopRequestedByUser = true;
        }

        if (process is not null && !HasProcessExitedSafe(process))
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
                if (!process.WaitForExit(3500))
                {
                    ForceKillProcess(process);
                }
            }
            catch
            {
                ForceKillProcess(process);
            }
        }
    }

    private async Task PumpReaderAsync(Process ownerProcess, StreamReader reader, bool isError)
    {
        try
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                var signal = MinecraftServerLaunchPlanner.InspectLogLine(line);
                var stateTransitioned = false;

                lock (_syncRoot)
                {
                    if (!ReferenceEquals(_process, ownerProcess))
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

    private void HandleProcessExited(Process exitedProcess)
    {
        var exitCode = 0;
        try
        {
            exitCode = exitedProcess.ExitCode;
        }
        catch
        {
        }

        bool wasUserStop;
        lock (_syncRoot)
        {
            if (!ReferenceEquals(_process, exitedProcess))
            {
                return;
            }

            wasUserStop = _stopRequestedByUser;
            _process = null;
            _standardInput = null;
            var faulted = !wasUserStop && exitCode != 0;
            _state = faulted ? MinecraftServerProcessState.Faulted : MinecraftServerProcessState.Stopped;
            if (!faulted)
            {
                _activeServerId = null;
                _activeServerName = null;
            }

            AppendLogLine_NoLock($"[PCL-ME] Server process exited (code {exitCode}).");
        }

        try
        {
            exitedProcess.Dispose();
        }
        catch
        {
        }

        LogUpdated?.Invoke();
        StateChanged?.Invoke();
        ProcessExited?.Invoke(exitCode, wasUserStop);
    }

    private void EnsureNotRunning_NoLock()
    {
        if (_process is not null && !HasProcessExitedSafe(_process))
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
}
