using System.IO.Compression;
using System.Text;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Minecraft.Server;
using PCL.Frontend.Avalonia.Desktop.Controls;
using PCL.Frontend.Avalonia.Workflows;
using PCL.UI.Controls;
using static PCL.Frontend.Avalonia.E2E.DesktopFixture;

namespace PCL.Frontend.Avalonia.E2E;

[TestClass]
[DoNotParallelize]
public sealed class ToolsServerE2E
{
    [TestMethod]
    public Task ServerInstance_DownloadImport_LaunchPageConsole_SharedModsAndFilteredMenus_WorksEndToEnd() => Run(async () =>
    {
        await using var app = new DesktopFixture();
        await app.Start();
        await Settle();

        // 1. Navigate to Download -> Install Server (Download/DownloadServer)
        await app.Session.NavigateAsync("Download/DownloadServer");
        await Settle();

        await Wait(
            () => app.Window.Find<PclCard>("CreateServerCard") is { IsEffectivelyVisible: true }
                  && app.Window.Find<PclCard>("ImportServerCard") is { IsEffectivelyVisible: true },
            "Download/DownloadServer cards did not appear.");

        // 2. Import a local Fabric server JAR through the UI file picker -> creates a Server Instance in versions/ and navigates to Launch!
        var sourceJarDir = Path.Combine(app.Root, "incoming-jars");
        Directory.CreateDirectory(sourceJarDir);
        var sourceJarPath = Path.Combine(sourceJarDir, "fabric-server-mc.1.21.4.jar");
        CreateFakeServerJar(sourceJarPath, "1.21.4");
        var fakeJavaPath = CreateFakeJavaScript(app.Root, app.Actions.PlatformAdapter);

        var importJarButton = app.Window.Find<PclButton>("ImportServerJarButton")!;
        var clickImportTask = Click(app.Window, importJarButton);
        await Wait(() => app.Picker.Dialog is not null, "File picker dialog did not open.");
        var pickerDialog = app.Picker.Dialog!;
        pickerDialog.Find<TextBox>("PickerPath")!.Text = sourceJarPath;
        await Click(pickerDialog, pickerDialog.Find<Button>("PickerOpen")!);
        await clickImportTask;

        // Verify we landed directly on the Launch page with the Server Instance active & console workspace shown!
        await Wait(
            () => app.Launcher.IsLaunchRoute
                  && app.Launcher.IsSelectedInstanceServer
                  && app.Window.Find<PclCard>("ActiveServerCard") is { IsEffectivelyVisible: true }
                  && app.Window.Find<StackPanel>("ServerLaunchSidebarSummary") is { IsEffectivelyVisible: true },
            "Launch page did not switch to Server Instance mode after importing server JAR.");

        var importedProfile = app.Launcher.SelectedToolsServerProfile;
        Assert.IsNotNull(importedProfile);
        FrontendServerStorageService.SaveServerInstance(
            importedProfile.ResolvedInstanceDirectory,
            importedProfile.Metadata with { JavaExecutablePath = fakeJavaPath },
            importedProfile.Properties);
        app.Launcher.SyncSelectedServerInstanceFromComposition();

        // Place a sample Fabric mod into <serverDir>/mods/ so we can verify shared Mod management
        var serverModsDir = Path.Combine(importedProfile.Metadata.DirectoryPath, "mods");
        Directory.CreateDirectory(serverModsDir);
        CreateFakeFabricModJar(Path.Combine(serverModsDir, "lithium-server.jar"), "lithium", "Lithium Server Optimization");

        // 3. Open Select Instance from Launch -> verify the server appears under the "Servers" group
        app.Launcher.VersionSelectCommand.Execute(null);
        await Wait(
            () => app.Launcher.InstanceSelectionGroups.Any(g => g.Title == "Servers"),
            "Server instance did not appear under the 'Servers' group in Instance Selection.");

        // 4. Open Instance Settings -> verify client-only menus (Screenshots, Shaders, Resource Packs, etc.) are hidden while Overview, Settings, Worlds, Mods are shown!
        app.Launcher.VersionSetupCommand.Execute(null);
        await Wait(
            () => app.Launcher.SidebarSections.SelectMany(s => s.Items).Any(i => i.Title == "Mods"),
            "InstanceSetup sidebar did not render for Fabric server instance.");

        var visibleSidebarTitles = app.Launcher.SidebarSections
            .SelectMany(s => s.Items)
            .Select(i => i.Title)
            .ToArray();
        CollectionAssert.Contains(visibleSidebarTitles, "Overview");
        CollectionAssert.Contains(visibleSidebarTitles, "Settings");
        CollectionAssert.Contains(visibleSidebarTitles, "Worlds");
        CollectionAssert.Contains(visibleSidebarTitles, "Mods");
        CollectionAssert.DoesNotContain(visibleSidebarTitles, "Screenshots");
        CollectionAssert.DoesNotContain(visibleSidebarTitles, "Resource Packs");
        CollectionAssert.DoesNotContain(visibleSidebarTitles, "Shaders");
        CollectionAssert.DoesNotContain(visibleSidebarTitles, "Schematics");

        // 5. Click "Mods" in InstanceSetup sidebar -> verify shared Mod management lists our server mod!
        var modsSidebarItem = app.Window.GetVisualDescendants().OfType<PclListItem>()
            .First(item => item.IsEffectivelyVisible && item.Title == "Mods");
        await Click(app.Window, modsSidebarItem);
        await Wait(
            () => app.Launcher.InstanceResourceEntries.Any(entry => entry.Title.Contains("Lithium", StringComparison.OrdinalIgnoreCase)),
            "Shared Mod Manager did not load mods from the Fabric server instance's mods/ folder.");

        // 6. Click "Settings" in InstanceSetup sidebar -> configure port 25579, custom world folder, and offline mode
        var settingsSidebarItem = app.Window.GetVisualDescendants().OfType<PclListItem>()
            .First(item => item.IsEffectivelyVisible && item.Title == "Settings");
        await Click(app.Window, settingsSidebarItem);
        await Wait(
            () => app.Window.Find<PclCard>("ServerSettingsCard") is { IsEffectivelyVisible: true },
            "ServerSettingsCard did not appear on InstanceSetup -> Settings.");

        app.Window.Find<TextBox>("EditServerPortTextBox")!.Text = "25579";
        app.Window.Find<TextBox>("EditServerLevelNameTextBox")!.Text = "survival_season_1";
        app.Window.Find<CheckBox>("EditServerOnlineModeCheckBox")!.IsChecked = false;
        await Click(app.Window, app.Window.Find<PclButton>("SaveServerSettingsButton")!);

        // 7. Return to Launch page -> rename server via in-window overlay, then start via the main Launch button!
        await app.Session.NavigateAsync("Launch");
        await Wait(
            () => app.Window.Find<TextBlock>("ServerLocalAddressTextBlock")?.Text == "127.0.0.1:25579",
            "Launch page did not display updated server port 25579.");

        var windowCountBefore = app.Session.Windows.Count;
        _ = Click(app.Window, app.Window.Find<PclButton>("RenameLocalServerButton")!);
        await Wait(
            () => app.Launcher.IsPromptOverlayVisible && app.Launcher.ShowPromptOverlayTextInput,
            "In-app rename text input overlay did not appear.");
        Assert.AreEqual(windowCountBefore, app.Session.Windows.Count, "Rename dialog must be hosted as an in-window overlay.");

        app.Window.Find<TextBox>("PromptOverlayInputTextBox")!.Text = "E2E Fabric Server";
        await Settle();
        var confirmRenameButton = app.Window.Find<Control>("PromptOverlayHost")!
            .GetVisualDescendants()
            .OfType<PclButton>()
            .LastOrDefault(btn => btn.IsEffectivelyVisible);
        Assert.IsNotNull(confirmRenameButton, "Confirm Rename button was not found in overlay.");
        await Click(app.Window, confirmRenameButton);
        await Wait(
            () => !app.Launcher.IsPromptOverlayVisible && app.Launcher.SelectedToolsServerProfile?.Metadata.Name == "E2E Fabric Server",
            "Server instance was not renamed.");
        Assert.AreEqual("E2E Fabric Server", app.Launcher.LaunchVersionSubtitle);

        // 8. Click the main Launch button on the left pane without EULA checked -> verifies in-window EULA overlay & server launch!
        var mainLaunchButton = app.Window.GetVisualDescendants().OfType<PclLaunchButton>().Single();
        Assert.AreEqual("Start Server", app.Launcher.LaunchButtonTitle);
        _ = Click(app.Window, mainLaunchButton);
        await Wait(
            () => app.Launcher.IsPromptOverlayVisible,
            "In-app EULA confirmation overlay did not appear.");
        Assert.AreEqual(windowCountBefore, app.Session.Windows.Count, "EULA dialog must be hosted as an in-window overlay.");

        var agreeButton = app.Window.GetVisualDescendants().OfType<PclButton>()
            .FirstOrDefault(opt => opt.IsEffectivelyVisible && opt.Text == "Agree & Continue");
        Assert.IsNotNull(agreeButton, "Agree & Continue EULA button was not found in overlay.");
        await Click(app.Window, agreeButton);

        await Wait(
            () => app.Window.Find<TextBlock>("ServerStatusBadgeText")?.Text == "Running",
            "Server did not reach Running status on Launch page.");
        Assert.AreEqual("Stop Server", app.Launcher.LaunchButtonTitle);

        var serverDir = app.Launcher.SelectedToolsServerProfile!.Metadata.DirectoryPath;
        Assert.IsTrue(MinecraftServerPropertiesService.ReadEulaAcceptedFromFile(Path.Combine(serverDir, "eula.txt")));
        var savedProps = MinecraftServerPropertiesService.ReadPropertiesFile(Path.Combine(serverDir, "server.properties"));
        Assert.AreEqual(25579, savedProps.ServerPort);
        Assert.AreEqual("survival_season_1", savedProps.LevelName);
        Assert.IsFalse(savedProps.OnlineMode);

        // 9. Send a console command and verify live output right on the Launch page
        var commandBox = app.Window.Find<TextBox>("ServerConsoleCommandTextBox")!;
        commandBox.Text = "/op Alex";
        await Settle();
        await Click(app.Window, app.Window.Find<PclButton>("SendServerConsoleCommandButton")!);
        await Wait(
            () => app.Window.Find<TextBox>("ServerLiveLogConsole")?.Text?.Contains("Executed: op Alex") == true,
            "Live server console on Launch page did not display command response.");

        app.Screenshot("launch-server-running-en");

        // 10. Test one-click Restart while running
        await Click(app.Window, app.Window.Find<PclButton>("RestartLocalServerButton")!);
        await Wait(
            () => app.Window.Find<TextBlock>("ServerStatusBadgeText")?.Text == "Running",
            "Server did not return to Running status after one-click Restart.");

        commandBox = app.Window.Find<TextBox>("ServerConsoleCommandTextBox")!;
        commandBox.Text = "say RestartOK";
        await Settle();
        await Click(app.Window, app.Window.Find<PclButton>("SendServerConsoleCommandButton")!);
        await Wait(
            () => app.Window.Find<TextBox>("ServerLiveLogConsole")?.Text?.Contains("Executed: say RestartOK") == true,
            "Restarted server process did not respond to console commands.");

        // 11. Simulate a crash report, stop server via main Launch button, and verify crash banner + viewer overlay + .zip diagnostics export
        var crashDir = Path.Combine(serverDir, "crash-reports");
        Directory.CreateDirectory(crashDir);
        File.WriteAllText(
            Path.Combine(crashDir, "crash-2026-12-26-e2e.txt"),
            "---- Minecraft Crash Report ----\nDescription: Exception in server tick loop\n\njava.lang.RuntimeException: E2E test crash\n");

        await Click(app.Window, mainLaunchButton);
        await Wait(
            () => app.Window.Find<TextBlock>("ServerStatusBadgeText")?.Text == "Stopped",
            "Server did not return to Stopped status.");
        Assert.AreEqual("Start Server", app.Launcher.LaunchButtonTitle);

        await Wait(
            () => app.Window.Find<Border>("ServerDiagnosticsBanner") is { IsEffectivelyVisible: true },
            "Crash diagnostics banner did not appear after stopping with a crash report present.");
        StringAssert.Contains(
            app.Window.Find<TextBlock>("ServerDiagnosticsBannerText")!.Text,
            "Exception in server tick loop");

        _ = Click(app.Window, app.Window.Find<PclButton>("ViewServerDiagnosticsButton")!);
        await Wait(
            () => app.Launcher.IsPromptOverlayVisible,
            "In-window diagnostics report overlay did not open.");
        Assert.AreEqual(windowCountBefore, app.Session.Windows.Count, "Diagnostics viewer must remain an in-window overlay.");
        StringAssert.Contains(app.Launcher.PromptOverlayMessage, "E2E test crash");
        var confirmDiagButton = app.Window.Find<Control>("PromptOverlayHost")!
            .GetVisualDescendants()
            .OfType<PclButton>()
            .LastOrDefault(btn => btn.IsEffectivelyVisible);
        Assert.IsNotNull(confirmDiagButton, "Diagnostics overlay confirm button was not found.");
        await Click(app.Window, confirmDiagButton);
        await Wait(() => !app.Launcher.IsPromptOverlayVisible, "Diagnostics overlay did not close.");

        await Click(app.Window, app.Window.Find<PclButton>("ExportServerDiagnosticsButton")!);
        var diagnosticsDir = Path.Combine(serverDir, "diagnostics");
        await Wait(
            () => Directory.Exists(diagnosticsDir) && Directory.GetFiles(diagnosticsDir, "*.zip").Length == 1,
            "Diagnostics .zip bundle was not exported.");
    });

    private static void CreateFakeServerJar(string jarPath, string mcVersion)
    {
        using var fs = File.Create(jarPath);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        var entry = zip.CreateEntry("version.json");
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write($$"""{"id":"{{mcVersion}}"}""");
    }

    private static void CreateFakeFabricModJar(string jarPath, string modId, string name)
    {
        using var fs = File.Create(jarPath);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        var entry = zip.CreateEntry("fabric.mod.json");
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write($$"""{"schemaVersion":1,"id":"{{modId}}","version":"0.14.0","name":"{{name}}"}""");
    }

    private static string CreateFakeJavaScript(string root, FrontendPlatformAdapter platformAdapter)
    {
        if (OperatingSystem.IsWindows())
        {
            var cmdPath = Path.Combine(root, "e2e-fake-java.cmd");
            File.WriteAllText(
                cmdPath,
                "@echo off\r\n" +
                "powershell -NoProfile -Command \"[Console]::WriteLine('[Server thread/INFO]: Done (0.100s)! For help, type \\\"help\\\"'); while (($line = [Console]::In.ReadLine()) -ne $null) { [Console]::WriteLine('[Server thread/INFO]: Executed: ' + $line); if ($line -eq 'stop') { exit 0 } }\"\r\n",
                new UTF8Encoding(false));
            return cmdPath;
        }

        var shPath = Path.Combine(root, "e2e-fake-java.sh");
        File.WriteAllText(
            shPath,
            "#!/bin/sh\n" +
            "echo '[Server thread/INFO]: Done (0.100s)! For help, type \"help\"'\n" +
            "while IFS= read -r line; do\n" +
            "  echo \"[Server thread/INFO]: Executed: $line\"\n" +
            "  if [ \"$line\" = \"stop\" ]; then\n" +
            "    exit 0\n" +
            "  fi\n" +
            "done\n",
            new UTF8Encoding(false));
        platformAdapter.EnsureFileExecutable(shPath);
        return shPath;
    }
}
