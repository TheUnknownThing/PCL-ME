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

        // 3. Configure custom port and offline mode in UI
        var portBox = app.Window.Find<TextBox>("EditServerPortTextBox")!;
        portBox.Text = "25579";
        var onlineModeCheckBox = app.Window.Find<CheckBox>("EditServerOnlineModeCheckBox")!;
        onlineModeCheckBox.IsChecked = false;
        await Click(app.Window, app.Window.Find<PclButton>("SaveServerSettingsButton")!);

        Assert.AreEqual("127.0.0.1:25579", app.Window.Find<TextBlock>("ServerLocalAddressTextBlock")!.Text);

        // 4. Click Start Server without EULA checked -> verifies in-window EULA overlay dialog (no separate popup window!)
        var windowCountBefore = app.Session.Windows.Count;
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

        // 7. Click Stop Server and verify clean shutdown
        await Click(app.Window, app.Window.Find<PclButton>("StartOrStopServerButton")!);
        await Wait(
            () => app.Window.Find<TextBlock>("ServerStatusBadgeText")?.Text == "Stopped",
            "Server did not return to Stopped status.");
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
