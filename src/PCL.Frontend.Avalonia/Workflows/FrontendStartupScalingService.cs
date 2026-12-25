using System.Globalization;
using PCL.Core.App.Configuration.Storage;

namespace PCL.Frontend.Avalonia.Workflows;

internal sealed record FrontendStartupScalingConfiguration(
    bool HasStoredScaleFactor,
    double ScaleFactor);

internal static partial class FrontendStartupScalingService
{
    public const string UiScaleFactorConfigKey = "UiScaleFactor";
    public const string GlobalScaleFactorEnvironmentVariable = "AVALONIA_GLOBAL_SCALE_FACTOR";
    public const string ScreenScaleFactorsEnvironmentVariable = "AVALONIA_SCREEN_SCALE_FACTORS";
    public const double DefaultUiScaleFactor = 1d;
    public const double MinimumUiScaleFactor = 0.5d;
    public const double MaximumUiScaleFactor = 3d;

    public static readonly double[] CommonUiScaleFactors =
    [
        0.5, 0.75, 1.0, 1.25, 1.5, 1.75, 2.0, 2.5, 3.0
    ];

    public static FrontendStartupScalingConfiguration Resolve(FrontendRuntimePaths runtimePaths)
    {
        ArgumentNullException.ThrowIfNull(runtimePaths);

        if (!File.Exists(runtimePaths.LocalConfigPath))
        {
            return new FrontendStartupScalingConfiguration(false, DefaultUiScaleFactor);
        }

        var localConfig = runtimePaths.OpenLocalConfigProvider();
        if (!localConfig.Exists(UiScaleFactorConfigKey))
        {
            return new FrontendStartupScalingConfiguration(false, DefaultUiScaleFactor);
        }

        return new FrontendStartupScalingConfiguration(
            true,
            ReadStoredUiScaleFactor(localConfig));
    }

    public static void ConfigurePlatformScaling()
    {
        ConfigurePlatformScaling(
            OperatingSystem.IsLinux(),
            Environment.GetEnvironmentVariable,
            Environment.SetEnvironmentVariable,
            ProbeLinuxX11Scale);
    }

    internal static void ConfigurePlatformScaling(
        bool isLinux,
        Func<string, string?> getEnvironmentVariable,
        Action<string, string?> setEnvironmentVariable,
        Func<LinuxX11ScaleProbeResult?> probeLinuxX11Scale)
    {
        // Windows (PerMonitorDpiAware) and macOS (Cocoa backingScaleFactor)
        // scale automatically without environment variables.
        if (!isLinux)
        {
            return;
        }

        // Preserve explicit Avalonia scaling overrides set by the user.
        if (!string.IsNullOrWhiteSpace(getEnvironmentVariable(GlobalScaleFactorEnvironmentVariable))
            || !string.IsNullOrWhiteSpace(getEnvironmentVariable(ScreenScaleFactorsEnvironmentVariable))
            || string.Equals(getEnvironmentVariable(UsePhysicalDpiEnvironmentVariable), "1", StringComparison.Ordinal))
        {
            return;
        }

        // Preserve active Qt scaling configuration (e.g. KDE Plasma X11 per-monitor
        // QT_SCREEN_SCALE_FACTORS or explicit non-unity QT_SCALE_FACTOR) so Avalonia's
        // X11 backend consumes it natively.
        if (!string.Equals(getEnvironmentVariable(IgnoreQtScreenScaleEnvironmentVariable), "1", StringComparison.Ordinal))
        {
            if (!string.IsNullOrWhiteSpace(getEnvironmentVariable(QtScreenScaleFactorsEnvironmentVariable)))
            {
                return;
            }

            if (TryParsePositiveScale(getEnvironmentVariable(QtScaleFactorEnvironmentVariable), out var qtScale)
                && IsNonUnityScale(qtScale))
            {
                return;
            }
        }

        var x11Probe = probeLinuxX11Scale();
        if (x11Probe is { XrdbScaleFactor: { } xrdbScale } && IsNonUnityScale(xrdbScale))
        {
            // Avalonia's XrdbScalingProvider reads Xft.dpi natively and tracks live updates.
            return;
        }

        var fallbackScale = x11Probe is { XSettingsScaleFactor: { } xSettingsScale } && IsNonUnityScale(xSettingsScale)
            ? xSettingsScale
            : ResolveGdkEnvironmentScale(getEnvironmentVariable);

        if (fallbackScale is { } detectedScale && IsNonUnityScale(detectedScale))
        {
            // Pin per-screen base scaling to 1 so Avalonia's PostMultiplyScalingProvider
            // applies the detected scale uniformly without multiplying Xft.dpi twice.
            setEnvironmentVariable(ScreenScaleFactorsEnvironmentVariable, "1");
            setEnvironmentVariable(
                GlobalScaleFactorEnvironmentVariable,
                FormatPlatformEnvironmentScaleFactor(detectedScale));
        }
    }

    public static double NormalizeUiScaleFactor(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return DefaultUiScaleFactor;
        }

        return Math.Round(
            Math.Clamp(value, MinimumUiScaleFactor, MaximumUiScaleFactor),
            2,
            MidpointRounding.AwayFromZero);
    }

    public static string FormatUiScaleFactorLabel(double value)
    {
        return $"{Math.Round(NormalizeUiScaleFactor(value) * 100d)}%";
    }

    public static int ResolveClosestScaleFactorIndex(double value)
    {
        var normalized = NormalizeUiScaleFactor(value);
        var closestIndex = 0;
        var closestDifference = double.MaxValue;

        for (var i = 0; i < CommonUiScaleFactors.Length; i++)
        {
            var difference = Math.Abs(CommonUiScaleFactors[i] - normalized);
            if (difference < closestDifference)
            {
                closestDifference = difference;
                closestIndex = i;
            }
        }

        return closestIndex;
    }

    public static double ReadStoredUiScaleFactor(IKeyValueFileProvider localConfig)
    {
        ArgumentNullException.ThrowIfNull(localConfig);

        if (!localConfig.Exists(UiScaleFactorConfigKey))
        {
            return DefaultUiScaleFactor;
        }

        try
        {
            return NormalizeUiScaleFactor(localConfig.Get<double>(UiScaleFactorConfigKey));
        }
        catch
        {
            // Older hand-edited files may store the value as text.
        }

        try
        {
            var rawValue = localConfig.Get<string>(UiScaleFactorConfigKey);
            if (double.TryParse(
                    rawValue,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out var parsed))
            {
                return NormalizeUiScaleFactor(parsed);
            }
        }
        catch
        {
            // Fall through to the default below.
        }

        return DefaultUiScaleFactor;
    }
}
