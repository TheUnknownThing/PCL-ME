using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PCL.Core.App.Configuration.Storage;
using PCL.Core.Minecraft.Server;

namespace PCL.Frontend.Avalonia.Workflows;

internal sealed record FrontendServerProfile(
    MinecraftServerMetadata Metadata,
    MinecraftServerPropertiesSnapshot Properties,
    bool IsManagedDirectory,
    string? InstanceDirectory = null)
{
    public string ResolvedInstanceDirectory => string.IsNullOrWhiteSpace(InstanceDirectory)
        ? Metadata.DirectoryPath
        : InstanceDirectory;
}

internal static class FrontendServerStorageService
{
    public const string MetadataFileName = "pcl-server.json";
    public const string PropertiesFileName = "server.properties";
    public const string EulaFileName = "eula.txt";
    public const string ExternalDirectoriesConfigKey = "ToolServerExternalDirectories";
    public const string SelectedServerIdConfigKey = "ToolServerSelectedId";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static string GetManagedServersRootDirectory(FrontendRuntimePaths runtimePaths)
    {
        ArgumentNullException.ThrowIfNull(runtimePaths);
        return Path.Combine(runtimePaths.DataDirectory, "Servers");
    }

    public static bool IsServerInstanceDirectory(string? instanceDirectory)
    {
        if (string.IsNullOrWhiteSpace(instanceDirectory) || !Directory.Exists(instanceDirectory))
        {
            return false;
        }

        return File.Exists(Path.Combine(instanceDirectory, MetadataFileName));
    }

    public static FrontendServerProfile? TryLoadServerInstance(string instanceDirectory)
    {
        if (!IsServerInstanceDirectory(instanceDirectory))
        {
            return null;
        }

        var fullInstanceDir = Path.GetFullPath(instanceDirectory);
        var metadataPath = Path.Combine(fullInstanceDir, MetadataFileName);
        var dto = TryReadMetadataDto(metadataPath);
        var fullWorkingDir = !string.IsNullOrWhiteSpace(dto?.WorkingDirectory)
            ? Path.GetFullPath(dto.WorkingDirectory)
            : fullInstanceDir;

        var propertiesPath = Path.Combine(fullWorkingDir, PropertiesFileName);
        var eulaPath = Path.Combine(fullWorkingDir, EulaFileName);
        var properties = MinecraftServerPropertiesService.ReadPropertiesFile(propertiesPath);
        var eulaFromFile = MinecraftServerPropertiesService.ReadEulaAcceptedFromFile(eulaPath);
        var isManaged = string.Equals(
            NormalizeDirectoryPath(fullWorkingDir),
            NormalizeDirectoryPath(fullInstanceDir),
            GetPathComparison());

        var metadata = BuildMetadataFromDto(dto, fullWorkingDir, fallbackDisplayName: Path.GetFileName(fullInstanceDir));
        if (metadata is null)
        {
            return null;
        }

        metadata = metadata with
        {
            Name = Path.GetFileName(fullInstanceDir),
            DirectoryPath = fullWorkingDir,
            EulaAccepted = metadata.EulaAccepted || eulaFromFile
        };

        return new FrontendServerProfile(metadata, properties, isManaged, InstanceDirectory: fullInstanceDir);
    }

    public static string AllocateServerInstanceDirectory(string launcherDirectory, string displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(launcherDirectory);

        var versionsRoot = Path.Combine(Path.GetFullPath(launcherDirectory), "versions");
        Directory.CreateDirectory(versionsRoot);

        var baseFolderName = SanitizeFolderName(displayName);
        var candidate = Path.Combine(versionsRoot, baseFolderName);
        var suffix = 2;
        while (Directory.Exists(candidate) && Directory.EnumerateFileSystemEntries(candidate).Any())
        {
            candidate = Path.Combine(versionsRoot, $"{baseFolderName}-{suffix}");
            suffix++;
        }

        Directory.CreateDirectory(candidate);
        return Path.GetFullPath(candidate);
    }

    public static FrontendServerProfile SaveServerInstance(
        string instanceDirectory,
        MinecraftServerMetadata metadata,
        MinecraftServerPropertiesSnapshot properties)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceDirectory);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(properties);

        var fullInstanceDir = Path.GetFullPath(instanceDirectory);
        Directory.CreateDirectory(fullInstanceDir);

        var fullWorkingDir = string.IsNullOrWhiteSpace(metadata.DirectoryPath)
            ? fullInstanceDir
            : Path.GetFullPath(metadata.DirectoryPath);
        Directory.CreateDirectory(fullWorkingDir);

        var isManaged = string.Equals(
            NormalizeDirectoryPath(fullWorkingDir),
            NormalizeDirectoryPath(fullInstanceDir),
            GetPathComparison());

        var instanceName = Path.GetFileName(NormalizeDirectoryPath(fullInstanceDir));
        var normalizedMetadata = metadata with
        {
            Id = string.IsNullOrWhiteSpace(metadata.Id) ? BuildStableId(fullInstanceDir) : metadata.Id,
            Name = string.IsNullOrWhiteSpace(instanceName) ? metadata.Name.Trim() : instanceName,
            DirectoryPath = fullWorkingDir,
            MaxMemoryMb = Math.Clamp(metadata.MaxMemoryMb, 512, 131072),
            MinMemoryMb = Math.Clamp(metadata.MinMemoryMb, 256, Math.Clamp(metadata.MaxMemoryMb, 512, 131072))
        };

        var storedDto = new StoredServerMetadataDto
        {
            Id = normalizedMetadata.Id,
            Name = normalizedMetadata.Name,
            WorkingDirectory = isManaged ? null : fullWorkingDir,
            CoreKind = normalizedMetadata.CoreKind.ToString(),
            MinecraftVersion = normalizedMetadata.MinecraftVersion,
            CoreVersion = normalizedMetadata.CoreVersion,
            LaunchTarget = normalizedMetadata.LaunchTarget,
            MaxMemoryMb = normalizedMetadata.MaxMemoryMb,
            MinMemoryMb = normalizedMetadata.MinMemoryMb,
            JavaExecutablePath = normalizedMetadata.JavaExecutablePath,
            CustomJvmArguments = normalizedMetadata.CustomJvmArguments,
            UseNoGui = normalizedMetadata.UseNoGui,
            EulaAccepted = normalizedMetadata.EulaAccepted
        };

        var metadataPath = Path.Combine(fullInstanceDir, MetadataFileName);
        File.WriteAllText(metadataPath, JsonSerializer.Serialize(storedDto, JsonOptions), Utf8NoBom);

        var propertiesPath = Path.Combine(fullWorkingDir, PropertiesFileName);
        MinecraftServerPropertiesService.WritePropertiesFile(propertiesPath, properties);

        var eulaPath = Path.Combine(fullWorkingDir, EulaFileName);
        if (normalizedMetadata.EulaAccepted || File.Exists(eulaPath))
        {
            MinecraftServerPropertiesService.WriteEulaFile(eulaPath, normalizedMetadata.EulaAccepted);
        }

        return new FrontendServerProfile(normalizedMetadata, properties, isManaged, InstanceDirectory: fullInstanceDir);
    }

    public static FrontendServerProfile ImportIntoLauncherDirectory(
        string launcherDirectory,
        string targetFileOrDirectoryPath,
        string? customDisplayName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(launcherDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetFileOrDirectoryPath);

        var fullLauncherDir = NormalizeDirectoryPath(launcherDirectory);
        var versionsRoot = NormalizeDirectoryPath(Path.Combine(fullLauncherDir, "versions"));
        var fullPath = Path.GetFullPath(targetFileOrDirectoryPath);

        if (Directory.Exists(fullPath))
        {
            return ImportDirectoryIntoLauncherVersions(fullLauncherDir, versionsRoot, fullPath, customDisplayName);
        }

        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("The selected server file or directory does not exist.", fullPath);
        }

        var parentDir = Path.GetDirectoryName(fullPath)
                        ?? throw new InvalidOperationException("Unable to determine parent directory of server file.");
        var looksLikeExistingServerFolder =
            File.Exists(Path.Combine(parentDir, PropertiesFileName)) ||
            File.Exists(Path.Combine(parentDir, EulaFileName)) ||
            File.Exists(Path.Combine(parentDir, MetadataFileName));

        if (looksLikeExistingServerFolder)
        {
            return ImportDirectoryIntoLauncherVersions(
                fullLauncherDir,
                versionsRoot,
                parentDir,
                customDisplayName,
                preferredLaunchTarget: Path.GetRelativePath(parentDir, fullPath).Replace('\\', '/'));
        }

        var jarFileName = Path.GetFileName(fullPath);
        var defaultName = string.IsNullOrWhiteSpace(customDisplayName)
            ? Path.GetFileNameWithoutExtension(jarFileName)
            : customDisplayName.Trim();
        var instanceDir = AllocateServerInstanceDirectory(fullLauncherDir, defaultName);
        var copiedJarPath = Path.Combine(instanceDir, jarFileName);
        File.Copy(fullPath, copiedJarPath, overwrite: true);

        var target = new ResolvedMinecraftServerLaunchTarget(
            MinecraftServerLaunchTargetKind.Jar,
            jarFileName,
            copiedJarPath);
        var (coreKind, mcVersion, coreVersion) = InferServerCoreAndVersion(instanceDir, target);
        var metadata = new MinecraftServerMetadata(
            Id: Guid.NewGuid().ToString("N"),
            Name: Path.GetFileName(instanceDir),
            DirectoryPath: instanceDir,
            CoreKind: coreKind,
            MinecraftVersion: mcVersion,
            CoreVersion: coreVersion,
            LaunchTarget: jarFileName,
            MaxMemoryMb: 2048,
            MinMemoryMb: 512,
            JavaExecutablePath: string.Empty,
            CustomJvmArguments: string.Empty,
            UseNoGui: true,
            EulaAccepted: false);

        return SaveServerInstance(instanceDir, metadata, new MinecraftServerPropertiesSnapshot());
    }

    private static FrontendServerProfile ImportDirectoryIntoLauncherVersions(
        string fullLauncherDir,
        string versionsRoot,
        string directoryPath,
        string? customDisplayName,
        string? preferredLaunchTarget = null)
    {
        var fullWorkingDir = NormalizeDirectoryPath(directoryPath);
        if (string.Equals(fullWorkingDir, fullLauncherDir, GetPathComparison()) ||
            string.Equals(fullWorkingDir, versionsRoot, GetPathComparison()))
        {
            throw new InvalidOperationException("Cannot import the launcher root or versions root directory directly; select a specific server folder.");
        }

        var detectedTarget = DetectRunnableTargetForAnyPlatform(fullWorkingDir, preferredLaunchTarget)
                             ?? throw new InvalidOperationException("No runnable server JAR or Forge/NeoForge argument file was found in the selected folder.");

        var isAlreadyInVersions = IsDirectChildDirectoryOf(fullWorkingDir, versionsRoot);
        var desiredName = string.IsNullOrWhiteSpace(customDisplayName)
            ? Path.GetFileName(fullWorkingDir)
            : customDisplayName.Trim();
        var instanceDir = isAlreadyInVersions
            ? fullWorkingDir
            : AllocateServerInstanceDirectory(fullLauncherDir, desiredName);

        var existing = TryLoadProfileFromDirectory(fullWorkingDir, isManagedDirectory: isAlreadyInVersions);
        var (inferredCore, inferredMcVersion, inferredCoreVersion) = InferServerCoreAndVersion(fullWorkingDir, detectedTarget);

        var baseMetadata = existing?.Metadata ?? new MinecraftServerMetadata(
            Id: BuildStableId(instanceDir),
            Name: Path.GetFileName(instanceDir),
            DirectoryPath: fullWorkingDir,
            CoreKind: inferredCore,
            MinecraftVersion: inferredMcVersion,
            CoreVersion: inferredCoreVersion,
            LaunchTarget: detectedTarget.RelativeOrFileName);

        var updatedMetadata = baseMetadata with
        {
            Name = Path.GetFileName(instanceDir),
            DirectoryPath = fullWorkingDir,
            LaunchTarget = preferredLaunchTarget ?? baseMetadata.LaunchTarget ?? detectedTarget.RelativeOrFileName,
            CoreKind = existing is null ? inferredCore : baseMetadata.CoreKind,
            MinecraftVersion = string.IsNullOrWhiteSpace(baseMetadata.MinecraftVersion) ? inferredMcVersion : baseMetadata.MinecraftVersion
        };

        var properties = existing?.Properties
                         ?? MinecraftServerPropertiesService.ReadPropertiesFile(Path.Combine(fullWorkingDir, PropertiesFileName));
        return SaveServerInstance(instanceDir, updatedMetadata, properties);
    }

    public static IReadOnlyList<FrontendServerProfile> LoadProfiles(FrontendRuntimePaths runtimePaths)
    {
        ArgumentNullException.ThrowIfNull(runtimePaths);

        var managedRoot = GetManagedServersRootDirectory(runtimePaths);
        var profiles = new List<FrontendServerProfile>();
        var seenDirectories = new HashSet<string>(GetPathComparer());

        if (Directory.Exists(managedRoot))
        {
            foreach (var directory in Directory.EnumerateDirectories(managedRoot, "*", SearchOption.TopDirectoryOnly)
                         .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                if (Path.GetFileName(directory).StartsWith('.'))
                {
                    continue;
                }

                var fullDir = Path.GetFullPath(directory);
                if (!seenDirectories.Add(fullDir))
                {
                    continue;
                }

                if (TryLoadProfileFromDirectory(fullDir, isManagedDirectory: true) is { } profile)
                {
                    profiles.Add(profile);
                }
            }
        }

        foreach (var externalDirectory in LoadExternalServerDirectories(runtimePaths))
        {
            if (string.IsNullOrWhiteSpace(externalDirectory) || !Directory.Exists(externalDirectory))
            {
                continue;
            }

            var fullDir = Path.GetFullPath(externalDirectory);
            if (!seenDirectories.Add(fullDir))
            {
                continue;
            }

            if (TryLoadProfileFromDirectory(fullDir, isManagedDirectory: false) is { } profile)
            {
                profiles.Add(profile);
            }
        }

        return profiles;
    }

    public static FrontendServerProfile? TryLoadProfileFromDirectory(string directoryPath, bool isManagedDirectory)
    {
        if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
        {
            return null;
        }

        var fullDirectory = Path.GetFullPath(directoryPath);
        var metadataPath = Path.Combine(fullDirectory, MetadataFileName);
        var propertiesPath = Path.Combine(fullDirectory, PropertiesFileName);
        var eulaPath = Path.Combine(fullDirectory, EulaFileName);

        var properties = MinecraftServerPropertiesService.ReadPropertiesFile(propertiesPath);
        var eulaFromFile = MinecraftServerPropertiesService.ReadEulaAcceptedFromFile(eulaPath);

        MinecraftServerMetadata? metadata = null;
        if (File.Exists(metadataPath))
        {
            metadata = TryReadMetadataFile(metadataPath, fullDirectory);
        }

        if (metadata is null)
        {
            var detectedTarget = DetectRunnableTargetForAnyPlatform(fullDirectory);
            if (detectedTarget is null && !File.Exists(propertiesPath))
            {
                return null;
            }

            var (inferredCore, inferredMcVersion, inferredCoreVersion) = InferServerCoreAndVersion(fullDirectory, detectedTarget);
            metadata = new MinecraftServerMetadata(
                Id: BuildStableId(fullDirectory),
                Name: Path.GetFileName(fullDirectory),
                DirectoryPath: fullDirectory,
                CoreKind: inferredCore,
                MinecraftVersion: inferredMcVersion,
                CoreVersion: inferredCoreVersion,
                LaunchTarget: detectedTarget?.RelativeOrFileName,
                MaxMemoryMb: 2048,
                MinMemoryMb: 512,
                JavaExecutablePath: string.Empty,
                CustomJvmArguments: string.Empty,
                UseNoGui: true,
                EulaAccepted: eulaFromFile);
        }
        else
        {
            metadata = metadata with
            {
                DirectoryPath = fullDirectory,
                EulaAccepted = metadata.EulaAccepted || eulaFromFile
            };
        }

        return new FrontendServerProfile(metadata, properties, isManagedDirectory);
    }

    public static string AllocateManagedServerDirectory(FrontendRuntimePaths runtimePaths, string displayName)
    {
        ArgumentNullException.ThrowIfNull(runtimePaths);

        var managedRoot = GetManagedServersRootDirectory(runtimePaths);
        Directory.CreateDirectory(managedRoot);

        var baseFolderName = SanitizeFolderName(displayName);
        var candidate = Path.Combine(managedRoot, baseFolderName);
        var suffix = 2;
        while (Directory.Exists(candidate) && Directory.EnumerateFileSystemEntries(candidate).Any())
        {
            candidate = Path.Combine(managedRoot, $"{baseFolderName}-{suffix}");
            suffix++;
        }

        Directory.CreateDirectory(candidate);
        return Path.GetFullPath(candidate);
    }

    public static FrontendServerProfile SaveProfile(
        MinecraftServerMetadata metadata,
        MinecraftServerPropertiesSnapshot properties,
        bool isManagedDirectory)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(properties);
        ArgumentException.ThrowIfNullOrWhiteSpace(metadata.DirectoryPath);

        var fullDirectory = Path.GetFullPath(metadata.DirectoryPath);
        Directory.CreateDirectory(fullDirectory);

        var normalizedMetadata = metadata with
        {
            Id = string.IsNullOrWhiteSpace(metadata.Id) ? BuildStableId(fullDirectory) : metadata.Id,
            Name = string.IsNullOrWhiteSpace(metadata.Name) ? Path.GetFileName(fullDirectory) : metadata.Name.Trim(),
            DirectoryPath = fullDirectory,
            MaxMemoryMb = Math.Clamp(metadata.MaxMemoryMb, 512, 131072),
            MinMemoryMb = Math.Clamp(metadata.MinMemoryMb, 256, Math.Clamp(metadata.MaxMemoryMb, 512, 131072))
        };

        var storedDto = new StoredServerMetadataDto
        {
            Id = normalizedMetadata.Id,
            Name = normalizedMetadata.Name,
            CoreKind = normalizedMetadata.CoreKind.ToString(),
            MinecraftVersion = normalizedMetadata.MinecraftVersion,
            CoreVersion = normalizedMetadata.CoreVersion,
            LaunchTarget = normalizedMetadata.LaunchTarget,
            MaxMemoryMb = normalizedMetadata.MaxMemoryMb,
            MinMemoryMb = normalizedMetadata.MinMemoryMb,
            JavaExecutablePath = normalizedMetadata.JavaExecutablePath,
            CustomJvmArguments = normalizedMetadata.CustomJvmArguments,
            UseNoGui = normalizedMetadata.UseNoGui,
            EulaAccepted = normalizedMetadata.EulaAccepted
        };

        var metadataPath = Path.Combine(fullDirectory, MetadataFileName);
        File.WriteAllText(metadataPath, JsonSerializer.Serialize(storedDto, JsonOptions), Utf8NoBom);

        var propertiesPath = Path.Combine(fullDirectory, PropertiesFileName);
        MinecraftServerPropertiesService.WritePropertiesFile(propertiesPath, properties);

        var eulaPath = Path.Combine(fullDirectory, EulaFileName);
        if (normalizedMetadata.EulaAccepted || File.Exists(eulaPath))
        {
            MinecraftServerPropertiesService.WriteEulaFile(eulaPath, normalizedMetadata.EulaAccepted);
        }

        return new FrontendServerProfile(normalizedMetadata, properties, isManagedDirectory);
    }

    public static FrontendServerProfile ImportExistingTarget(
        FrontendRuntimePaths runtimePaths,
        string targetFileOrDirectoryPath,
        string? customDisplayName = null)
    {
        ArgumentNullException.ThrowIfNull(runtimePaths);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetFileOrDirectoryPath);

        var fullPath = Path.GetFullPath(targetFileOrDirectoryPath);
        if (Directory.Exists(fullPath))
        {
            return ImportServerDirectory(runtimePaths, fullPath, customDisplayName);
        }

        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("The selected server file or directory does not exist.", fullPath);
        }

        var parentDir = Path.GetDirectoryName(fullPath)
                        ?? throw new InvalidOperationException("Unable to determine parent directory of server file.");
        var looksLikeExistingServerFolder =
            File.Exists(Path.Combine(parentDir, PropertiesFileName)) ||
            File.Exists(Path.Combine(parentDir, EulaFileName)) ||
            File.Exists(Path.Combine(parentDir, MetadataFileName));

        if (looksLikeExistingServerFolder)
        {
            return ImportServerDirectory(
                runtimePaths,
                parentDir,
                customDisplayName,
                preferredLaunchTarget: Path.GetRelativePath(parentDir, fullPath).Replace('\\', '/'));
        }

        // Copy standalone .jar into a clean managed server folder
        var jarFileName = Path.GetFileName(fullPath);
        var defaultName = string.IsNullOrWhiteSpace(customDisplayName)
            ? Path.GetFileNameWithoutExtension(jarFileName)
            : customDisplayName.Trim();
        var managedDirectory = AllocateManagedServerDirectory(runtimePaths, defaultName);
        var copiedJarPath = Path.Combine(managedDirectory, jarFileName);
        File.Copy(fullPath, copiedJarPath, overwrite: true);

        var target = new ResolvedMinecraftServerLaunchTarget(
            MinecraftServerLaunchTargetKind.Jar,
            jarFileName,
            copiedJarPath);
        var (coreKind, mcVersion, coreVersion) = InferServerCoreAndVersion(managedDirectory, target);
        var metadata = new MinecraftServerMetadata(
            Id: Guid.NewGuid().ToString("N"),
            Name: defaultName,
            DirectoryPath: managedDirectory,
            CoreKind: coreKind,
            MinecraftVersion: mcVersion,
            CoreVersion: coreVersion,
            LaunchTarget: jarFileName,
            MaxMemoryMb: 2048,
            MinMemoryMb: 512,
            JavaExecutablePath: string.Empty,
            CustomJvmArguments: string.Empty,
            UseNoGui: true,
            EulaAccepted: false);

        return SaveProfile(metadata, new MinecraftServerPropertiesSnapshot(), isManagedDirectory: true);
    }

    public static FrontendServerProfile RenameProfile(FrontendServerProfile profile, string newDisplayName)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentException.ThrowIfNullOrWhiteSpace(newDisplayName);

        var updatedMetadata = profile.Metadata with
        {
            Name = newDisplayName.Trim()
        };

        if (!string.IsNullOrWhiteSpace(profile.InstanceDirectory) &&
            !string.Equals(
                NormalizeDirectoryPath(profile.InstanceDirectory),
                NormalizeDirectoryPath(profile.Metadata.DirectoryPath),
                GetPathComparison()))
        {
            return SaveServerInstance(profile.InstanceDirectory, updatedMetadata, profile.Properties);
        }

        return SaveProfile(updatedMetadata, profile.Properties, profile.IsManagedDirectory);
    }

    public static void DeleteServer(
        FrontendRuntimePaths runtimePaths,
        FrontendServerProfile profile,
        bool deleteFilesIfExternal = false)
    {
        ArgumentNullException.ThrowIfNull(runtimePaths);
        ArgumentNullException.ThrowIfNull(profile);

        var fullTarget = NormalizeDirectoryPath(profile.Metadata.DirectoryPath);
        var managedRoot = NormalizeDirectoryPath(GetManagedServersRootDirectory(runtimePaths));
        var isDirectManagedDirectory = profile.IsManagedDirectory && IsDirectChildDirectoryOf(fullTarget, managedRoot);

        if (!isDirectManagedDirectory)
        {
            var externals = LoadExternalServerDirectories(runtimePaths)
                .Where(dir => !string.Equals(NormalizeDirectoryPath(dir), fullTarget, GetPathComparison()))
                .ToArray();
            SaveExternalServerDirectories(runtimePaths, externals);

            if (!deleteFilesIfExternal || string.Equals(fullTarget, managedRoot, GetPathComparison()))
            {
                return;
            }
        }

        if (Directory.Exists(fullTarget) && !string.Equals(fullTarget, managedRoot, GetPathComparison()))
        {
            Directory.Delete(fullTarget, recursive: true);
        }
    }

    public static string? ReadSelectedServerId(FrontendRuntimePaths runtimePaths)
    {
        var localConfig = runtimePaths.OpenLocalConfigProvider();
        if (!localConfig.Exists(SelectedServerIdConfigKey))
        {
            return null;
        }

        try
        {
            var id = localConfig.Get<string>(SelectedServerIdConfigKey);
            return string.IsNullOrWhiteSpace(id) ? null : id.Trim();
        }
        catch
        {
            return null;
        }
    }

    public static void PersistSelectedServerId(FrontendRuntimePaths runtimePaths, string? serverId)
    {
        var localConfig = runtimePaths.OpenLocalConfigProvider();
        localConfig.Set(SelectedServerIdConfigKey, serverId ?? string.Empty);
        localConfig.Sync();
    }

    private static FrontendServerProfile ImportServerDirectory(
        FrontendRuntimePaths runtimePaths,
        string directoryPath,
        string? customDisplayName,
        string? preferredLaunchTarget = null)
    {
        var fullDirectory = NormalizeDirectoryPath(directoryPath);
        var managedRoot = NormalizeDirectoryPath(GetManagedServersRootDirectory(runtimePaths));
        if (string.Equals(fullDirectory, managedRoot, GetPathComparison()))
        {
            throw new InvalidOperationException("Cannot import the managed Servers root directory directly; select a specific server folder.");
        }

        var detectedTarget = DetectRunnableTargetForAnyPlatform(fullDirectory, preferredLaunchTarget)
                             ?? throw new InvalidOperationException("No runnable server JAR or Forge/NeoForge argument file was found in the selected folder.");

        var isManaged = IsDirectChildDirectoryOf(fullDirectory, managedRoot);
        if (!isManaged)
        {
            RegisterExternalServerDirectory(runtimePaths, fullDirectory);
        }

        var existing = TryLoadProfileFromDirectory(fullDirectory, isManaged);
        var (inferredCore, inferredMcVersion, inferredCoreVersion) = InferServerCoreAndVersion(fullDirectory, detectedTarget);

        var baseMetadata = existing?.Metadata ?? new MinecraftServerMetadata(
            Id: BuildStableId(fullDirectory),
            Name: Path.GetFileName(fullDirectory),
            DirectoryPath: fullDirectory,
            CoreKind: inferredCore,
            MinecraftVersion: inferredMcVersion,
            CoreVersion: inferredCoreVersion,
            LaunchTarget: detectedTarget.RelativeOrFileName);

        var updatedMetadata = baseMetadata with
        {
            Name = string.IsNullOrWhiteSpace(customDisplayName) ? baseMetadata.Name : customDisplayName.Trim(),
            LaunchTarget = preferredLaunchTarget ?? baseMetadata.LaunchTarget ?? detectedTarget.RelativeOrFileName,
            CoreKind = existing is null ? inferredCore : baseMetadata.CoreKind,
            MinecraftVersion = string.IsNullOrWhiteSpace(baseMetadata.MinecraftVersion) ? inferredMcVersion : baseMetadata.MinecraftVersion
        };

        var properties = existing?.Properties
                         ?? MinecraftServerPropertiesService.ReadPropertiesFile(Path.Combine(fullDirectory, PropertiesFileName));
        return SaveProfile(updatedMetadata, properties, isManaged);
    }

    private static ResolvedMinecraftServerLaunchTarget? DetectRunnableTargetForAnyPlatform(
        string directoryPath,
        string? preferredTarget = null)
    {
        var currentPlatform = MinecraftServerLaunchPlanner.DetectCurrentPlatform();
        return MinecraftServerLaunchPlanner.ResolveLaunchTarget(directoryPath, preferredTarget, currentPlatform)
               ?? MinecraftServerLaunchPlanner.ResolveLaunchTarget(directoryPath, preferredTarget, MinecraftServerPlatformKind.Linux)
               ?? MinecraftServerLaunchPlanner.ResolveLaunchTarget(directoryPath, preferredTarget, MinecraftServerPlatformKind.Windows);
    }

    private static (MinecraftServerCoreKind CoreKind, string MinecraftVersion, string? CoreVersion) InferServerCoreAndVersion(
        string serverDirectory,
        ResolvedMinecraftServerLaunchTarget? target)
    {
        if (target is null)
        {
            return (MinecraftServerCoreKind.CustomJar, "1.21.4", null);
        }

        if (target.Kind == MinecraftServerLaunchTargetKind.ArgumentFile)
        {
            var normalized = target.RelativeOrFileName.Replace('\\', '/');
            // e.g. libraries/net/minecraftforge/forge/1.20.1-47.3.0/unix_args.txt
            var forgeMatch = Regex.Match(normalized, @"minecraftforge/forge/([^/]+)-([^/]+)/", RegexOptions.IgnoreCase);
            if (forgeMatch.Success)
            {
                return (MinecraftServerCoreKind.ForgeArgs, forgeMatch.Groups[1].Value, $"Forge {forgeMatch.Groups[2].Value}");
            }

            // e.g. libraries/net/neoforged/neoforge/21.1.77/unix_args.txt -> NeoForge 21.1 => MC 1.21.1
            var neoForgeMatch = Regex.Match(normalized, @"neoforged/neoforge/(\d+)\.(\d+)\.([^/]+)/", RegexOptions.IgnoreCase);
            if (neoForgeMatch.Success)
            {
                var major = neoForgeMatch.Groups[1].Value;
                var minor = neoForgeMatch.Groups[2].Value;
                var mcVer = minor == "0" ? $"1.{major}" : $"1.{major}.{minor}";
                return (MinecraftServerCoreKind.ForgeArgs, mcVer, $"NeoForge {neoForgeMatch.Groups[1].Value}.{neoForgeMatch.Groups[2].Value}.{neoForgeMatch.Groups[3].Value}");
            }

            return (MinecraftServerCoreKind.ForgeArgs, "1.20.1", "Forge/NeoForge");
        }

        var fileName = Path.GetFileName(target.FullPath);
        var coreKind = fileName.Contains("fabric", StringComparison.OrdinalIgnoreCase)
            ? MinecraftServerCoreKind.Fabric
            : fileName.StartsWith("paper", StringComparison.OrdinalIgnoreCase)
                ? MinecraftServerCoreKind.Paper
                : string.Equals(fileName, "server.jar", StringComparison.OrdinalIgnoreCase)
                    ? MinecraftServerCoreKind.Vanilla
                    : MinecraftServerCoreKind.CustomJar;

        string? inferredCoreLabel = coreKind == MinecraftServerCoreKind.CustomJar
            ? fileName.Contains("purpur", StringComparison.OrdinalIgnoreCase)
                ? "Purpur"
                : fileName.Contains("spigot", StringComparison.OrdinalIgnoreCase)
                    ? "Spigot"
                    : null
            : null;

        // Try reading version.json inside the jar archive if present (Vanilla / Paper / Fabric bundler jars often embed version.json)
        if (TryReadVersionFromJarArchive(target.FullPath) is { } jarMcVersion)
        {
            return (coreKind, jarMcVersion, inferredCoreLabel);
        }

        var versionMatch = Regex.Match(fileName, @"(1\.\d+(?:\.\d+)?|2[5-9]\.\d+(?:\.\d+)?)");
        var inferredVersion = versionMatch.Success ? versionMatch.Groups[1].Value : "1.21.4";
        return (coreKind, inferredVersion, inferredCoreLabel);
    }

    private static string? TryReadVersionFromJarArchive(string jarPath)
    {
        try
        {
            using var archive = ZipFile.OpenRead(jarPath);
            var versionEntry = archive.GetEntry("version.json");
            if (versionEntry is not null)
            {
                using var stream = versionEntry.Open();
                using var doc = JsonDocument.Parse(stream);
                if (doc.RootElement.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String)
                {
                    var id = idProp.GetString();
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        return id.Split(' ', '/')[0].Trim();
                    }
                }
            }

            var installProperties = archive.GetEntry("install.properties");
            if (installProperties is not null)
            {
                using var stream = installProperties.Open();
                using var reader = new StreamReader(stream, Encoding.UTF8);
                while (reader.ReadLine() is { } line)
                {
                    if (line.StartsWith("game-version=", StringComparison.OrdinalIgnoreCase))
                    {
                        var version = line["game-version=".Length..].Trim();
                        if (!string.IsNullOrWhiteSpace(version))
                        {
                            return version;
                        }
                    }
                }
            }
        }
        catch
        {
            // Ignore malformed or non-zip files.
        }

        return null;
    }

    private static StoredServerMetadataDto? TryReadMetadataDto(string metadataPath)
    {
        try
        {
            if (!File.Exists(metadataPath))
            {
                return null;
            }

            var rawJson = File.ReadAllText(metadataPath, Encoding.UTF8);
            return JsonSerializer.Deserialize<StoredServerMetadataDto>(rawJson, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static MinecraftServerMetadata? BuildMetadataFromDto(
        StoredServerMetadataDto? dto,
        string fullWorkingDirectory,
        string fallbackDisplayName)
    {
        if (dto is null)
        {
            return null;
        }

        if (!Enum.TryParse<MinecraftServerCoreKind>(dto.CoreKind, ignoreCase: true, out var coreKind))
        {
            coreKind = MinecraftServerCoreKind.CustomJar;
        }

        return new MinecraftServerMetadata(
            Id: string.IsNullOrWhiteSpace(dto.Id) ? BuildStableId(fullWorkingDirectory) : dto.Id,
            Name: string.IsNullOrWhiteSpace(dto.Name) ? fallbackDisplayName : dto.Name,
            DirectoryPath: fullWorkingDirectory,
            CoreKind: coreKind,
            MinecraftVersion: string.IsNullOrWhiteSpace(dto.MinecraftVersion) ? "1.21.4" : dto.MinecraftVersion,
            CoreVersion: dto.CoreVersion,
            LaunchTarget: dto.LaunchTarget,
            MaxMemoryMb: dto.MaxMemoryMb <= 0 ? 2048 : dto.MaxMemoryMb,
            MinMemoryMb: dto.MinMemoryMb <= 0 ? 512 : dto.MinMemoryMb,
            JavaExecutablePath: dto.JavaExecutablePath ?? string.Empty,
            CustomJvmArguments: dto.CustomJvmArguments ?? string.Empty,
            UseNoGui: dto.UseNoGui ?? true,
            EulaAccepted: dto.EulaAccepted);
    }

    private static MinecraftServerMetadata? TryReadMetadataFile(string metadataPath, string fullDirectory)
    {
        return BuildMetadataFromDto(
            TryReadMetadataDto(metadataPath),
            fullDirectory,
            Path.GetFileName(fullDirectory));
    }

    private static IReadOnlyList<string> LoadExternalServerDirectories(FrontendRuntimePaths runtimePaths)
    {
        var localConfig = runtimePaths.OpenLocalConfigProvider();
        if (!localConfig.Exists(ExternalDirectoriesConfigKey))
        {
            return [];
        }

        try
        {
            var rawJson = localConfig.Get<string>(ExternalDirectoriesConfigKey);
            if (string.IsNullOrWhiteSpace(rawJson))
            {
                return [];
            }

            return JsonSerializer.Deserialize<string[]>(rawJson) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private static void RegisterExternalServerDirectory(FrontendRuntimePaths runtimePaths, string directoryPath)
    {
        var fullPath = Path.GetFullPath(directoryPath);
        var current = LoadExternalServerDirectories(runtimePaths).ToList();
        if (current.Any(existing => string.Equals(Path.GetFullPath(existing), fullPath, GetPathComparison())))
        {
            return;
        }

        current.Add(fullPath);
        SaveExternalServerDirectories(runtimePaths, current);
    }

    private static void SaveExternalServerDirectories(FrontendRuntimePaths runtimePaths, IReadOnlyList<string> directories)
    {
        var localConfig = runtimePaths.OpenLocalConfigProvider();
        localConfig.Set(ExternalDirectoriesConfigKey, JsonSerializer.Serialize(directories));
        localConfig.Sync();
    }

    private static string NormalizeDirectoryPath(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full);
        return string.Equals(full, root, GetPathComparison())
            ? full
            : full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private static bool IsDirectChildDirectoryOf(string candidatePath, string parentDirectoryPath)
    {
        var normalizedCandidate = NormalizeDirectoryPath(candidatePath);
        var normalizedParent = NormalizeDirectoryPath(parentDirectoryPath);
        if (string.Equals(normalizedCandidate, normalizedParent, GetPathComparison()))
        {
            return false;
        }

        var candidateParent = Path.GetDirectoryName(normalizedCandidate);
        if (string.IsNullOrWhiteSpace(candidateParent))
        {
            return false;
        }

        return string.Equals(NormalizeDirectoryPath(candidateParent), normalizedParent, GetPathComparison());
    }

    private static string BuildStableId(string fullDirectoryPath)
    {
        var normalized = OperatingSystem.IsWindows()
            ? fullDirectoryPath.ToLowerInvariant()
            : fullDirectoryPath;
        var bytes = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(bytes)[..16].ToLowerInvariant();
    }

    private static string SanitizeFolderName(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return "minecraft-server";
        }

        var invalidChars = Path.GetInvalidFileNameChars();
        var cleaned = new string(displayName.Trim()
            .Select(ch => invalidChars.Contains(ch) ? '-' : ch)
            .ToArray())
            .Trim(' ', '.');
        return string.IsNullOrWhiteSpace(cleaned) ? "minecraft-server" : cleaned;
    }

    private static StringComparer GetPathComparer()
    {
        return OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    }

    private static StringComparison GetPathComparison()
    {
        return OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    }

    private sealed class StoredServerMetadataDto
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public string? WorkingDirectory { get; set; }
        public string? CoreKind { get; set; }
        public string? MinecraftVersion { get; set; }
        public string? CoreVersion { get; set; }
        public string? LaunchTarget { get; set; }
        public int MaxMemoryMb { get; set; }
        public int MinMemoryMb { get; set; }
        public string? JavaExecutablePath { get; set; }
        public string? CustomJvmArguments { get; set; }
        public bool? UseNoGui { get; set; }
        public bool EulaAccepted { get; set; }
    }
}
