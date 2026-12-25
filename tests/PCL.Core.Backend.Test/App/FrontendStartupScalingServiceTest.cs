using System.Buffers.Binary;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Frontend.Avalonia.Workflows;

namespace PCL.Core.Backend.Test.App;

[TestClass]
public sealed class FrontendStartupScalingServiceTest
{
    [TestMethod]
    public void Resolve_UsesDefaultWhenScaleFactorIsNotStored()
    {
        using var environment = new FrontendStartupScalingEnvironment();

        var result = FrontendStartupScalingService.Resolve(environment.CreateRuntimePaths());

        Assert.IsFalse(result.HasStoredScaleFactor);
        Assert.AreEqual(FrontendStartupScalingService.DefaultUiScaleFactor, result.ScaleFactor);
    }

    [TestMethod]
    public void Resolve_ReadsAndNormalizesStoredScaleFactor()
    {
        using var environment = new FrontendStartupScalingEnvironment();
        File.WriteAllText(
            environment.LocalConfigPath,
            """
            UiScaleFactor: 1.777
            """);

        var result = FrontendStartupScalingService.Resolve(environment.CreateRuntimePaths());

        Assert.IsTrue(result.HasStoredScaleFactor);
        Assert.AreEqual(1.78d, result.ScaleFactor);
    }

    [TestMethod]
    public void Resolve_ReadsStringStoredScaleFactor()
    {
        using var environment = new FrontendStartupScalingEnvironment();
        File.WriteAllText(
            environment.LocalConfigPath,
            """
            UiScaleFactor: "1.8"
            """);

        var result = FrontendStartupScalingService.Resolve(environment.CreateRuntimePaths());

        Assert.IsTrue(result.HasStoredScaleFactor);
        Assert.AreEqual(1.8d, result.ScaleFactor);
    }

    [TestMethod]
    public void ConfigurePlatformScaling_DoesNothingOnNonLinux()
    {
        var env = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [FrontendStartupScalingService.GdkScaleEnvironmentVariable] = "2"
        };
        var probed = false;

        FrontendStartupScalingService.ConfigurePlatformScaling(
            isLinux: false,
            key => env.GetValueOrDefault(key),
            (key, value) => env[key] = value,
            () =>
            {
                probed = true;
                return new LinuxX11ScaleProbeResult(null, 2d);
            });

        Assert.IsFalse(probed);
        Assert.IsNull(env.GetValueOrDefault(FrontendStartupScalingService.GlobalScaleFactorEnvironmentVariable));
        Assert.IsNull(env.GetValueOrDefault(FrontendStartupScalingService.ScreenScaleFactorsEnvironmentVariable));
    }

    [TestMethod]
    public void ConfigurePlatformScaling_PreservesExplicitAvaloniaOverrides()
    {
        var env = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [FrontendStartupScalingService.ScreenScaleFactorsEnvironmentVariable] = "eDP-1=1.75;HDMI-1=2"
        };
        var probed = false;

        FrontendStartupScalingService.ConfigurePlatformScaling(
            isLinux: true,
            key => env.GetValueOrDefault(key),
            (key, value) => env[key] = value,
            () =>
            {
                probed = true;
                return new LinuxX11ScaleProbeResult(null, 2d);
            });

        Assert.IsFalse(probed);
        Assert.AreEqual(
            "eDP-1=1.75;HDMI-1=2",
            env.GetValueOrDefault(FrontendStartupScalingService.ScreenScaleFactorsEnvironmentVariable));
        Assert.IsNull(env.GetValueOrDefault(FrontendStartupScalingService.GlobalScaleFactorEnvironmentVariable));
    }

    [TestMethod]
    public void ConfigurePlatformScaling_PreservesQtPerMonitorScaling()
    {
        var env = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [FrontendStartupScalingService.QtScreenScaleFactorsEnvironmentVariable] = "eDP-1=1.5;HDMI-1=1;"
        };
        var probed = false;

        FrontendStartupScalingService.ConfigurePlatformScaling(
            isLinux: true,
            key => env.GetValueOrDefault(key),
            (key, value) => env[key] = value,
            () =>
            {
                probed = true;
                return new LinuxX11ScaleProbeResult(null, 2d);
            });

        Assert.IsFalse(probed);
        Assert.IsNull(env.GetValueOrDefault(FrontendStartupScalingService.GlobalScaleFactorEnvironmentVariable));
        Assert.IsNull(env.GetValueOrDefault(FrontendStartupScalingService.ScreenScaleFactorsEnvironmentVariable));
    }

    [TestMethod]
    public void ConfigurePlatformScaling_IgnoresQtWhenIgnoreQtFlagIsSet()
    {
        var env = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [FrontendStartupScalingService.QtScreenScaleFactorsEnvironmentVariable] = "eDP-1=1.5;",
            [FrontendStartupScalingService.IgnoreQtScreenScaleEnvironmentVariable] = "1"
        };

        FrontendStartupScalingService.ConfigurePlatformScaling(
            isLinux: true,
            key => env.GetValueOrDefault(key),
            (key, value) => env[key] = value,
            () => new LinuxX11ScaleProbeResult(null, 2d));

        Assert.AreEqual("1", env.GetValueOrDefault(FrontendStartupScalingService.ScreenScaleFactorsEnvironmentVariable));
        Assert.AreEqual("2", env.GetValueOrDefault(FrontendStartupScalingService.GlobalScaleFactorEnvironmentVariable));
    }

    [TestMethod]
    public void ConfigurePlatformScaling_LetsAvaloniaHandleNonUnityXrdbDpiNatively()
    {
        var env = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [FrontendStartupScalingService.GdkScaleEnvironmentVariable] = "2"
        };

        FrontendStartupScalingService.ConfigurePlatformScaling(
            isLinux: true,
            key => env.GetValueOrDefault(key),
            (key, value) => env[key] = value,
            () => new LinuxX11ScaleProbeResult(XrdbScaleFactor: 1.5d, XSettingsScaleFactor: 1.5d));

        Assert.IsNull(env.GetValueOrDefault(FrontendStartupScalingService.GlobalScaleFactorEnvironmentVariable));
        Assert.IsNull(env.GetValueOrDefault(FrontendStartupScalingService.ScreenScaleFactorsEnvironmentVariable));
    }

    [TestMethod]
    public void ConfigurePlatformScaling_AppliesXSettingsFallbackWhenXrdbIsUnityOrMissing()
    {
        var env = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [FrontendStartupScalingService.QtScaleFactorEnvironmentVariable] = "1"
        };

        FrontendStartupScalingService.ConfigurePlatformScaling(
            isLinux: true,
            key => env.GetValueOrDefault(key),
            (key, value) => env[key] = value,
            () => new LinuxX11ScaleProbeResult(XrdbScaleFactor: 1d, XSettingsScaleFactor: 2d));

        Assert.AreEqual("1", env.GetValueOrDefault(FrontendStartupScalingService.ScreenScaleFactorsEnvironmentVariable));
        Assert.AreEqual("2", env.GetValueOrDefault(FrontendStartupScalingService.GlobalScaleFactorEnvironmentVariable));
    }

    [TestMethod]
    public void ConfigurePlatformScaling_AppliesGdkScaleAndDpiScaleFallback()
    {
        var env = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [FrontendStartupScalingService.GdkScaleEnvironmentVariable] = "2",
            [FrontendStartupScalingService.GdkDpiScaleEnvironmentVariable] = "0.75"
        };

        FrontendStartupScalingService.ConfigurePlatformScaling(
            isLinux: true,
            key => env.GetValueOrDefault(key),
            (key, value) => env[key] = value,
            () => new LinuxX11ScaleProbeResult(XrdbScaleFactor: null, XSettingsScaleFactor: 1d));

        Assert.AreEqual("1", env.GetValueOrDefault(FrontendStartupScalingService.ScreenScaleFactorsEnvironmentVariable));
        Assert.AreEqual("1.5", env.GetValueOrDefault(FrontendStartupScalingService.GlobalScaleFactorEnvironmentVariable));
    }

    [TestMethod]
    public void ConfigurePlatformScaling_LeavesEnvUnsetWhenEverythingReportsUnity()
    {
        var env = new Dictionary<string, string?>(StringComparer.Ordinal);

        FrontendStartupScalingService.ConfigurePlatformScaling(
            isLinux: true,
            key => env.GetValueOrDefault(key),
            (key, value) => env[key] = value,
            () => new LinuxX11ScaleProbeResult(XrdbScaleFactor: 1d, XSettingsScaleFactor: 1d));

        Assert.IsNull(env.GetValueOrDefault(FrontendStartupScalingService.GlobalScaleFactorEnvironmentVariable));
        Assert.IsNull(env.GetValueOrDefault(FrontendStartupScalingService.ScreenScaleFactorsEnvironmentVariable));
    }

    [TestMethod]
    public void ParseXrdbXftDpiScale_ReadsLastValidXftDpiEntry()
    {
        const string resourceManager = """
            ! comment line
            *customization: -color
            Xft.dpi: 96
            Xft.hinting: 1
            Xft.dpi:	144
            """;

        var scale = FrontendStartupScalingService.ParseXrdbXftDpiScale(resourceManager);

        Assert.IsNotNull(scale);
        Assert.AreEqual(1.5d, scale.Value, 0.0001d);
    }

    [TestMethod]
    public void ParseXSettingsScale_PrefersNonUnityXftDpiForFractionalScaling()
    {
        var payload = BuildXSettingsPayload(
            littleEndian: true,
            ("Net/ThemeName", "Adwaita"),
            ("Gdk/WindowScalingFactor", 2),
            ("Gdk/UnscaledDPI", 73728),
            ("Xft/DPI", 147456)); // 144 * 1024 -> 1.5x

        var scale = FrontendStartupScalingService.ParseXSettingsScale(payload);

        Assert.IsNotNull(scale);
        Assert.AreEqual(1.5d, scale.Value, 0.0001d);
    }

    [TestMethod]
    public void ParseXSettingsScale_UsesGdkWindowScalingFactorWhenXftDpiIsUnity()
    {
        var payload = BuildXSettingsPayload(
            littleEndian: false,
            ("Xft/DPI", 98304), // 96 * 1024 -> 1.0x
            ("Gdk/WindowScalingFactor", 2));

        var scale = FrontendStartupScalingService.ParseXSettingsScale(payload);

        Assert.IsNotNull(scale);
        Assert.AreEqual(2d, scale.Value, 0.0001d);
    }

    [TestMethod]
    public void ParseXSettingsScale_ReturnsNullForMalformedPayload()
    {
        Assert.IsNull(FrontendStartupScalingService.ParseXSettingsScale([]));
        Assert.IsNull(FrontendStartupScalingService.ParseXSettingsScale([0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11]));
    }

    [TestMethod]
    public void FormatUiScaleFactorLabel_FormatsAsPercentage()
    {
        Assert.AreEqual("180%", FrontendStartupScalingService.FormatUiScaleFactorLabel(1.8d));
    }

    private static byte[] BuildXSettingsPayload(bool littleEndian, params (string Name, object Value)[] entries)
    {
        using var stream = new MemoryStream();
        stream.WriteByte(littleEndian ? (byte)'l' : (byte)'B');
        stream.Write([0, 0, 0]);
        WriteUInt32(stream, 1u, littleEndian);
        WriteUInt32(stream, (uint)entries.Length, littleEndian);

        foreach (var (name, value) in entries)
        {
            var nameBytes = Encoding.ASCII.GetBytes(name);
            var namePad = (4 - (nameBytes.Length % 4)) % 4;

            stream.WriteByte(value is int ? (byte)0 : (byte)1);
            stream.WriteByte(0);
            WriteUInt16(stream, (ushort)nameBytes.Length, littleEndian);
            stream.Write(nameBytes);
            for (var i = 0; i < namePad; i++)
            {
                stream.WriteByte(0);
            }

            WriteUInt32(stream, 1u, littleEndian); // last-change-serial

            if (value is int intValue)
            {
                WriteInt32(stream, intValue, littleEndian);
            }
            else if (value is string strValue)
            {
                var strBytes = Encoding.UTF8.GetBytes(strValue);
                var strPad = (4 - (strBytes.Length % 4)) % 4;
                WriteUInt32(stream, (uint)strBytes.Length, littleEndian);
                stream.Write(strBytes);
                for (var i = 0; i < strPad; i++)
                {
                    stream.WriteByte(0);
                }
            }
        }

        return stream.ToArray();
    }

    private static void WriteUInt16(Stream stream, ushort value, bool littleEndian)
    {
        Span<byte> buffer = stackalloc byte[2];
        if (littleEndian)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(buffer, value);
        }
        else
        {
            BinaryPrimitives.WriteUInt16BigEndian(buffer, value);
        }

        stream.Write(buffer);
    }

    private static void WriteInt32(Stream stream, int value, bool littleEndian)
    {
        Span<byte> buffer = stackalloc byte[4];
        if (littleEndian)
        {
            BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
        }
        else
        {
            BinaryPrimitives.WriteInt32BigEndian(buffer, value);
        }

        stream.Write(buffer);
    }

    private static void WriteUInt32(Stream stream, uint value, bool littleEndian)
    {
        Span<byte> buffer = stackalloc byte[4];
        if (littleEndian)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(buffer, value);
        }
        else
        {
            BinaryPrimitives.WriteUInt32BigEndian(buffer, value);
        }

        stream.Write(buffer);
    }

    private sealed class FrontendStartupScalingEnvironment : IDisposable
    {
        public FrontendStartupScalingEnvironment()
        {
            RootDirectory = Path.Combine(Path.GetTempPath(), "pcl-startup-scaling-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(RootDirectory);
            SharedDirectory = Path.Combine(RootDirectory, "shared");
            Directory.CreateDirectory(SharedDirectory);
            LocalConfigPath = Path.Combine(RootDirectory, "config.v1.yml");
            SharedConfigPath = Path.Combine(SharedDirectory, "config.v1.json");
        }

        public string RootDirectory { get; }

        public string SharedDirectory { get; }

        public string LocalConfigPath { get; }

        public string SharedConfigPath { get; }

        public FrontendRuntimePaths CreateRuntimePaths()
        {
            return new FrontendRuntimePaths(
                ExecutableDirectory: RootDirectory,
                TempDirectory: Path.Combine(RootDirectory, "temp"),
                DataDirectory: Path.Combine(RootDirectory, "data"),
                SharedConfigDirectory: SharedDirectory,
                SharedConfigPath: SharedConfigPath,
                LocalConfigPath: LocalConfigPath,
                LauncherAppDataDirectory: Path.Combine(RootDirectory, "launcher"),
                MigrationWarnings: []);
        }

        public void Dispose()
        {
            Directory.Delete(RootDirectory, recursive: true);
        }
    }
}
