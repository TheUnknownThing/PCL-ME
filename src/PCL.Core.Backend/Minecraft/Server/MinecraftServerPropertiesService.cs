using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace PCL.Core.Minecraft.Server;

public static class MinecraftServerPropertiesService
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static bool ReadEulaAccepted(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return false;
        }

        using var reader = new StringReader(content);
        while (reader.ReadLine() is { } rawLine)
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] is '#' or '!')
            {
                continue;
            }

            if (!TrySplitPropertyLine(line, out var key, out var value))
            {
                continue;
            }

            if (string.Equals(key, "eula", StringComparison.OrdinalIgnoreCase))
            {
                return string.Equals(value.Trim(), "true", StringComparison.OrdinalIgnoreCase);
            }
        }

        return false;
    }

    public static bool ReadEulaAcceptedFromFile(string eulaFilePath)
    {
        if (string.IsNullOrWhiteSpace(eulaFilePath) || !File.Exists(eulaFilePath))
        {
            return false;
        }

        try
        {
            return ReadEulaAccepted(File.ReadAllText(eulaFilePath, Encoding.UTF8));
        }
        catch
        {
            return false;
        }
    }

    public static string BuildEulaContent(bool accepted)
    {
        return string.Join(
            "\n",
            "#By changing the setting below to TRUE you are indicating your agreement to our EULA (https://aka.ms/MinecraftEULA).",
            $"eula={(accepted ? "true" : "false")}",
            string.Empty);
    }

    public static void WriteEulaFile(string eulaFilePath, bool accepted)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eulaFilePath);
        var directory = Path.GetDirectoryName(eulaFilePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(eulaFilePath, BuildEulaContent(accepted), Utf8NoBom);
    }

    public static MinecraftServerPropertiesSnapshot ParseProperties(string? content)
    {
        var defaults = new MinecraftServerPropertiesSnapshot();
        if (string.IsNullOrWhiteSpace(content))
        {
            return defaults;
        }

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var reader = new StringReader(content);
        while (reader.ReadLine() is { } rawLine)
        {
            var trimmedStart = rawLine.TrimStart();
            if (trimmedStart.Length == 0 || trimmedStart[0] is '#' or '!')
            {
                continue;
            }

            if (!TrySplitPropertyLine(trimmedStart, out var key, out var rawValue))
            {
                continue;
            }

            values[UnescapePropertyToken(key)] = UnescapePropertyToken(rawValue);
        }

        var port = values.TryGetValue("server-port", out var rawPort)
                   && int.TryParse(rawPort.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedPort)
                   && parsedPort is >= 1 and <= 65535
            ? parsedPort
            : defaults.ServerPort;

        var onlineMode = values.TryGetValue("online-mode", out var rawOnline)
            ? !string.Equals(rawOnline.Trim(), "false", StringComparison.OrdinalIgnoreCase)
            : defaults.OnlineMode;

        var maxPlayers = values.TryGetValue("max-players", out var rawMaxPlayers)
                         && int.TryParse(rawMaxPlayers.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedMaxPlayers)
                         && parsedMaxPlayers >= 1
            ? parsedMaxPlayers
            : defaults.MaxPlayers;

        var gameMode = values.TryGetValue("gamemode", out var rawGameMode) && !string.IsNullOrWhiteSpace(rawGameMode)
            ? NormalizeGameMode(rawGameMode)
            : defaults.GameMode;

        var difficulty = values.TryGetValue("difficulty", out var rawDifficulty) && !string.IsNullOrWhiteSpace(rawDifficulty)
            ? NormalizeDifficulty(rawDifficulty)
            : defaults.Difficulty;

        var motd = values.TryGetValue("motd", out var rawMotd)
            ? rawMotd
            : defaults.Motd;

        var levelName = values.TryGetValue("level-name", out var rawLevelName)
            ? NormalizeLevelName(rawLevelName)
            : defaults.LevelName;

        return new MinecraftServerPropertiesSnapshot(
            ServerPort: port,
            OnlineMode: onlineMode,
            MaxPlayers: maxPlayers,
            GameMode: gameMode,
            Difficulty: difficulty,
            Motd: motd,
            LevelName: levelName);
    }

    public static MinecraftServerPropertiesSnapshot ReadPropertiesFile(string propertiesFilePath)
    {
        if (string.IsNullOrWhiteSpace(propertiesFilePath) || !File.Exists(propertiesFilePath))
        {
            return new MinecraftServerPropertiesSnapshot();
        }

        try
        {
            return ParseProperties(File.ReadAllText(propertiesFilePath, Encoding.UTF8));
        }
        catch
        {
            return new MinecraftServerPropertiesSnapshot();
        }
    }

    public static string MergePropertiesContent(string? existingContent, MinecraftServerPropertiesSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var safePort = Math.Clamp(snapshot.ServerPort, 1, 65535);
        var safeMaxPlayers = Math.Clamp(snapshot.MaxPlayers, 1, 100000);
        var updates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["server-port"] = safePort.ToString(CultureInfo.InvariantCulture),
            ["online-mode"] = snapshot.OnlineMode ? "true" : "false",
            ["max-players"] = safeMaxPlayers.ToString(CultureInfo.InvariantCulture),
            ["gamemode"] = NormalizeGameMode(snapshot.GameMode),
            ["difficulty"] = NormalizeDifficulty(snapshot.Difficulty),
            ["level-name"] = EscapePropertyValue(NormalizeLevelName(snapshot.LevelName)),
            ["motd"] = EscapePropertyValue(snapshot.Motd ?? string.Empty)
        };

        var orderedKeys = new[]
        {
            "server-port",
            "online-mode",
            "max-players",
            "gamemode",
            "difficulty",
            "level-name",
            "motd"
        };

        var outputLines = new List<string>();
        var writtenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(existingContent))
        {
            using var reader = new StringReader(existingContent);
            while (reader.ReadLine() is { } line)
            {
                var trimmedStart = line.TrimStart();
                if (trimmedStart.Length == 0 || trimmedStart[0] is '#' or '!')
                {
                    outputLines.Add(line);
                    continue;
                }

                if (TrySplitPropertyLine(trimmedStart, out var rawKey, out _))
                {
                    var key = UnescapePropertyToken(rawKey);
                    if (updates.TryGetValue(key, out var updatedValue))
                    {
                        if (writtenKeys.Add(key))
                        {
                            outputLines.Add($"{key}={updatedValue}");
                        }

                        continue;
                    }
                }

                outputLines.Add(line);
            }
        }
        else
        {
            outputLines.Add("#Minecraft server properties");
        }

        foreach (var key in orderedKeys)
        {
            if (writtenKeys.Add(key))
            {
                outputLines.Add($"{key}={updates[key]}");
            }
        }

        return string.Join("\n", outputLines) + "\n";
    }

    public static void WritePropertiesFile(string propertiesFilePath, MinecraftServerPropertiesSnapshot snapshot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(propertiesFilePath);
        ArgumentNullException.ThrowIfNull(snapshot);

        var directory = Path.GetDirectoryName(propertiesFilePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var existingContent = File.Exists(propertiesFilePath)
            ? File.ReadAllText(propertiesFilePath, Encoding.UTF8)
            : null;
        var merged = MergePropertiesContent(existingContent, snapshot);
        File.WriteAllText(propertiesFilePath, merged, Utf8NoBom);
    }

    public static string NormalizeGameMode(string? rawValue)
    {
        return (rawValue ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "1" or "creative" => "creative",
            "2" or "adventure" => "adventure",
            "3" or "spectator" => "spectator",
            _ => "survival"
        };
    }

    public static string NormalizeDifficulty(string? rawValue)
    {
        return (rawValue ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "0" or "peaceful" => "peaceful",
            "1" or "easy" => "easy",
            "3" or "hard" => "hard",
            _ => "normal"
        };
    }

    public static string NormalizeLevelName(string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return "world";
        }

        var normalized = rawValue.Trim().Replace('\\', '/').Trim('/');
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return "world";
        }

        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (segments.Length == 0 || Array.Exists(segments, static seg => seg is "." or ".."))
        {
            return "world";
        }

        var invalidFileChars = Path.GetInvalidFileNameChars();
        var cleanedSegments = new string[segments.Length];
        for (var i = 0; i < segments.Length; i++)
        {
            var chars = segments[i].ToCharArray();
            for (var j = 0; j < chars.Length; j++)
            {
                if (Array.IndexOf(invalidFileChars, chars[j]) >= 0)
                {
                    chars[j] = '_';
                }
            }

            cleanedSegments[i] = new string(chars).Trim();
        }

        var joined = string.Join("/", cleanedSegments).Trim('/');
        return string.IsNullOrWhiteSpace(joined) ? "world" : joined;
    }

    public static string ResolveWorldDirectoryPath(string serverDirectory, string? levelName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serverDirectory);
        var fullServerRoot = Path.GetFullPath(serverDirectory);
        var safeLevelName = NormalizeLevelName(levelName);
        var relativeOsPath = safeLevelName.Replace('/', Path.DirectorySeparatorChar);
        var candidate = Path.GetFullPath(Path.Combine(fullServerRoot, relativeOsPath));

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var rootPrefix = fullServerRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                         + Path.DirectorySeparatorChar;
        return candidate.StartsWith(rootPrefix, comparison)
            ? candidate
            : Path.Combine(fullServerRoot, "world");
    }

    public static string RedactSensitiveProperties(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return string.Empty;
        }

        var lines = new List<string>();
        using var reader = new StringReader(content);
        while (reader.ReadLine() is { } line)
        {
            var trimmed = line.TrimStart();
            if (trimmed.Length > 0 && trimmed[0] is not ('#' or '!') && TrySplitPropertyLine(trimmed, out var rawKey, out _))
            {
                var key = UnescapePropertyToken(rawKey);
                if (key.Contains("password", StringComparison.OrdinalIgnoreCase) ||
                    key.Contains("secret", StringComparison.OrdinalIgnoreCase) ||
                    key.Contains("token", StringComparison.OrdinalIgnoreCase))
                {
                    lines.Add($"{key}=<redacted>");
                    continue;
                }
            }

            lines.Add(line);
        }

        return string.Join("\n", lines) + "\n";
    }

    private static bool TrySplitPropertyLine(string line, out string key, out string value)
    {
        var escaped = false;
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (escaped)
            {
                escaped = false;
                continue;
            }

            if (ch == '\\')
            {
                escaped = true;
                continue;
            }

            if (ch is '=' or ':')
            {
                key = line[..i].Trim();
                value = line[(i + 1)..].TrimStart();
                return key.Length > 0;
            }
        }

        key = string.Empty;
        value = string.Empty;
        return false;
    }

    private static string EscapePropertyValue(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '\\':
                    builder.Append(@"\\");
                    break;
                case '\n':
                    builder.Append(@"\n");
                    break;
                case '\r':
                    builder.Append(@"\r");
                    break;
                case '\t':
                    builder.Append(@"\t");
                    break;
                default:
                    builder.Append(ch);
                    break;
            }
        }

        return builder.ToString();
    }

    private static string UnescapePropertyToken(string token)
    {
        if (!token.Contains('\\', StringComparison.Ordinal))
        {
            return token;
        }

        var builder = new StringBuilder(token.Length);
        for (var i = 0; i < token.Length; i++)
        {
            var ch = token[i];
            if (ch != '\\' || i + 1 >= token.Length)
            {
                builder.Append(ch);
                continue;
            }

            var next = token[++i];
            switch (next)
            {
                case 'n':
                    builder.Append('\n');
                    break;
                case 'r':
                    builder.Append('\r');
                    break;
                case 't':
                    builder.Append('\t');
                    break;
                case 'u' when i + 4 < token.Length
                              && ushort.TryParse(token.AsSpan(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var codeUnit):
                    builder.Append((char)codeUnit);
                    i += 4;
                    break;
                default:
                    builder.Append(next);
                    break;
            }
        }

        return builder.ToString();
    }
}
