using System;
using System.Collections.Generic;

namespace PCL.Core.Minecraft.Server;

public enum MinecraftServerCoreKind
{
    Vanilla = 0,
    Paper = 1,
    Fabric = 2,
    CustomJar = 3,
    ForgeArgs = 4
}

public enum MinecraftServerProcessState
{
    Stopped = 0,
    Preparing = 1,
    Starting = 2,
    Running = 3,
    Stopping = 4,
    Faulted = 5
}

public enum MinecraftServerPlatformKind
{
    Windows = 0,
    Linux = 1,
    MacOS = 2
}

public enum MinecraftServerLaunchTargetKind
{
    Jar = 0,
    ArgumentFile = 1
}

public enum MinecraftServerLogSignal
{
    None = 0,
    Ready = 1,
    PortBindFailed = 2,
    EulaRequired = 3
}

public sealed record MinecraftServerMetadata(
    string Id,
    string Name,
    string DirectoryPath,
    MinecraftServerCoreKind CoreKind,
    string MinecraftVersion,
    string? CoreVersion,
    string? LaunchTarget,
    int MaxMemoryMb = 2048,
    int MinMemoryMb = 512,
    string JavaExecutablePath = "",
    string CustomJvmArguments = "",
    bool UseNoGui = true,
    bool EulaAccepted = false);

public sealed record MinecraftServerPropertiesSnapshot(
    int ServerPort = 25565,
    bool OnlineMode = true,
    int MaxPlayers = 20,
    string GameMode = "survival",
    string Difficulty = "normal",
    string Motd = "A Minecraft Server",
    string LevelName = "world");

public sealed record MinecraftServerDiagnosticFileEntry(
    string Category,
    string RelativePath,
    string FullPath,
    DateTime LastWriteTimeUtc,
    long SizeBytes);

public sealed record MinecraftServerDiagnosticsReport(
    bool HasCrashOrFault,
    int? LastExitCode,
    string? Headline,
    string DetailExcerpt,
    string? LatestCrashReportPath,
    IReadOnlyList<MinecraftServerDiagnosticFileEntry> Files);

public sealed record ResolvedMinecraftServerLaunchTarget(
    MinecraftServerLaunchTargetKind Kind,
    string RelativeOrFileName,
    string FullPath);

public sealed record MinecraftServerLaunchPlan(
    string JavaExecutablePath,
    string WorkingDirectory,
    ResolvedMinecraftServerLaunchTarget Target,
    IReadOnlyList<string> Arguments,
    string StandaloneScriptFileName,
    string StandaloneScriptContent);
