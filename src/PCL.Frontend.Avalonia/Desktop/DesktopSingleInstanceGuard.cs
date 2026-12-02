using System.IO.Pipes;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using PCL.Core.Logging;
using PCL.Frontend.Avalonia.Workflows;

namespace PCL.Frontend.Avalonia.Desktop;

/// <summary>
/// Enforces single-instance execution per launcher data directory using an OS file lock
/// paired with a local IPC channel to activate the running instance.
/// </summary>
internal sealed class DesktopSingleInstanceGuard : IDisposable
{
    private const string LockFileName = ".single-instance.lock";
    private const string ActivateCommand = "ACTIVATE";
    private const int MaxUnixSocketPathBytes = 96;
    private static readonly byte[] ActivatePayload = Encoding.UTF8.GetBytes(ActivateCommand + "\n");
    private static readonly byte[] OkPayload = Encoding.UTF8.GetBytes("OK\n");

    private readonly object _syncRoot = new();
    private readonly string _lockDirectory;
    private readonly string _lockFilePath;
    private readonly string _pipeName;
    private readonly string? _preferredSocketDirectory;
    private readonly string _hashHex;

    private FileStream? _lockStream;
    private CancellationTokenSource? _listenerCts;
    private Socket? _unixServerSocket;
    private string? _activeUnixSocketPath;
    private Action? _activationHandler;
    private bool _pendingActivation;
    private bool _disposed;

    public DesktopSingleInstanceGuard(FrontendRuntimePaths runtimePaths)
        : this(runtimePaths.DataDirectory)
    {
    }

    internal DesktopSingleInstanceGuard(string lockDirectory, string? socketDirectory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(lockDirectory);

        _lockDirectory = Path.GetFullPath(lockDirectory);
        _lockFilePath = Path.Combine(_lockDirectory, LockFileName);
        _preferredSocketDirectory = string.IsNullOrWhiteSpace(socketDirectory)
            ? null
            : Path.GetFullPath(socketDirectory);

        var normalizedScope = NormalizeScopeKey(_lockDirectory);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalizedScope));
        _hashHex = Convert.ToHexString(hash.AsSpan(0, 8)).ToLowerInvariant();
        _pipeName = $"pcl-me-single-{_hashHex}";
    }

    internal bool IsPrimaryOwner
    {
        get
        {
            lock (_syncRoot)
            {
                return !_disposed && _lockStream is not null;
            }
        }
    }

    internal string UnixSocketPath => ResolveUnixSocketPath(_hashHex, _preferredSocketDirectory);

    /// <summary>
    /// Attempts to become the primary instance. If another instance already holds the lock,
    /// signals it to activate and returns <c>false</c>.
    /// </summary>
    public bool TryAcquireOrActivateExisting(TimeSpan? connectTimeout = null)
    {
        if (TryAcquireAndStartListener(out var unexpectedFailure))
        {
            return true;
        }

        if (unexpectedFailure)
        {
            // Unexpected filesystem/permission error unrelated to lock contention: fail open.
            return true;
        }

        var timeout = connectTimeout ?? TimeSpan.FromMilliseconds(1500);
        var deadline = Environment.TickCount64 + Math.Max(50L, (long)timeout.TotalMilliseconds);

        while (true)
        {
            var remainingMs = deadline - Environment.TickCount64;
            var attemptTimeoutMs = (int)Math.Clamp(remainingMs, 50, 250);
            if (TrySendActivateSignal(attemptTimeoutMs))
            {
                return false;
            }

            if (Environment.TickCount64 >= deadline)
            {
                break;
            }

            Thread.Sleep(50);

            // The previous primary instance may have exited while we were trying to connect.
            if (TryAcquireAndStartListener(out unexpectedFailure))
            {
                return true;
            }

            if (unexpectedFailure)
            {
                return true;
            }
        }

        LogWrapper.Warn("Desktop", "Another launcher instance holds the single-instance lock but did not respond to activation.");
        return false;
    }

    /// <summary>
    /// Enables or disables single-instance ownership dynamically at runtime.
    /// </summary>
    public void SetEnabled(bool enabled)
    {
        if (enabled)
        {
            TryAcquireAndStartListener(out _);
            return;
        }

        ReleaseOwnership();
    }

    /// <summary>
    /// Registers the callback invoked when another instance asks this instance to show itself.
    /// Delivers any activation request that arrived before the handler was attached.
    /// </summary>
    public void SetActivationHandler(Action? handler)
    {
        var shouldInvoke = false;
        lock (_syncRoot)
        {
            _activationHandler = handler;
            if (handler is not null && _pendingActivation && !_disposed)
            {
                _pendingActivation = false;
                shouldInvoke = true;
            }
        }

        if (shouldInvoke)
        {
            InvokeHandlerSafely(handler!);
        }
    }

    public void Dispose()
    {
        CancellationTokenSource? listenerCts;
        Socket? unixServerSocket;
        FileStream? lockStream;
        string? socketPath;

        lock (_syncRoot)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _activationHandler = null;
            _pendingActivation = false;
            listenerCts = _listenerCts;
            unixServerSocket = _unixServerSocket;
            lockStream = _lockStream;
            socketPath = _activeUnixSocketPath;
            _listenerCts = null;
            _unixServerSocket = null;
            _lockStream = null;
            _activeUnixSocketPath = null;
        }

        CleanupResources(listenerCts, unixServerSocket, lockStream, socketPath);
    }

    private void ReleaseOwnership()
    {
        CancellationTokenSource? listenerCts;
        Socket? unixServerSocket;
        FileStream? lockStream;
        string? socketPath;

        lock (_syncRoot)
        {
            if (_disposed || _lockStream is null)
            {
                return;
            }

            listenerCts = _listenerCts;
            unixServerSocket = _unixServerSocket;
            lockStream = _lockStream;
            socketPath = _activeUnixSocketPath;
            _listenerCts = null;
            _unixServerSocket = null;
            _lockStream = null;
            _activeUnixSocketPath = null;
            _pendingActivation = false;
        }

        CleanupResources(listenerCts, unixServerSocket, lockStream, socketPath);
    }

    private static void CleanupResources(
        CancellationTokenSource? listenerCts,
        Socket? unixServerSocket,
        FileStream? lockStream,
        string? socketPath)
    {
        if (listenerCts is not null)
        {
            try { listenerCts.Cancel(); }
            catch { /* best effort */ }
        }

        if (unixServerSocket is not null)
        {
            try { unixServerSocket.Dispose(); }
            catch { /* best effort */ }
        }

        // Remove the Unix socket file while still holding the lock file so we can
        // never delete a socket created by a successor instance.
        if (lockStream is not null && !string.IsNullOrWhiteSpace(socketPath))
        {
            TryDeleteFile(socketPath);
        }

        if (lockStream is not null)
        {
            try { lockStream.Dispose(); }
            catch { /* best effort */ }
        }

        listenerCts?.Dispose();
    }

    private bool TryAcquireAndStartListener(out bool unexpectedFailure)
    {
        unexpectedFailure = false;
        lock (_syncRoot)
        {
            if (_disposed)
            {
                return false;
            }

            if (_lockStream is not null)
            {
                return true;
            }

            FileStream? stream;
            try
            {
                Directory.CreateDirectory(_lockDirectory);
                stream = new FileStream(
                    _lockFilePath,
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None,
                    bufferSize: 1,
                    FileOptions.None);
            }
            catch (IOException)
            {
                return false;
            }
            catch (Exception ex)
            {
                LogWrapper.Warn(ex, "Desktop", $"Could not open single-instance lock file at {_lockFilePath}.");
                unexpectedFailure = true;
                return false;
            }

            _lockStream = stream;
            StartListenerLocked();
            return true;
        }
    }

    private void StartListenerLocked()
    {
        var cts = new CancellationTokenSource();
        _listenerCts = cts;

        Socket? serverSocket = null;
        string? boundSocketPath = null;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var firstServer = CreateWindowsPipeServer();
                _ = Task.Run(() => RunWindowsListenerLoopAsync(firstServer, cts.Token));
            }
            else
            {
                var socketPath = ResolveUnixSocketPath(_hashHex, _preferredSocketDirectory);
                var socketDir = Path.GetDirectoryName(socketPath);
                if (!string.IsNullOrWhiteSpace(socketDir))
                {
                    Directory.CreateDirectory(socketDir);
                }

                // Safe to unlink any stale socket file because we hold the exclusive lock file.
                TryDeleteFile(socketPath);

                serverSocket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                serverSocket.Bind(new UnixDomainSocketEndPoint(socketPath));
                boundSocketPath = socketPath;
                RestrictUnixSocketPermissions(socketPath);
                serverSocket.Listen(8);

                _unixServerSocket = serverSocket;
                _activeUnixSocketPath = socketPath;
                _ = Task.Run(() => RunUnixListenerLoopAsync(serverSocket, cts.Token));
            }
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Desktop", "Failed to start single-instance activation listener.");
            _listenerCts = null;
            cts.Dispose();
            serverSocket?.Dispose();
            if (!string.IsNullOrWhiteSpace(boundSocketPath))
            {
                TryDeleteFile(boundSocketPath);
            }
            _unixServerSocket = null;
            _activeUnixSocketPath = null;
        }
    }

    private async Task RunUnixListenerLoopAsync(Socket serverSocket, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            Socket client;
            try
            {
                client = await serverSocket.AcceptAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogWrapper.Warn(ex, "Desktop", "Single-instance Unix socket accept failed.");
                break;
            }

            await HandleUnixClientAsync(client, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task HandleUnixClientAsync(Socket client, CancellationToken cancellationToken)
    {
        using (client)
        using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(2));
            try
            {
                using var stream = new NetworkStream(client, ownsSocket: false);
                await HandleActivationStreamAsync(stream, timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Client timed out or server shutting down.
            }
            catch (Exception ex)
            {
                LogWrapper.Warn(ex, "Desktop", "Failed while handling single-instance activation client.");
            }
        }
    }

    private async Task RunWindowsListenerLoopAsync(NamedPipeServerStream firstServer, CancellationToken cancellationToken)
    {
        NamedPipeServerStream? server = firstServer;
        var consecutiveErrors = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                server ??= CreateWindowsPipeServer();
                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                consecutiveErrors = 0;

                using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    timeoutCts.CancelAfter(TimeSpan.FromSeconds(2));
                    await HandleActivationStreamAsync(server, timeoutCts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (Exception ex)
            {
                LogWrapper.Warn(ex, "Desktop", "Single-instance named pipe listener error.");
                if (++consecutiveErrors >= 5)
                {
                    break;
                }

                try { await Task.Delay(100, cancellationToken).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
            finally
            {
                if (server is not null)
                {
                    try { server.Dispose(); }
                    catch { /* best effort */ }
                    server = null;
                }
            }
        }
    }

    private async Task HandleActivationStreamAsync(Stream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[64];
        var totalRead = 0;
        while (totalRead < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(totalRead, buffer.Length - totalRead), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            totalRead += read;
            if (Array.IndexOf(buffer, (byte)'\n', 0, totalRead) >= 0)
            {
                break;
            }
        }

        var command = Encoding.UTF8.GetString(buffer, 0, totalRead).Trim();
        if (!string.Equals(command, ActivateCommand, StringComparison.Ordinal))
        {
            return;
        }

        TriggerActivation();
        await stream.WriteAsync(OkPayload, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private bool TrySendActivateSignal(int timeoutMs)
    {
        return OperatingSystem.IsWindows()
            ? TrySendActivateSignalWindows(timeoutMs)
            : TrySendActivateSignalUnix(timeoutMs);
    }

    private bool TrySendActivateSignalWindows(int timeoutMs)
    {
        try
        {
            using var cts = new CancellationTokenSource(timeoutMs);
            using var client = new NamedPipeClientStream(
                ".",
                _pipeName,
                PipeDirection.InOut,
                PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
            client.ConnectAsync(timeoutMs, cts.Token).GetAwaiter().GetResult();
            client.WriteAsync(ActivatePayload, cts.Token).AsTask().GetAwaiter().GetResult();
            client.FlushAsync(cts.Token).GetAwaiter().GetResult();
            var buffer = new byte[16];
            var read = client.ReadAsync(buffer, cts.Token).AsTask().GetAwaiter().GetResult();
            return IsOkResponse(buffer, read);
        }
        catch
        {
            return false;
        }
    }

    private bool TrySendActivateSignalUnix(int timeoutMs)
    {
        foreach (var socketPath in EnumerateUnixSocketCandidatePaths(_hashHex, _preferredSocketDirectory))
        {
            if (!File.Exists(socketPath))
            {
                continue;
            }

            try
            {
                using var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                client.SendTimeout = timeoutMs;
                client.ReceiveTimeout = timeoutMs;
                client.Connect(new UnixDomainSocketEndPoint(socketPath));
                using var stream = new NetworkStream(client, ownsSocket: false)
                {
                    ReadTimeout = timeoutMs,
                    WriteTimeout = timeoutMs
                };
                stream.Write(ActivatePayload);
                stream.Flush();
                if (TryReadOkResponse(stream))
                {
                    return true;
                }
            }
            catch
            {
                // Try next candidate path or retry in caller.
            }
        }

        return false;
    }

    private static bool TryReadOkResponse(Stream stream)
    {
        var buffer = new byte[16];
        var read = stream.Read(buffer, 0, buffer.Length);
        return IsOkResponse(buffer, read);
    }

    private static bool IsOkResponse(byte[] buffer, int read)
    {
        return read >= 2
               && Encoding.UTF8.GetString(buffer, 0, read).TrimStart().StartsWith("OK", StringComparison.Ordinal);
    }

    private void TriggerActivation()
    {
        Action? handler;
        lock (_syncRoot)
        {
            if (_disposed)
            {
                return;
            }

            handler = _activationHandler;
            if (handler is null)
            {
                _pendingActivation = true;
                return;
            }
        }

        InvokeHandlerSafely(handler);
    }

    private static void InvokeHandlerSafely(Action handler)
    {
        try
        {
            handler();
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Desktop", "Single-instance activation callback failed.");
        }
    }

    private NamedPipeServerStream CreateWindowsPipeServer() => new(
        _pipeName,
        PipeDirection.InOut,
        NamedPipeServerStream.MaxAllowedServerInstances,
        PipeTransmissionMode.Byte,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    private static string NormalizeScopeKey(string scopeKey)
    {
        var fullPath = Path.GetFullPath(scopeKey)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? fullPath.ToLowerInvariant()
            : fullPath;
    }

    private static string ResolveUnixSocketPath(string hashHex, string? preferredDirectory)
    {
        foreach (var candidatePath in EnumerateUnixSocketCandidatePaths(hashHex, preferredDirectory))
        {
            return candidatePath;
        }

        return Path.Combine("/tmp", $"pcl-{hashHex}.sock");
    }

    private static IEnumerable<string> EnumerateUnixSocketCandidatePaths(string hashHex, string? preferredDirectory)
    {
        var fileName = $"pcl-{hashHex}.sock";
        var seen = new HashSet<string>(StringComparer.Ordinal);

        if (!string.IsNullOrWhiteSpace(preferredDirectory))
        {
            var preferredPath = Path.Combine(preferredDirectory, fileName);
            if (Encoding.UTF8.GetByteCount(preferredPath) <= MaxUnixSocketPathBytes && seen.Add(preferredPath))
            {
                yield return preferredPath;
                yield break;
            }
        }

        if (OperatingSystem.IsLinux())
        {
            var runtimeDir = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
            if (!string.IsNullOrWhiteSpace(runtimeDir) && Directory.Exists(runtimeDir))
            {
                var runtimePath = Path.Combine(runtimeDir, fileName);
                if (Encoding.UTF8.GetByteCount(runtimePath) <= MaxUnixSocketPathBytes && seen.Add(runtimePath))
                {
                    yield return runtimePath;
                }
            }
        }

        var tempDir = Path.GetTempPath();
        if (!string.IsNullOrWhiteSpace(tempDir) && Directory.Exists(tempDir))
        {
            var tempPath = Path.Combine(tempDir, fileName);
            if (Encoding.UTF8.GetByteCount(tempPath) <= MaxUnixSocketPathBytes && seen.Add(tempPath))
            {
                yield return tempPath;
            }
        }

        var fallbackPath = Path.Combine("/tmp", fileName);
        if (seen.Add(fallbackPath))
        {
            yield return fallbackPath;
        }
    }

    private static void RestrictUnixSocketPermissions(string socketPath)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(socketPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch
        {
            // Best effort.
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best effort.
        }
    }
}
