using Avalonia;
using PCL.Frontend.Avalonia.Cli;
using PCL.Frontend.Avalonia.Models;
using PCL.Frontend.Avalonia.Workflows;

namespace PCL.Frontend.Avalonia.Desktop;

internal static class AvaloniaDesktopHost
{
    public static void Run(AvaloniaCommandOptions options)
    {
        var platformAdapter = new FrontendPlatformAdapter();
        var runtimePaths = FrontendRuntimePaths.Resolve(platformAdapter);
        var desktopSettings = ReadInitialDesktopSettings(runtimePaths);
        using var singleInstance = new DesktopSingleInstanceGuard(runtimePaths);
        if (desktopSettings.EffectiveSingleInstance && !singleInstance.TryAcquireOrActivateExisting())
        {
            return;
        }

        BuildAvaloniaApp(options, runtimePaths, platformAdapter, singleInstance)
            .StartWithClassicDesktopLifetime([]);
    }

    internal static AppBuilder BuildAvaloniaApp(AvaloniaCommandOptions options)
    {
        var platformAdapter = new FrontendPlatformAdapter();
        var runtimePaths = FrontendRuntimePaths.Resolve(platformAdapter);
        return BuildAvaloniaApp(options, runtimePaths, platformAdapter, singleInstance: null);
    }

    private static AppBuilder BuildAvaloniaApp(
        AvaloniaCommandOptions options,
        FrontendRuntimePaths runtimePaths,
        FrontendPlatformAdapter platformAdapter,
        DesktopSingleInstanceGuard? singleInstance)
    {
        FrontendStartupScalingService.DisablePlatformScaling();
        var renderingConfiguration = FrontendStartupRenderingService.Resolve(
            runtimePaths,
            platformAdapter.GetDesktopPlatformKind());
        var builder = AppBuilder.Configure(() => new App(options, runtimePaths, platformAdapter, singleInstance))
            .UsePlatformDetect()
            .LogToTrace();

        return FrontendStartupRenderingService.Apply(builder, renderingConfiguration);
    }

    private static FrontendDesktopSettings ReadInitialDesktopSettings(FrontendRuntimePaths runtimePaths)
    {
        if (!File.Exists(runtimePaths.LocalConfigPath))
        {
            return new FrontendDesktopSettings();
        }

        try
        {
            return FrontendDesktopSettingsService.Read(runtimePaths.OpenLocalConfigProvider());
        }
        catch
        {
            return new FrontendDesktopSettings();
        }
    }
}
