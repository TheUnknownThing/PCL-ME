using System.IO.Compression;
using System.Text;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Minecraft.Server;
using PCL.Frontend.Avalonia.Workflows;
using PCL.UI.Controls;
using static PCL.Frontend.Avalonia.E2E.DesktopFixture;

namespace PCL.Frontend.Avalonia.E2E;

[TestClass]
[DoNotParallelize]
public sealed class ToolsServerE2E
{
    [TestMethod]
    public Task ToolsServer_ImportConfigureLaunchConsoleAndStop_WorksEndToEndInOverlayAndPane() => Run(async () =>
    {
        await using var app = new DesktopFixture();
        await app.Start();
        await Settle();

        // 1. Navigate from Tools -> Toolbox quick-server button directly to Tools/ToolsServer
        await app.Session.NavigateAsync("Tools/ToolsTest");
        await Settle();

        var quickServerButton = app.Window.GetVisualDescendants().OfType<PclButton>()
            .FirstOrDefault(btn => btn.IsEffectivelyVisible && btn.Text == "Quick Server");
        Assert.IsNotNull(quickServerButton, "Quick Server button must appear in Tools Toolbox.");
        await Click(app.Window, quickServerButton);

        await Wait(
            () => app.Window.Find<PclCard>("CreateServerCard") is { IsEffectivelyVisible: true },
            "Tools/ToolsServer CreateServerCard did not appear.");

        // 2. Import a local server.jar through the UI file picker boundary
        var sourceJarDir = Path.Combine(app.Root, "incoming-jars");
        Directory.CreateDirectory(sourceJarDir);
        var sourceJarPath = Path.Combine(sourceJarDir, "paper-1.21.4.jar");
        CreateFakeServerJar(sourceJarPath, "1.21.4");
        var fakeJavaPath = CreateFakeJavaScript(app.Root, app.Actions.PlatformAdapter);

        var importJarButton = app.Window.Find<PclButton>("ImportServerJarButton")!;
        var clickImportTask = Click(app.Window, importJarButton);
        await Wait(() => app.Picker.Dialog is not null, "File picker dialog did not open.");
        var pickerDialog = app.Picker.Dialog!;
        pickerDialog.Find<TextBox>("PickerPath")!.Text = sourceJarPath;
        await Click(pickerDialog, pickerDialog.Find<Button>("PickerOpen")!);
        await clickImportTask;

        await Wait(
            () => app.Window.Find<PclCard>("ActiveServerCard") is { IsEffectivelyVisible: true },
            "ActiveServerCard did not appear after importing server JAR.");

        // Inject our cross-platform fake Java into the profile so no network download is needed
        var importedProfile = app.Launcher.SelectedToolsServerProfile;
        Assert.IsNotNull(importedProfile);
        FrontendServerStorageService.SaveProfile(
            importedProfile.Metadata with { JavaExecutablePath = fakeJavaPath },
            importedProfile.Properties,
            importedProfile.IsManagedDirectory);
        app.Launcher.ReloadToolsServerProfiles(importedProfile.Metadata.Id);
        await Settle();

        // 3. Configure custom port, custom world folder (level-name), and offline mode in UI
        var portBox = app.Window.Find<TextBox>("EditServerPortTextBox")!;
        portBox.Text = "25579";
        var levelNameBox = app.Window.Find<TextBox>("EditServerLevelNameTextBox")!;
        levelNameBox.Text = "survival_season_1";
        var onlineModeCheckBox = app.Window.Find<CheckBox>("EditServerOnlineModeCheckBox")!;
        onlineModeCheckBox.IsChecked = false;
        await Click(app.Window, app.Window.Find<PclButton>("SaveServerSettingsButton")!);

        Assert.AreEqual("127.0.0.1:25579", app.Window.Find<TextBlock>("ServerLocalAddressTextBlock")!.Text);

        // 3b. Rename the server via in-window text input overlay (never a separate popup window!)
        var windowCountBefore = app.Session.Windows.Count;
        _ = Click(app.Window, app.Window.Find<PclButton>("RenameLocalServerButton")!);
        await Wait(
            () => app.Launcher.IsPromptOverlayVisible && app.Launcher.ShowPromptOverlayTextInput,
            "In-app rename text input overlay did not appear.");
        Assert.AreEqual(windowCountBefore, app.Session.Windows.Count, "Rename dialog must be hosted as an in-window overlay, never a separate OS window.");

        var renameInputBox = app.Window.Find<TextBox>("PromptOverlayInputTextBox")!;
        renameInputBox.Text = "E2E Survival Server";
        await Settle();
        var confirmRenameButton = app.Window.GetVisualDescendants().OfType<PclButton>()
            .LastOrDefault(btn => btn.IsEffectivelyVisible && btn.Text == "Rename");
        Assert.IsNotNull(confirmRenameButton, "Confirm Rename button was not found in overlay.");
        await Click(app.Window, confirmRenameButton);
        await Wait(
            () => !app.Launcher.IsPromptOverlayVisible && app.Launcher.SelectedToolsServerProfile?.Metadata.Name == "E2E Survival Server",
            "Server profile was not renamed.");

        // 4. Click Start Server without EULA checked -> verifies in-window EULA overlay dialog (no separate popup window!)
        _ = Click(app.Window, app.Window.Find<PclButton>("StartOrStopServerButton")!);
        await Wait(
            () => app.Launcher.IsPromptOverlayVisible,
            "In-app EULA confirmation overlay did not appear.");
        Assert.AreEqual(windowCountBefore, app.Session.Windows.Count, "EULA dialog must be hosted as an in-window overlay, never a separate OS window.");

        var agreeButton = app.Window.GetVisualDescendants().OfType<PclButton>()
            .FirstOrDefault(opt => opt.IsEffectivelyVisible && opt.Text == "Agree & Continue");
        Assert.IsNotNull(agreeButton, "Agree & Continue EULA button was not found in overlay.");
        await Click(app.Window, agreeButton);

        // 5. Wait for server process to report Ready -> status badge shows "Running"
        await Wait(
            () => app.Window.Find<TextBlock>("ServerStatusBadgeText")?.Text == "Running",
            "Server did not reach Running status.");

        var serverDir = app.Launcher.SelectedToolsServerProfile!.Metadata.DirectoryPath;
        Assert.IsTrue(MinecraftServerPropertiesService.ReadEulaAcceptedFromFile(Path.Combine(serverDir, "eula.txt")));
        var savedProps = MinecraftServerPropertiesService.ReadPropertiesFile(Path.Combine(serverDir, "server.properties"));
        Assert.AreEqual(25579, savedProps.ServerPort);
        Assert.AreEqual("survival_season_1", savedProps.LevelName);
        Assert.IsFalse(savedProps.OnlineMode);

        // 6. Send a console command and verify live output in console
        var commandBox = app.Window.Find<TextBox>("ServerConsoleCommandTextBox")!;
        commandBox.Text = "/op Alex";
        await Settle();
        await Click(app.Window, app.Window.Find<PclButton>("SendServerConsoleCommandButton")!);

        await Wait(
            () => app.Window.Find<TextBox>("ServerLiveLogConsole")?.Text?.Contains("Executed: op Alex") == true,
            "Live server console did not display command response.");

        app.Screenshot("tools-server-running-en");

        // Verify live locale switching while running
        app.Text.SetLocale("zh-Hans");
        await Wait(
            () => app.Window.Find<TextBlock>("ServerStatusBadgeText")?.Text == "运行中",
            "Status badge did not relocalize to zh-Hans.");
        app.Screenshot("tools-server-running-zh");

        app.Text.SetLocale("en-US");
        await Wait(
            () => app.Window.Find<TextBlock>("ServerStatusBadgeText")?.Text == "Running",
            "Status badge did not relocalize back to en-US.");

        // 7. Test one-click Restart while running (persists updated port 25580, stops gracefully, and restarts)
        app.Window.Find<TextBox>("EditServerPortTextBox")!.Text = "25580";
        await Settle();
        await Click(app.Window, app.Window.Find<PclButton>("RestartLocalServerButton")!);
        await Wait(
            () => app.Window.Find<TextBlock>("ServerStatusBadgeText")?.Text == "Running"
                  && MinecraftServerPropertiesService.ReadPropertiesFile(Path.Combine(serverDir, "server.properties")).ServerPort == 25580,
            "Server did not restart with updated port 25580.");

        commandBox = app.Window.Find<TextBox>("ServerConsoleCommandTextBox")!;
        commandBox.Text = "say RestartOK";
        await Settle();
        await Click(app.Window, app.Window.Find<PclButton>("SendServerConsoleCommandButton")!);
        await Wait(
            () => app.Window.Find<TextBox>("ServerLiveLogConsole")?.Text?.Contains("Executed: say RestartOK") == true,
            "Restarted server process did not respond to console commands.");

        // 8. Simulate a crash report on disk, stop server, and verify crash banner + diagnostics viewer & .zip export
        var crashDir = Path.Combine(serverDir, "crash-reports");
        Directory.CreateDirectory(crashDir);
        File.WriteAllText(
            Path.Combine(crashDir, "crash-2026-12-26-e2e.txt"),
            "---- Minecraft Crash Report ----\nDescription: Exception in server tick loop\n\njava.lang.RuntimeException: E2E test crash\n");

        await Click(app.Window, app.Window.Find<PclButton>("StartOrStopServerButton")!);
        await Wait(
            () => app.Window.Find<TextBlock>("ServerStatusBadgeText")?.Text == "Stopped",
            "Server did not return to Stopped status.");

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
