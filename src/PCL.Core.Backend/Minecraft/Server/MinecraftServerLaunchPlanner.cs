using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using PCL.Core.Minecraft.Launch;

namespace PCL.Core.Minecraft.Server;

public static class MinecraftServerLaunchPlanner
{
    public static MinecraftServerPlatformKind DetectCurrentPlatform()
    {
        if (OperatingSystem.IsWindows())
        {
            return MinecraftServerPlatformKind.Windows;
        }

        if (OperatingSystem.IsMacOS())
        {
            return MinecraftServerPlatformKind.MacOS;
        }

        return MinecraftServerPlatformKind.Linux;
    }

    public static MinecraftLaunchJavaRequirementResult EvaluateJavaRequirement(
        string? minecraftVersion,
        MinecraftServerCoreKind coreKind = MinecraftServerCoreKind.Vanilla,
        int? manifestRequiredMajorVersion = null)
    {
        var parsedVersion = TryParseMinecraftSortableVersion(minecraftVersion);
        var inferredMajor = manifestRequiredMajorVersion ?? InferRecommendedJavaMajorVersion(parsedVersion, coreKind);
        var releaseTime = InferReleaseTime(parsedVersion);

        var result = MinecraftLaunchJavaRequirementService.Evaluate(new MinecraftLaunchJavaRequirementRequest(
            IsVersionInfoValid: parsedVersion is not null,
            ReleaseTime: releaseTime,
            VanillaVersion: parsedVersion,
            HasOptiFine: false,
            HasForge: coreKind == MinecraftServerCoreKind.ForgeArgs,
            ForgeVersion: null,
            HasCleanroom: false,
            HasFabric: coreKind == MinecraftServerCoreKind.Fabric,
            HasLiteLoader: false,
            HasLabyMod: false,
            JsonRequiredMajorVersion: manifestRequiredMajorVersion,
            MojangRecommendedMajorVersion: inferredMajor,
            MojangRecommendedComponent: null));

        // Paper 1.20.5+ and 1.21+ require Java 21+; Paper 1.18-1.20.4 requires Java 17+.
        if (coreKind == MinecraftServerCoreKind.Paper && parsedVersion is not null)
        {
            if (parsedVersion >= new Version(20, 0, 5))
            {
                var min21 = new Version(21, 0, 0, 0);
                if (result.MinimumVersion < min21)
                {
                    result = result with
                    {
                        MinimumVersion = min21,
                        RecommendedMajorVersion = Math.Max(result.RecommendedMajorVersion, 21)
                    };
                }
            }
            else if (parsedVersion.Major >= 18)
            {
                var min17 = new Version(17, 0, 0, 0);
                if (result.MinimumVersion < min17)
                {
                    result = result with
                    {
                        MinimumVersion = min17,
                        RecommendedMajorVersion = Math.Max(result.RecommendedMajorVersion, 17)
                    };
                }
            }
        }

        return result;
    }

    public static bool IsJavaMajorCompatible(int? runtimeMajorVersion, MinecraftLaunchJavaRequirementResult requirement)
    {
        ArgumentNullException.ThrowIfNull(requirement);
        if (runtimeMajorVersion is null || runtimeMajorVersion <= 0)
        {
            return false;
        }

        var major = runtimeMajorVersion.Value;
        var candidateVersion = major <= 8
            ? new Version(1, major, 0, 999)
            : new Version(major, 0, 999, 999);

        return candidateVersion >= requirement.MinimumVersion && candidateVersion <= requirement.MaximumVersion;
    }

    public static ResolvedMinecraftServerLaunchTarget? ResolveLaunchTarget(
        string serverDirectory,
        string? configuredLaunchTarget,
        MinecraftServerPlatformKind platform)
    {
        if (string.IsNullOrWhiteSpace(serverDirectory) || !Directory.Exists(serverDirectory))
        {
            return null;
        }

        var expectedArgFileName = platform == MinecraftServerPlatformKind.Windows
            ? "win_args.txt"
            : "unix_args.txt";

        if (!string.IsNullOrWhiteSpace(configuredLaunchTarget))
        {
            var trimmed = configuredLaunchTarget.Trim();
            if (trimmed.StartsWith('@'))
            {
                trimmed = trimmed[1..].Trim();
            }

            var adaptedRelative = AdaptPlatformArgFilePath(trimmed, expectedArgFileName);
            var candidatePath = Path.IsPathRooted(adaptedRelative)
                ? adaptedRelative
                : Path.Combine(serverDirectory, adaptedRelative.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));

            if (File.Exists(candidatePath))
            {
                var isArgFile = candidatePath.EndsWith("_args.txt", StringComparison.OrdinalIgnoreCase);
                var relative = Path.GetRelativePath(serverDirectory, candidatePath).Replace('\\', '/');
                return new ResolvedMinecraftServerLaunchTarget(
                    isArgFile ? MinecraftServerLaunchTargetKind.ArgumentFile : MinecraftServerLaunchTargetKind.Jar,
                    relative,
                    Path.GetFullPath(candidatePath));
            }
        }

        // 1. Check modern Forge / NeoForge argument files in libraries/
        var librariesDirectory = Path.Combine(serverDirectory, "libraries");
        if (Directory.Exists(librariesDirectory))
        {
            var argFile = Directory.EnumerateFiles(librariesDirectory, expectedArgFileName, SearchOption.AllDirectories)
                .OrderByDescending(path => path, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (argFile is not null)
            {
                var relative = Path.GetRelativePath(serverDirectory, argFile).Replace('\\', '/');
                return new ResolvedMinecraftServerLaunchTarget(
                    MinecraftServerLaunchTargetKind.ArgumentFile,
                    relative,
                    Path.GetFullPath(argFile));
            }
        }

        // 2. Check well-known jar names in root directory
        string[] preferredJars =
        [
            "server.jar",
            "fabric-server-launch.jar",
            "paper.jar",
            "purpur.jar",
            "spigot.jar"
        ];

        foreach (var preferred in preferredJars)
        {
            var candidate = Path.Combine(serverDirectory, preferred);
            if (File.Exists(candidate))
            {
                return new ResolvedMinecraftServerLaunchTarget(
                    MinecraftServerLaunchTargetKind.Jar,
                    preferred,
                    Path.GetFullPath(candidate));
            }
        }

        // 3. Pick best matching .jar in top-level server directory (excluding installer jars)
        var topJars = Directory.EnumerateFiles(serverDirectory, "*.jar", SearchOption.TopDirectoryOnly)
            .Where(path => !Path.GetFileName(path).Contains("installer", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(ScoreServerJarCandidate)
            .ThenBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (topJars.Length > 0)
        {
            var chosen = topJars[0];
            return new ResolvedMinecraftServerLaunchTarget(
                MinecraftServerLaunchTargetKind.Jar,
                Path.GetFileName(chosen),
                Path.GetFullPath(chosen));
        }

        return null;
    }

    public static MinecraftServerLaunchPlan BuildLaunchPlan(
        MinecraftServerMetadata metadata,
        string resolvedJavaExecutablePath,
        MinecraftServerPlatformKind platform)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentException.ThrowIfNullOrWhiteSpace(resolvedJavaExecutablePath);

        var target = ResolveLaunchTarget(metadata.DirectoryPath, metadata.LaunchTarget, platform)
                     ?? throw new FileNotFoundException("No runnable server JAR or launch argument file was found in the server directory.");

        var maxMem = Math.Clamp(metadata.MaxMemoryMb, 512, 131072);
        var minMem = Math.Clamp(metadata.MinMemoryMb, 256, maxMem);

        var arguments = new List<string>
        {
            $"-Xms{minMem}M",
            $"-Xmx{maxMem}M",
            "-Dfile.encoding=UTF-8",
            "-Dstdout.encoding=UTF-8",
            "-Dstderr.encoding=UTF-8"
        };

        foreach (var customArg in SplitCommandLineArguments(metadata.CustomJvmArguments))
        {
            arguments.Add(customArg);
        }

        var userJvmArgsPath = Path.Combine(metadata.DirectoryPath, "user_jvm_args.txt");
        if (target.Kind == MinecraftServerLaunchTargetKind.ArgumentFile && File.Exists(userJvmArgsPath))
        {
            arguments.Add("@user_jvm_args.txt");
        }

        if (target.Kind == MinecraftServerLaunchTargetKind.ArgumentFile)
        {
            arguments.Add($"@{target.RelativeOrFileName}");
        }
        else
        {
            arguments.Add("-jar");
            arguments.Add(target.RelativeOrFileName);
        }

        if (metadata.UseNoGui)
        {
            arguments.Add("nogui");
        }

        var (scriptFileName, scriptContent) = BuildStandaloneStartScript(
            resolvedJavaExecutablePath,
            arguments,
            platform);

        return new MinecraftServerLaunchPlan(
            resolvedJavaExecutablePath,
            Path.GetFullPath(metadata.DirectoryPath),
            target,
            arguments,
            scriptFileName,
            scriptContent);
    }

    public static (string FileName, string Content) BuildStandaloneStartScript(
        string javaExecutablePath,
        IReadOnlyList<string> arguments,
        MinecraftServerPlatformKind platform)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(javaExecutablePath);
        ArgumentNullException.ThrowIfNull(arguments);

        if (platform == MinecraftServerPlatformKind.Windows)
        {
            var joinedArgs = string.Join(" ", arguments.Select(EscapeWindowsBatchArgument));
            var content = string.Join(
                "\r\n",
                "@echo off",
                "chcp 65001 >nul",
                "cd /d \"%~dp0\"",
                $"{EscapeWindowsBatchExecutable(javaExecutablePath)} {joinedArgs}",
                string.Empty);
            return ("start.cmd", content);
        }

        var scriptName = platform == MinecraftServerPlatformKind.MacOS ? "start.command" : "start.sh";
        var posixArgs = string.Join(" ", arguments.Select(EscapePosixArgument));
        var posixContent = string.Join(
            "\n",
            "#!/usr/bin/env sh",
            "cd \"$(dirname \"$0\")\" || exit 1",
            $"exec {EscapePosixArgument(javaExecutablePath)} {posixArgs}",
            string.Empty);
        return (scriptName, posixContent);
    }

    public static string NormalizeConsoleCommand(string? rawCommand)
    {
        if (string.IsNullOrWhiteSpace(rawCommand))
        {
            return string.Empty;
        }

        var trimmed = rawCommand.Trim();
        if (trimmed.StartsWith('/'))
        {
            trimmed = trimmed[1..].TrimStart();
        }

        return trimmed;
    }

    public static MinecraftServerLogSignal InspectLogLine(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return MinecraftServerLogSignal.None;
        }

        if (line.Contains("Done (", StringComparison.Ordinal) &&
            line.Contains("For help, type", StringComparison.OrdinalIgnoreCase))
        {
            return MinecraftServerLogSignal.Ready;
        }

        if (line.Contains("FAILED TO BIND TO PORT", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("Address already in use", StringComparison.OrdinalIgnoreCase))
        {
            return MinecraftServerLogSignal.PortBindFailed;
        }

        if (line.Contains("You need to agree to the EULA", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("Failed to load eula.txt", StringComparison.OrdinalIgnoreCase))
        {
            return MinecraftServerLogSignal.EulaRequired;
        }

        return MinecraftServerLogSignal.None;
    }

    public static IReadOnlyList<string> SplitCommandLineArguments(string? rawArguments)
    {
        if (string.IsNullOrWhiteSpace(rawArguments))
        {
            return [];
        }

        var results = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;
        var quoteChar = '\0';

        for (var i = 0; i < rawArguments.Length; i++)
        {
            var ch = rawArguments[i];
            if (inQuotes)
            {
                if (ch == '\\' && i + 1 < rawArguments.Length && rawArguments[i + 1] == quoteChar)
                {
                    current.Append(quoteChar);
                    i++;
                }
                else if (ch == quoteChar)
                {
                    inQuotes = false;
                }
                else
                {
                    current.Append(ch);
                }

                continue;
            }

            if (ch is '"' or '\'')
            {
                inQuotes = true;
                quoteChar = ch;
                continue;
            }

            if (char.IsWhiteSpace(ch))
            {
                if (current.Length > 0)
                {
                    results.Add(current.ToString());
                    current.Clear();
                }

                continue;
            }

            current.Append(ch);
        }

        if (current.Length > 0)
        {
            results.Add(current.ToString());
        }

        return results;
    }

    /// <summary>
    /// Converts a Minecraft version string (e.g. "1.21.4", "1.20.5", "1.16.5", "26.1") into the sortable
    /// internal Version representation used by <see cref="MinecraftLaunchJavaRequirementService"/>
    /// (where "1.20.5" maps to 20.0.5, "1.18.2" maps to 18.0.2, "26.1" maps to 26.1.0).
    /// </summary>
    public static Version? TryParseMinecraftSortableVersion(string? minecraftVersion)
    {
        if (string.IsNullOrWhiteSpace(minecraftVersion))
        {
            return null;
        }

        var match = Regex.Match(minecraftVersion.Trim(), @"^(\d+)\.(\d+)(?:\.(\d+))?");
        if (!match.Success)
        {
            return null;
        }

        var first = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var second = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        var third = match.Groups[3].Success
            ? int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture)
            : 0;

        return first == 1
            ? new Version(second, 0, third)
            : new Version(first, second, third);
    }

    private static int InferRecommendedJavaMajorVersion(Version? sortableVersion, MinecraftServerCoreKind coreKind)
    {
        if (sortableVersion is null)
        {
            return 21;
        }

        if (sortableVersion >= new Version(26, 0, 0))
        {
            return 25;
        }

        if (sortableVersion >= new Version(20, 0, 5))
        {
            return 21;
        }

        if (sortableVersion.Major >= 18)
        {
            return 17;
        }

        if (sortableVersion.Major == 17)
        {
            return 17;
        }

        return coreKind == MinecraftServerCoreKind.Fabric && sortableVersion.Major >= 16
            ? 17
            : 8;
    }

    private static DateTime InferReleaseTime(Version? sortableVersion)
    {
        if (sortableVersion is null)
        {
            return new DateTime(2024, 6, 1);
        }

        if (sortableVersion >= new Version(20, 0, 5))
        {
            return new DateTime(2024, 5, 1);
        }

        if (sortableVersion.Major >= 18)
        {
            return new DateTime(2022, 1, 1);
        }

        if (sortableVersion.Major == 17)
        {
            return new DateTime(2021, 6, 1);
        }

        if (sortableVersion.Major >= 12)
        {
            return new DateTime(2018, 1, 1);
        }

        return new DateTime(2015, 1, 1);
    }

    private static string AdaptPlatformArgFilePath(string rawPath, string expectedArgFileName)
    {
        if (rawPath.EndsWith("unix_args.txt", StringComparison.OrdinalIgnoreCase))
        {
            return rawPath[..^"unix_args.txt".Length] + expectedArgFileName;
        }

        if (rawPath.EndsWith("win_args.txt", StringComparison.OrdinalIgnoreCase))
        {
            return rawPath[..^"win_args.txt".Length] + expectedArgFileName;
        }

        return rawPath;
    }

    private static int ScoreServerJarCandidate(string filePath)
    {
        var name = Path.GetFileName(filePath);
        if (name.Contains("fabric-server", StringComparison.OrdinalIgnoreCase)) return 100;
        if (name.StartsWith("paper-", StringComparison.OrdinalIgnoreCase)) return 95;
        if (name.StartsWith("purpur-", StringComparison.OrdinalIgnoreCase)) return 90;
        if (name.StartsWith("spigot-", StringComparison.OrdinalIgnoreCase)) return 85;
        if (name.Contains("server", StringComparison.OrdinalIgnoreCase)) return 80;
        if (name.Contains("forge", StringComparison.OrdinalIgnoreCase) || name.Contains("neoforge", StringComparison.OrdinalIgnoreCase)) return 70;
        return 10;
    }

    private static string EscapeWindowsBatchExecutable(string executablePath)
    {
        var escapedPercent = executablePath.Replace("%", "%%", StringComparison.Ordinal);
        return "\"" + escapedPercent.Trim('"') + "\"";
    }

    private static string EscapeWindowsBatchArgument(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "\"\"";
        }

        var escapedPercent = value.Replace("%", "%%", StringComparison.Ordinal);
        if (escapedPercent.IndexOfAny([' ', '\t', '"', '&', '|', '(', ')', '<', '>', '^']) < 0)
        {
            return escapedPercent;
        }

        var builder = new StringBuilder(escapedPercent.Length + 4);
        builder.Append('"');
        var backslashCount = 0;
        foreach (var ch in escapedPercent)
        {
            if (ch == '\\')
            {
                backslashCount++;
                continue;
            }

            if (ch == '"')
            {
                builder.Append('\\', backslashCount * 2 + 1);
                builder.Append('"');
                backslashCount = 0;
                continue;
            }

            if (backslashCount > 0)
            {
                builder.Append('\\', backslashCount);
                backslashCount = 0;
            }

            builder.Append(ch);
        }

        if (backslashCount > 0)
        {
            builder.Append('\\', backslashCount * 2);
        }

        builder.Append('"');
        return builder.ToString();
    }

    private static string EscapePosixArgument(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "''";
        }

        return "'" + value.Replace("'", "'\"'\"'", StringComparison.Ordinal) + "'";
    }
}
