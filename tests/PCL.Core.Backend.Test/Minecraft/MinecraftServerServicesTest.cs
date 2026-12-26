using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Minecraft.Server;

namespace PCL.Core.Test.Minecraft;

[TestClass]
public sealed class MinecraftServerServicesTest
{
    [TestMethod]
    public void PropertiesService_PreservesCommentsAndUnknownKeys_WhileUpdatingManagedFields()
    {
        const string existing = """
            #Minecraft server properties
            #Custom comment line
            view-distance=12
            server-port=25565
            online-mode=true
            level-seed=my-world-seed
            """;

        var updated = MinecraftServerPropertiesService.MergePropertiesContent(
            existing,
            new MinecraftServerPropertiesSnapshot(
                ServerPort: 25575,
                OnlineMode: false,
                MaxPlayers: 32,
                GameMode: "CREATIVE",
                Difficulty: "Hard",
                Motd: "Welcome\nLine 2"));

        StringAssert.Contains(updated, "#Custom comment line");
        StringAssert.Contains(updated, "view-distance=12");
        StringAssert.Contains(updated, "level-seed=my-world-seed");
        StringAssert.Contains(updated, "server-port=25575");
        StringAssert.Contains(updated, "online-mode=false");
        StringAssert.Contains(updated, "max-players=32");
        StringAssert.Contains(updated, "gamemode=creative");
        StringAssert.Contains(updated, "difficulty=hard");
        StringAssert.Contains(updated, "motd=Welcome\\nLine 2");

        var reparsed = MinecraftServerPropertiesService.ParseProperties(updated);
        Assert.AreEqual(25575, reparsed.ServerPort);
        Assert.IsFalse(reparsed.OnlineMode);
        Assert.AreEqual(32, reparsed.MaxPlayers);
        Assert.AreEqual("creative", reparsed.GameMode);
        Assert.AreEqual("hard", reparsed.Difficulty);
        Assert.AreEqual("Welcome\nLine 2", reparsed.Motd);
    }

    [TestMethod]
    public void PropertiesService_ReadsAndWritesEulaCleanly()
    {
        Assert.IsFalse(MinecraftServerPropertiesService.ReadEulaAccepted(null));
        Assert.IsFalse(MinecraftServerPropertiesService.ReadEulaAccepted("# comment\neula=false\n"));
        Assert.IsTrue(MinecraftServerPropertiesService.ReadEulaAccepted("# comment\neula = TRUE\n"));

        var generated = MinecraftServerPropertiesService.BuildEulaContent(accepted: true);
        Assert.IsTrue(MinecraftServerPropertiesService.ReadEulaAccepted(generated));
    }

    [TestMethod]
    public void LaunchPlanner_GeneratesPlatformAppropriateScripts_ForWindowsLinuxAndMacOS()
    {
        using var tempDir = new TempServerDir();
        File.WriteAllText(Path.Combine(tempDir.Path, "server.jar"), "stub");

        var metadata = new MinecraftServerMetadata(
            Id: "srv-1",
            Name: "Cross Platform Server",
            DirectoryPath: tempDir.Path,
            CoreKind: MinecraftServerCoreKind.Paper,
            MinecraftVersion: "1.21.4",
            CoreVersion: "Build 100",
            LaunchTarget: "server.jar",
            MaxMemoryMb: 4096,
            MinMemoryMb: 1024,
            CustomJvmArguments: "-XX:+UseG1GC \"-Dcustom.label=My Server\"",
            UseNoGui: true,
            EulaAccepted: true);

        var winPlan = MinecraftServerLaunchPlanner.BuildLaunchPlan(
            metadata,
            @"C:\Program Files\Eclipse Adoptium\jdk-21\bin\java.exe",
            MinecraftServerPlatformKind.Windows);
        Assert.AreEqual("start.cmd", winPlan.StandaloneScriptFileName);
        StringAssert.Contains(winPlan.StandaloneScriptContent, "chcp 65001 >nul");
        StringAssert.Contains(winPlan.StandaloneScriptContent, "\"C:\\Program Files\\Eclipse Adoptium\\jdk-21\\bin\\java.exe\"");
        StringAssert.Contains(winPlan.StandaloneScriptContent, "\"-Dcustom.label=My Server\"");
        CollectionAssert.Contains(winPlan.Arguments.ToArray(), "-Xmx4096M");
        CollectionAssert.Contains(winPlan.Arguments.ToArray(), "nogui");

        var linuxPlan = MinecraftServerLaunchPlanner.BuildLaunchPlan(
            metadata,
            "/usr/lib/jvm/java-21-openjdk/bin/java",
            MinecraftServerPlatformKind.Linux);
        Assert.AreEqual("start.sh", linuxPlan.StandaloneScriptFileName);
        StringAssert.StartsWith(linuxPlan.StandaloneScriptContent, "#!/usr/bin/env sh\n");
        StringAssert.Contains(linuxPlan.StandaloneScriptContent, "exec '/usr/lib/jvm/java-21-openjdk/bin/java'");
        StringAssert.Contains(linuxPlan.StandaloneScriptContent, "'-Dcustom.label=My Server'");

        var macPlan = MinecraftServerLaunchPlanner.BuildLaunchPlan(
            metadata,
            "/Library/Java/JavaVirtualMachines/temurin-21.jdk/Contents/Home/bin/java",
            MinecraftServerPlatformKind.MacOS);
        Assert.AreEqual("start.command", macPlan.StandaloneScriptFileName);
        StringAssert.StartsWith(macPlan.StandaloneScriptContent, "#!/usr/bin/env sh\n");
    }

    [TestMethod]
    public void LaunchPlanner_AdaptsForgeArgFilesAcrossWindowsAndUnixPlatforms()
    {
        using var tempDir = new TempServerDir();
        var forgeLibDir = Path.Combine(tempDir.Path, "libraries", "net", "minecraftforge", "forge", "1.20.1-47.3.0");
        Directory.CreateDirectory(forgeLibDir);
        File.WriteAllText(Path.Combine(forgeLibDir, "win_args.txt"), "-cp ...");
        File.WriteAllText(Path.Combine(forgeLibDir, "unix_args.txt"), "-cp ...");
        File.WriteAllText(Path.Combine(tempDir.Path, "user_jvm_args.txt"), "# user args");

        // Even when metadata was originally saved on Windows pointing to win_args.txt,
        // launching on Linux/macOS must automatically select unix_args.txt (and vice versa).
        var metadata = new MinecraftServerMetadata(
            Id: "forge-srv",
            Name: "Forge Server",
            DirectoryPath: tempDir.Path,
            CoreKind: MinecraftServerCoreKind.ForgeArgs,
            MinecraftVersion: "1.20.1",
            CoreVersion: "Forge 47.3.0",
            LaunchTarget: "libraries/net/minecraftforge/forge/1.20.1-47.3.0/win_args.txt");

        var linuxPlan = MinecraftServerLaunchPlanner.BuildLaunchPlan(
            metadata,
            "/usr/bin/java",
            MinecraftServerPlatformKind.Linux);
        Assert.AreEqual(MinecraftServerLaunchTargetKind.ArgumentFile, linuxPlan.Target.Kind);
        StringAssert.EndsWith(linuxPlan.Target.RelativeOrFileName, "unix_args.txt");
        CollectionAssert.Contains(linuxPlan.Arguments.ToArray(), "@user_jvm_args.txt");
        CollectionAssert.Contains(linuxPlan.Arguments.ToArray(), "@libraries/net/minecraftforge/forge/1.20.1-47.3.0/unix_args.txt");

        var windowsPlan = MinecraftServerLaunchPlanner.BuildLaunchPlan(
            metadata with { LaunchTarget = "libraries/net/minecraftforge/forge/1.20.1-47.3.0/unix_args.txt" },
            "java.exe",
            MinecraftServerPlatformKind.Windows);
        Assert.AreEqual(MinecraftServerLaunchTargetKind.ArgumentFile, windowsPlan.Target.Kind);
        StringAssert.EndsWith(windowsPlan.Target.RelativeOrFileName, "win_args.txt");
        CollectionAssert.Contains(windowsPlan.Arguments.ToArray(), "@libraries/net/minecraftforge/forge/1.20.1-47.3.0/win_args.txt");
    }

    [TestMethod]
    public void LaunchPlanner_EvaluatesJavaRequirements_ByMinecraftVersionAndCore()
    {
        var modernReq = MinecraftServerLaunchPlanner.EvaluateJavaRequirement("1.21.4", MinecraftServerCoreKind.Paper);
        Assert.IsFalse(MinecraftServerLaunchPlanner.IsJavaMajorCompatible(17, modernReq));
        Assert.IsTrue(MinecraftServerLaunchPlanner.IsJavaMajorCompatible(21, modernReq));

        var midReq = MinecraftServerLaunchPlanner.EvaluateJavaRequirement("1.20.1", MinecraftServerCoreKind.Fabric);
        Assert.IsFalse(MinecraftServerLaunchPlanner.IsJavaMajorCompatible(8, midReq));
        Assert.IsTrue(MinecraftServerLaunchPlanner.IsJavaMajorCompatible(17, midReq));
        Assert.IsTrue(MinecraftServerLaunchPlanner.IsJavaMajorCompatible(21, midReq));

        var legacyForgeReq = MinecraftServerLaunchPlanner.EvaluateJavaRequirement("1.12.2", MinecraftServerCoreKind.ForgeArgs);
        Assert.IsTrue(MinecraftServerLaunchPlanner.IsJavaMajorCompatible(8, legacyForgeReq));
        Assert.IsFalse(MinecraftServerLaunchPlanner.IsJavaMajorCompatible(17, legacyForgeReq));
    }

    [TestMethod]
    public void LaunchPlanner_NormalizesCommandsAndDetectsLogSignals()
    {
        Assert.AreEqual("op Steve", MinecraftServerLaunchPlanner.NormalizeConsoleCommand("  /op Steve  "));
        Assert.AreEqual("list", MinecraftServerLaunchPlanner.NormalizeConsoleCommand("list"));
        Assert.AreEqual(string.Empty, MinecraftServerLaunchPlanner.NormalizeConsoleCommand("   "));

        Assert.AreEqual(
            MinecraftServerLogSignal.Ready,
            MinecraftServerLaunchPlanner.InspectLogLine("[12:00:00] [Server thread/INFO]: Done (3.412s)! For help, type \"help\""));
        Assert.AreEqual(
            MinecraftServerLogSignal.PortBindFailed,
            MinecraftServerLaunchPlanner.InspectLogLine("[12:00:01] [Server thread/WARN]: **** FAILED TO BIND TO PORT!"));
        Assert.AreEqual(
            MinecraftServerLogSignal.EulaRequired,
            MinecraftServerLaunchPlanner.InspectLogLine("[12:00:01] [ServerMain/INFO]: You need to agree to the EULA in order to run the server."));
        Assert.AreEqual(
            MinecraftServerLogSignal.None,
            MinecraftServerLaunchPlanner.InspectLogLine("[12:00:02] [Server thread/INFO]: Preparing spawn area: 42%"));
    }

    private sealed class TempServerDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "pcl-server-backend-test-" + Guid.NewGuid().ToString("N"));

        public TempServerDir()
        {
            Directory.CreateDirectory(Path);
        }

        public void Dispose()
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
    }
}
