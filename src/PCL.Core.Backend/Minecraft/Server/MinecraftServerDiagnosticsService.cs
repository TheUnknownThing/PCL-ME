using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace PCL.Core.Minecraft.Server;

public static class MinecraftServerDiagnosticsService
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static MinecraftServerDiagnosticsReport Inspect(
        string serverDirectory,
        IReadOnlyList<string>? recentConsoleLines = null,
        int? lastExitCode = null)
    {
        if (string.IsNullOrWhiteSpace(serverDirectory) || !Directory.Exists(serverDirectory))
        {
            return new MinecraftServerDiagnosticsReport(
                HasCrashOrFault: lastExitCode is not null and not 0,
                LastExitCode: lastExitCode,
                Headline: lastExitCode is not null and not 0 ? $"Exit code {lastExitCode}" : null,
                DetailExcerpt: string.Empty,
                LatestCrashReportPath: null,
                Files: []);
        }

        var fullRoot = Path.GetFullPath(serverDirectory);
        var collectedFiles = CollectDiagnosticFiles(fullRoot);
        var latestCrash = collectedFiles.FirstOrDefault(file =>
            string.Equals(file.Category, "crash-report", StringComparison.Ordinal) ||
            string.Equals(file.Category, "jvm-crash", StringComparison.Ordinal));

        string? crashContent = null;
        if (latestCrash is not null)
        {
            crashContent = TryReadTextShared(latestCrash.FullPath, maxChars: 16384);
        }

        var consoleSnapshot = recentConsoleLines ?? [];
        var headline = ExtractHeadline(crashContent, consoleSnapshot, lastExitCode);
        var hasCrashOrFault = latestCrash is not null
                              || (lastExitCode is not null and not 0)
                              || !string.IsNullOrWhiteSpace(headline);

        var excerpt = BuildDetailExcerpt(latestCrash, crashContent, consoleSnapshot, lastExitCode, collectedFiles);
        return new MinecraftServerDiagnosticsReport(
            HasCrashOrFault: hasCrashOrFault,
            LastExitCode: lastExitCode,
            Headline: headline,
            DetailExcerpt: excerpt,
            LatestCrashReportPath: latestCrash?.FullPath,
            Files: collectedFiles);
    }

    public static string ExportArchive(
        string serverDirectory,
        string outputArchivePath,
        MinecraftServerMetadata metadata,
        IReadOnlyList<string>? recentConsoleLines = null,
        int? lastExitCode = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serverDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputArchivePath);
        ArgumentNullException.ThrowIfNull(metadata);

        var report = Inspect(serverDirectory, recentConsoleLines, lastExitCode);
        var archiveDir = Path.GetDirectoryName(outputArchivePath);
        if (!string.IsNullOrWhiteSpace(archiveDir))
        {
            Directory.CreateDirectory(archiveDir);
        }

        if (File.Exists(outputArchivePath))
        {
            File.Delete(outputArchivePath);
        }

        using var archiveStream = new FileStream(outputArchivePath, FileMode.Create, FileAccess.Write, FileShare.None);
        using var archive = new ZipArchive(archiveStream, ZipArchiveMode.Create);

        WriteTextEntry(archive, "diagnostics-summary.txt", BuildDiagnosticsSummary(metadata, report));

        if (recentConsoleLines is { Count: > 0 })
        {
            WriteTextEntry(archive, "console-session.log", string.Join("\n", recentConsoleLines) + "\n");
        }

        var propertiesPath = Path.Combine(serverDirectory, "server.properties");
        if (File.Exists(propertiesPath))
        {
            var rawProps = TryReadTextShared(propertiesPath, maxChars: 65536);
            WriteTextEntry(
                archive,
                "server.properties",
                MinecraftServerPropertiesService.RedactSensitiveProperties(rawProps));
        }

        foreach (var file in report.Files)
        {
            TryCopyFileToArchiveShared(archive, file.FullPath, file.RelativePath);
        }

        return Path.GetFullPath(outputArchivePath);
    }

    private static IReadOnlyList<MinecraftServerDiagnosticFileEntry> CollectDiagnosticFiles(string fullRoot)
    {
        var entries = new List<MinecraftServerDiagnosticFileEntry>();

        var crashDir = Path.Combine(fullRoot, "crash-reports");
        if (Directory.Exists(crashDir))
        {
            foreach (var path in SafeEnumerateFiles(crashDir, "*.txt")
                         .OrderByDescending(SafeGetLastWriteTimeUtc)
                         .Take(5))
            {
                AddFileEntry(entries, "crash-report", fullRoot, path);
            }
        }

        foreach (var path in SafeEnumerateFiles(fullRoot, "hs_err_pid*.log")
                     .OrderByDescending(SafeGetLastWriteTimeUtc)
                     .Take(3))
        {
            AddFileEntry(entries, "jvm-crash", fullRoot, path);
        }

        var logsDir = Path.Combine(fullRoot, "logs");
        if (Directory.Exists(logsDir))
        {
            var latestLog = Path.Combine(logsDir, "latest.log");
            if (File.Exists(latestLog))
            {
                AddFileEntry(entries, "server-log", fullRoot, latestLog);
            }

            var debugLog = Path.Combine(logsDir, "debug.log");
            if (File.Exists(debugLog))
            {
                AddFileEntry(entries, "debug-log", fullRoot, debugLog);
            }
        }

        return entries;
    }

    private static void AddFileEntry(
        ICollection<MinecraftServerDiagnosticFileEntry> target,
        string category,
        string rootDir,
        string fullPath)
    {
        try
        {
            var info = new FileInfo(fullPath);
            if (!info.Exists)
            {
                return;
            }

            var relative = Path.GetRelativePath(rootDir, info.FullName).Replace('\\', '/');
            target.Add(new MinecraftServerDiagnosticFileEntry(
                category,
                relative,
                info.FullName,
                info.LastWriteTimeUtc,
                info.Length));
        }
        catch
        {
        }
    }

    private static string? ExtractHeadline(
        string? crashContent,
        IReadOnlyList<string> consoleLines,
        int? lastExitCode)
    {
        if (!string.IsNullOrWhiteSpace(crashContent))
        {
            using var reader = new StringReader(crashContent);
            string? descriptionLine = null;
            string? exceptionLine = null;
            while (reader.ReadLine() is { } rawLine)
            {
                var line = rawLine.Trim();
                if (descriptionLine is null && line.StartsWith("Description:", StringComparison.OrdinalIgnoreCase))
                {
                    descriptionLine = line["Description:".Length..].Trim();
                }
                else if (exceptionLine is null && LooksLikeExceptionHeadline(line))
                {
                    exceptionLine = line;
                }

                if (descriptionLine is not null && exceptionLine is not null)
                {
                    break;
                }
            }

            if (!string.IsNullOrWhiteSpace(descriptionLine) && !string.IsNullOrWhiteSpace(exceptionLine))
            {
                return $"{descriptionLine} ({exceptionLine})";
            }

            if (!string.IsNullOrWhiteSpace(descriptionLine))
            {
                return descriptionLine;
            }

            if (!string.IsNullOrWhiteSpace(exceptionLine))
            {
                return exceptionLine;
            }
        }

        for (var i = consoleLines.Count - 1; i >= 0; i--)
        {
            var line = consoleLines[i].Trim();
            if (line.Contains("FAILED TO BIND TO PORT", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Address already in use", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("UnsupportedClassVersionError", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("OutOfMemoryError", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("You need to agree to the EULA", StringComparison.OrdinalIgnoreCase) ||
                LooksLikeExceptionHeadline(line))
            {
                return line;
            }
        }

        return lastExitCode is not null and not 0
            ? $"Server exited with code {lastExitCode.Value}"
            : null;
    }

    private static bool LooksLikeExceptionHeadline(string line)
    {
        if (string.IsNullOrWhiteSpace(line) || line.StartsWith("at ", StringComparison.Ordinal))
        {
            return false;
        }

        return line.Contains("Exception:", StringComparison.Ordinal) ||
               line.Contains("Error:", StringComparison.Ordinal) ||
               line.EndsWith("Exception", StringComparison.Ordinal) ||
               line.EndsWith("Error", StringComparison.Ordinal);
    }

    private static string BuildDetailExcerpt(
        MinecraftServerDiagnosticFileEntry? latestCrash,
        string? crashContent,
        IReadOnlyList<string> consoleLines,
        int? lastExitCode,
        IReadOnlyList<MinecraftServerDiagnosticFileEntry> files)
    {
        var builder = new StringBuilder();
        if (lastExitCode is not null)
        {
            builder.AppendLine($"Exit Code: {lastExitCode.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        if (latestCrash is not null)
        {
            builder.AppendLine($"Latest Crash Report: {latestCrash.RelativePath} ({latestCrash.LastWriteTimeUtc:yyyy-MM-dd HH:mm:ss} UTC)");
        }
        else if (files.Count > 0)
        {
            builder.AppendLine($"Collected Log Files: {string.Join(", ", files.Select(f => f.RelativePath))}");
        }

        if (!string.IsNullOrWhiteSpace(crashContent))
        {
            builder.AppendLine();
            var lines = crashContent
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Take(24);
            foreach (var line in lines)
            {
                builder.AppendLine(line);
            }
        }
        else if (consoleLines.Count > 0)
        {
            builder.AppendLine();
            foreach (var line in consoleLines.TakeLast(20))
            {
                builder.AppendLine(line);
            }
        }

        return builder.ToString().Trim();
    }

    private static string BuildDiagnosticsSummary(
        MinecraftServerMetadata metadata,
        MinecraftServerDiagnosticsReport report)
    {
        return $"""
            PCL-ME Local Server Diagnostics
            Generated UTC: {DateTime.UtcNow:O}
            OS: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})
            Server Name: {metadata.Name}
            Server ID: {metadata.Id}
            Core: {metadata.CoreKind} ({metadata.CoreVersion ?? "default"})
            Minecraft Version: {metadata.MinecraftVersion}
            Launch Target: {metadata.LaunchTarget ?? "(auto)"}
            Memory: {metadata.MinMemoryMb}M - {metadata.MaxMemoryMb}M
            Custom JVM Args: {metadata.CustomJvmArguments}
            Last Exit Code: {(report.LastExitCode?.ToString(CultureInfo.InvariantCulture) ?? "N/A")}
            Headline: {report.Headline ?? "None"}
            Collected Files: {report.Files.Count}
            """;
    }

    private static string? TryReadTextShared(string filePath, int maxChars)
    {
        try
        {
            using var stream = new FileStream(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var buffer = new char[maxChars];
            var read = reader.ReadBlock(buffer, 0, buffer.Length);
            return new string(buffer, 0, read);
        }
        catch
        {
            return null;
        }
    }

    private static void WriteTextEntry(ZipArchive archive, string entryName, string content)
    {
        var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, Utf8NoBom);
        writer.Write(content);
    }

    private static void TryCopyFileToArchiveShared(ZipArchive archive, string sourcePath, string entryName)
    {
        try
        {
            using var source = new FileStream(
                sourcePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
            using var destination = entry.Open();
            source.CopyTo(destination);
        }
        catch
        {
            // Skip files that vanish or cannot be read mid-export.
        }
    }

    private static IEnumerable<string> SafeEnumerateFiles(string directory, string searchPattern)
    {
        try
        {
            return Directory.EnumerateFiles(directory, searchPattern, SearchOption.TopDirectoryOnly).ToArray();
        }
        catch
        {
            return [];
        }
    }

    private static DateTime SafeGetLastWriteTimeUtc(string path)
    {
        try
        {
            return File.GetLastWriteTimeUtc(path);
        }
        catch
        {
            return DateTime.MinValue;
        }
    }
}
