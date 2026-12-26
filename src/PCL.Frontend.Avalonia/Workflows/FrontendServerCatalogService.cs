using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using PCL.Core.Minecraft.Server;

namespace PCL.Frontend.Avalonia.Workflows;

internal sealed record FrontendServerCoreDownloadPlan(
    MinecraftServerCoreKind CoreKind,
    string MinecraftVersion,
    string CoreVersion,
    string TargetFileName,
    string TargetFilePath,
    IReadOnlyList<string> DownloadUrls,
    string? ExpectedSha1 = null,
    string? ExpectedSha256 = null,
    int? RequiredJavaMajorVersion = null);

internal static class FrontendServerCatalogService
{
    private const string MojangVersionManifestUrl = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
    private const string FabricMetaRootUrl = "https://meta.fabricmc.net/v2/versions";
    private const string PaperApiRootUrl = "https://api.papermc.io/v2/projects/paper";

    private static readonly HttpClient HttpClient = FrontendHttpProxyService.CreateLauncherHttpClient(TimeSpan.FromSeconds(45));
    private static readonly object VersionCacheLock = new();
    private static IReadOnlyList<string>? CachedReleaseVersions;

    private static readonly string[] FallbackReleaseVersions =
    [
        "1.21.4",
        "1.21.1",
        "1.20.6",
        "1.20.4",
        "1.20.1",
        "1.19.4",
        "1.19.2",
        "1.18.2",
        "1.17.1",
        "1.16.5",
        "1.12.2",
        "1.8.9",
        "1.7.10"
    ];

    public static IReadOnlyList<string> GetFallbackReleaseVersions(string? preferredVersion = null)
    {
        return MergePreferredVersion(FallbackReleaseVersions, preferredVersion);
    }

    public static async Task<IReadOnlyList<string>> GetReleaseMinecraftVersionsAsync(
        int downloadSourceIndex = (int)FrontendDownloadSourcePreference.OfficialPreferred,
        string? preferredVersion = null,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        if (!forceRefresh)
        {
            lock (VersionCacheLock)
            {
                if (CachedReleaseVersions is { Count: > 0 } cached)
                {
                    return MergePreferredVersion(cached, preferredVersion);
                }
            }
        }

        try
        {
            var provider = FrontendDownloadProvider.FromPreference(downloadSourceIndex);
            var root = await FetchJsonObjectAsync(provider.GetPreferredUrls(MojangVersionManifestUrl), cancellationToken)
                .ConfigureAwait(false);
            if (root["versions"] is JsonArray versionsArray)
            {
                var releases = versionsArray
                    .OfType<JsonObject>()
                    .Where(node => string.Equals(node["type"]?.GetValue<string>(), "release", StringComparison.OrdinalIgnoreCase))
                    .Select(node => node["id"]?.GetValue<string>())
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Cast<string>()
                    .ToArray();

                if (releases.Length > 0)
                {
                    lock (VersionCacheLock)
                    {
                        CachedReleaseVersions = releases;
                    }

                    return MergePreferredVersion(releases, preferredVersion);
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Fall back to curated release list when offline.
        }

        return MergePreferredVersion(FallbackReleaseVersions, preferredVersion);
    }

    public static async Task<FrontendServerCoreDownloadPlan> PrepareCoreDownloadAsync(
        MinecraftServerCoreKind coreKind,
        string minecraftVersion,
        string targetDirectory,
        int downloadSourceIndex = (int)FrontendDownloadSourcePreference.OfficialPreferred,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(minecraftVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetDirectory);

        var normalizedMcVersion = minecraftVersion.Trim();
        var provider = FrontendDownloadProvider.FromPreference(downloadSourceIndex);

        return coreKind switch
        {
            MinecraftServerCoreKind.Vanilla => await PrepareVanillaServerDownloadAsync(
                normalizedMcVersion,
                targetDirectory,
                provider,
                cancellationToken).ConfigureAwait(false),
            MinecraftServerCoreKind.Paper => await PreparePaperServerDownloadAsync(
                normalizedMcVersion,
                targetDirectory,
                cancellationToken).ConfigureAwait(false),
            MinecraftServerCoreKind.Fabric => await PrepareFabricServerDownloadAsync(
                normalizedMcVersion,
                targetDirectory,
                provider,
                cancellationToken).ConfigureAwait(false),
            _ => throw new InvalidOperationException($"Automatic download is not supported for core kind '{coreKind}'.")
        };
    }

    public static async Task DownloadCoreAsync(
        FrontendServerCoreDownloadPlan plan,
        FrontendDownloadTransferOptions? transferOptions = null,
        Action<long, double>? onProgress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.DownloadUrls.Count == 0)
        {
            throw new InvalidOperationException("No download URL is available for the requested server core.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(plan.TargetFilePath)!);
        var speedLimiter = transferOptions?.MaxBytesPerSecond is long maxBytes && maxBytes > 0
            ? new FrontendDownloadSpeedLimiter(maxBytes)
            : null;
        var stalledTimeout = transferOptions?.StalledTransferTimeout;
        var maxAttempts = transferOptions?.MaxFileDownloadAttempts ?? 3;

        Exception? lastError = null;
        foreach (var url in plan.DownloadUrls)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var tempPath = plan.TargetFilePath + ".download";
            var lastBytes = 0L;
            var lastTick = Environment.TickCount64;

            try
            {
                TryDeleteFile(tempPath);
                await FrontendDownloadTransferService.DownloadToPathAsync(
                    HttpClient,
                    url,
                    tempPath,
                    transferredBytes =>
                    {
                        var now = Environment.TickCount64;
                        if (now - lastTick < 200)
                        {
                            return;
                        }

                        var elapsed = Math.Max((now - lastTick) / 1000d, 0.001d);
                        var speed = (transferredBytes - lastBytes) / elapsed;
                        lastTick = now;
                        lastBytes = transferredBytes;
                        onProgress?.Invoke(transferredBytes, speed);
                    },
                    speedLimiter: speedLimiter,
                    stalledTransferTimeout: stalledTimeout,
                    maxAttempts: maxAttempts,
                    cancelToken: cancellationToken).ConfigureAwait(false);

                if (!string.IsNullOrWhiteSpace(plan.ExpectedSha1))
                {
                    var actualSha1 = ComputeHashHex(tempPath, SHA1.HashData);
                    if (!string.Equals(actualSha1, plan.ExpectedSha1, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException($"SHA-1 checksum mismatch for {plan.TargetFileName}.");
                    }
                }

                if (!string.IsNullOrWhiteSpace(plan.ExpectedSha256))
                {
                    var actualSha256 = ComputeHashHex(tempPath, SHA256.HashData);
                    if (!string.Equals(actualSha256, plan.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException($"SHA-256 checksum mismatch for {plan.TargetFileName}.");
                    }
                }

                File.Move(tempPath, plan.TargetFilePath, overwrite: true);
                return;
            }
            catch (OperationCanceledException)
            {
                TryDeleteFile(tempPath);
                throw;
            }
            catch (Exception ex)
            {
                TryDeleteFile(tempPath);
                lastError = ex;
            }
        }

        throw new InvalidOperationException(
            $"Failed to download server core '{plan.TargetFileName}' from all candidate mirrors.",
            lastError);
    }

    private static async Task<FrontendServerCoreDownloadPlan> PrepareVanillaServerDownloadAsync(
        string minecraftVersion,
        string targetDirectory,
        FrontendDownloadProvider provider,
        CancellationToken cancellationToken)
    {
        var manifestRoot = await FetchJsonObjectAsync(
            provider.GetPreferredUrls(MojangVersionManifestUrl),
            cancellationToken).ConfigureAwait(false);

        var versionEntry = (manifestRoot["versions"] as JsonArray)?
            .OfType<JsonObject>()
            .FirstOrDefault(node => string.Equals(node["id"]?.GetValue<string>(), minecraftVersion, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Minecraft version '{minecraftVersion}' was not found in the version catalog.");

        var versionJsonUrl = versionEntry["url"]?.GetValue<string>()
                             ?? throw new InvalidOperationException($"Minecraft version '{minecraftVersion}' does not expose a manifest URL.");

        var versionDetail = await FetchJsonObjectAsync(
            provider.GetPreferredUrls(versionJsonUrl),
            cancellationToken).ConfigureAwait(false);

        var serverDownload = versionDetail["downloads"]?["server"]?.AsObject()
                             ?? throw new InvalidOperationException($"Minecraft '{minecraftVersion}' does not publish an official dedicated server JAR.");

        var serverUrl = serverDownload["url"]?.GetValue<string>()
                        ?? throw new InvalidOperationException($"Minecraft '{minecraftVersion}' server download URL is missing.");
        var sha1 = serverDownload["sha1"]?.GetValue<string>();
        var requiredJava = versionDetail["javaVersion"]?["majorVersion"]?.GetValue<int?>();

        const string fileName = "server.jar";
        return new FrontendServerCoreDownloadPlan(
            MinecraftServerCoreKind.Vanilla,
            minecraftVersion,
            minecraftVersion,
            fileName,
            Path.Combine(targetDirectory, fileName),
            provider.GetPreferredUrls(serverUrl),
            ExpectedSha1: sha1,
            RequiredJavaMajorVersion: requiredJava);
    }

    private static async Task<FrontendServerCoreDownloadPlan> PreparePaperServerDownloadAsync(
        string minecraftVersion,
        string targetDirectory,
        CancellationToken cancellationToken)
    {
        var buildsUrl = $"{PaperApiRootUrl}/versions/{Uri.EscapeDataString(minecraftVersion)}/builds";
        var buildsRoot = await FetchJsonObjectAsync([buildsUrl], cancellationToken).ConfigureAwait(false);
        var buildsArray = buildsRoot["builds"] as JsonArray;
        if (buildsArray is null || buildsArray.Count == 0)
        {
            throw new InvalidOperationException($"Paper does not provide builds for Minecraft '{minecraftVersion}'.");
        }

        var selectedBuild = buildsArray
            .OfType<JsonObject>()
            .LastOrDefault(node => string.Equals(node["channel"]?.GetValue<string>(), "default", StringComparison.OrdinalIgnoreCase))
            ?? buildsArray.OfType<JsonObject>().Last();

        var buildNumber = selectedBuild["build"]?.GetValue<int>()
                          ?? throw new InvalidOperationException("Paper build metadata is missing a build number.");
        var appDownload = selectedBuild["downloads"]?["application"]?.AsObject()
                          ?? throw new InvalidOperationException("Paper build metadata is missing application download details.");

        var remoteFileName = appDownload["name"]?.GetValue<string>() ?? $"paper-{minecraftVersion}-{buildNumber}.jar";
        var sha256 = appDownload["sha256"]?.GetValue<string>();
        var downloadUrl = $"{PaperApiRootUrl}/versions/{Uri.EscapeDataString(minecraftVersion)}/builds/{buildNumber}/downloads/{Uri.EscapeDataString(remoteFileName)}";

        var localFileName = "server.jar";
        return new FrontendServerCoreDownloadPlan(
            MinecraftServerCoreKind.Paper,
            minecraftVersion,
            $"Build {buildNumber}",
            localFileName,
            Path.Combine(targetDirectory, localFileName),
            [downloadUrl],
            ExpectedSha256: sha256);
    }

    private static async Task<FrontendServerCoreDownloadPlan> PrepareFabricServerDownloadAsync(
        string minecraftVersion,
        string targetDirectory,
        FrontendDownloadProvider provider,
        CancellationToken cancellationToken)
    {
        var loaderListUrl = $"{FabricMetaRootUrl}/loader/{Uri.EscapeDataString(minecraftVersion)}";
        var loadersArray = await FetchJsonArrayAsync(
            provider.GetPreferredUrls(loaderListUrl),
            cancellationToken).ConfigureAwait(false);

        if (loadersArray.Count == 0)
        {
            throw new InvalidOperationException($"Fabric does not support Minecraft '{minecraftVersion}'.");
        }

        var selectedLoaderNode = loadersArray
            .OfType<JsonObject>()
            .Select(entry => entry["loader"] as JsonObject)
            .Where(loader => loader is not null)
            .FirstOrDefault(loader => loader!["stable"]?.GetValue<bool>() == true)
            ?? (loadersArray[0] as JsonObject)?["loader"]?.AsObject();

        var loaderVersion = selectedLoaderNode?["version"]?.GetValue<string>()
                            ?? throw new InvalidOperationException("Unable to resolve a Fabric loader version.");

        var installerVersion = "1.0.1";
        try
        {
            var installersArray = await FetchJsonArrayAsync(
                provider.GetPreferredUrls($"{FabricMetaRootUrl}/installer"),
                cancellationToken).ConfigureAwait(false);
            var selectedInstaller = installersArray
                .OfType<JsonObject>()
                .FirstOrDefault(node => node["stable"]?.GetValue<bool>() == true)
                ?? installersArray.OfType<JsonObject>().FirstOrDefault();
            if (selectedInstaller?["version"]?.GetValue<string>() is { Length: > 0 } resolvedInstaller)
            {
                installerVersion = resolvedInstaller;
            }
        }
        catch
        {
            // Keep stable fallback installer version when installer index is unreachable.
        }

        var serverJarOfficialUrl =
            $"{FabricMetaRootUrl}/loader/{Uri.EscapeDataString(minecraftVersion)}/{Uri.EscapeDataString(loaderVersion)}/{Uri.EscapeDataString(installerVersion)}/server/jar";
        const string localFileName = "fabric-server-launch.jar";

        return new FrontendServerCoreDownloadPlan(
            MinecraftServerCoreKind.Fabric,
            minecraftVersion,
            $"Loader {loaderVersion}",
            localFileName,
            Path.Combine(targetDirectory, localFileName),
            provider.GetPreferredUrls(serverJarOfficialUrl));
    }

    private static async Task<JsonObject> FetchJsonObjectAsync(
        IReadOnlyList<string> urls,
        CancellationToken cancellationToken)
    {
        var json = await FetchStringFromCandidatesAsync(urls, cancellationToken).ConfigureAwait(false);
        return JsonNode.Parse(json)?.AsObject()
               ?? throw new InvalidOperationException("Remote server catalog did not return a JSON object.");
    }

    private static async Task<JsonArray> FetchJsonArrayAsync(
        IReadOnlyList<string> urls,
        CancellationToken cancellationToken)
    {
        var json = await FetchStringFromCandidatesAsync(urls, cancellationToken).ConfigureAwait(false);
        return JsonNode.Parse(json)?.AsArray()
               ?? throw new InvalidOperationException("Remote server catalog did not return a JSON array.");
    }

    private static async Task<string> FetchStringFromCandidatesAsync(
        IReadOnlyList<string> urls,
        CancellationToken cancellationToken)
    {
        Exception? lastError = null;
        foreach (var url in urls)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.UserAgent.ParseAdd("PCL-ME-Frontend");
                using var response = await HttpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex;
            }
        }

        throw new InvalidOperationException(
            $"Unable to fetch server metadata from '{urls.FirstOrDefault() ?? "unknown"}'.",
            lastError);
    }

    private static IReadOnlyList<string> MergePreferredVersion(IReadOnlyList<string> versions, string? preferredVersion)
    {
        if (string.IsNullOrWhiteSpace(preferredVersion))
        {
            return versions;
        }

        var trimmed = preferredVersion.Trim();
        if (versions.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
        {
            return versions;
        }

        return [trimmed, .. versions];
    }

    private static string ComputeHashHex(string filePath, Func<Stream, byte[]> hashFunc)
    {
        using var stream = File.OpenRead(filePath);
        return Convert.ToHexString(hashFunc(stream)).ToLowerInvariant();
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
            // Ignore best-effort cleanup failure.
        }
    }
}
