using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Minecraft.Server;
using PCL.Frontend.Avalonia.Workflows;

namespace PCL.Core.Backend.Test.App;

[TestClass]
public sealed class FrontendServerWorkflowTest
{
    [TestMethod]
    public void StorageService_ImportsStandaloneJarAndExternalForgeFolder_AndPreservesExternalFilesOnDelete()
    {
        using var env = new ServerWorkflowTestEnvironment();
        var runtimePaths = env.CreateRuntimePaths();

        // 1. Standalone JAR with embedded version.json in Downloads directory -> copied into managed Servers/
        var downloadsDir = Path.Combine(env.RootDirectory, "downloads");
        Directory.CreateDirectory(downloadsDir);
        var standaloneJarPath = Path.Combine(downloadsDir, "paper-custom.jar");
        CreateJarWithEmbeddedVersionJson(standaloneJarPath, "1.21.1");

        var importedManaged = FrontendServerStorageService.ImportExistingTarget(runtimePaths, standaloneJarPath, "My Paper Server");
        Assert.IsTrue(importedManaged.IsManagedDirectory);
        Assert.AreEqual(MinecraftServerCoreKind.Paper, importedManaged.Metadata.CoreKind);
        Assert.AreEqual("1.21.1", importedManaged.Metadata.MinecraftVersion);
        Assert.IsTrue(File.Exists(Path.Combine(importedManaged.Metadata.DirectoryPath, "paper-custom.jar")));
        Assert.IsTrue(File.Exists(Path.Combine(importedManaged.Metadata.DirectoryPath, FrontendServerStorageService.MetadataFileName)));

        // 2. Existing external Forge server folder -> registered in-place without copying world data
        var externalForgeDir = Path.Combine(env.RootDirectory, "external-forge");
        var forgeArgDir = Path.Combine(externalForgeDir, "libraries", "net", "minecraftforge", "forge", "1.20.1-47.3.0");
        Directory.CreateDirectory(forgeArgDir);
        File.WriteAllText(Path.Combine(forgeArgDir, "unix_args.txt"), "-cp ...");
        File.WriteAllText(Path.Combine(forgeArgDir, "win_args.txt"), "-cp ...");
        File.WriteAllText(Path.Combine(externalForgeDir, "server.properties"), "server-port=25588\nonline-mode=false\n");
        var worldMarkerPath = Path.Combine(externalForgeDir, "world", "level.dat");
        Directory.CreateDirectory(Path.GetDirectoryName(worldMarkerPath)!);
        File.WriteAllText(worldMarkerPath, "precious-world-data");

        var importedExternal = FrontendServerStorageService.ImportExistingTarget(runtimePaths, externalForgeDir);
        Assert.IsFalse(importedExternal.IsManagedDirectory);
        Assert.AreEqual(MinecraftServerCoreKind.ForgeArgs, importedExternal.Metadata.CoreKind);
        Assert.AreEqual("1.20.1", importedExternal.Metadata.MinecraftVersion);
        Assert.AreEqual(25588, importedExternal.Properties.ServerPort);
        Assert.IsFalse(importedExternal.Properties.OnlineMode);

        var loaded = FrontendServerStorageService.LoadProfiles(runtimePaths);
        Assert.AreEqual(2, loaded.Count);

        // Deleting external profile only unlinks it; precious world data must remain untouched!
        FrontendServerStorageService.DeleteServer(runtimePaths, importedExternal, deleteFilesIfExternal: false);
        Assert.IsTrue(File.Exists(worldMarkerPath));

        // Deleting managed profile deletes its managed directory.
        FrontendServerStorageService.DeleteServer(runtimePaths, importedManaged);
        Assert.IsFalse(Directory.Exists(importedManaged.Metadata.DirectoryPath));
        Assert.AreEqual(0, FrontendServerStorageService.LoadProfiles(runtimePaths).Count);
    }

    [TestMethod]
    public async Task SessionManager_StartsCrossPlatformProcess_StreamsOutput_SendsCommands_AndStopsGracefully()
    {
        using var env = new ServerWorkflowTestEnvironment();
        var serverDir = Path.Combine(env.DataDirectory, "Servers", "live-test");
        Directory.CreateDirectory(serverDir);
        File.WriteAllText(Path.Combine(serverDir, "server.jar"), "stub");

        var platformAdapter = new FrontendPlatformAdapter();
        var fakeJavaPath = env.CreateFakeJavaExecutable(platformAdapter);

        var metadata = new MinecraftServerMetadata(
            Id: "live-srv",
            Name: "Live Test Server",
            DirectoryPath: serverDir,
            CoreKind: MinecraftServerCoreKind.Vanilla,
            MinecraftVersion: "1.21.4",
            CoreVersion: "1.21.4",
            LaunchTarget: "server.jar",
            MaxMemoryMb: 1024,
            MinMemoryMb: 512,
            JavaExecutablePath: fakeJavaPath,
            EulaAccepted: true);

        var plan = MinecraftServerLaunchPlanner.BuildLaunchPlan(
            metadata,
            fakeJavaPath,
            MinecraftServerLaunchPlanner.DetectCurrentPlatform());

        var readyTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var exitedTcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var session = new FrontendServerSessionManager();
        session.SignalDetected += (signal, _) =>
        {
            if (signal == MinecraftServerLogSignal.Ready)
            {
                readyTcs.TrySetResult(true);
            }
        };
        session.ProcessExited += (code, _) => exitedTcs.TrySetResult(code);

        session.StartProcess(metadata.Id, metadata.Name, plan, platformAdapter);
        Assert.IsTrue(File.Exists(Path.Combine(serverDir, plan.StandaloneScriptFileName)));

        var completedReady = await Task.WhenAny(readyTcs.Task, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.AreSame(readyTcs.Task, completedReady, "Server did not report Ready signal. Logs:\n" + session.GetVisibleLogText("<empty>"));
        Assert.AreEqual(MinecraftServerProcessState.Running, session.State);

        var sent = await session.SendCommandAsync("/op Steve");
        Assert.IsTrue(sent);

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline && !session.GetVisibleLogText("").Contains("Executed: op Steve", StringComparison.Ordinal))
        {
            await Task.Delay(50);
        }

        StringAssert.Contains(session.GetVisibleLogText(""), "Executed: op Steve");

        await session.StopAsync(TimeSpan.FromSeconds(5));
        var completedExit = await Task.WhenAny(exitedTcs.Task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.AreSame(exitedTcs.Task, completedExit);
        Assert.AreEqual(MinecraftServerProcessState.Stopped, session.State);
    }

    private static void CreateJarWithEmbeddedVersionJson(string jarPath, string versionId)
    {
        using var stream = File.Create(jarPath);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        var entry = archive.CreateEntry("version.json");
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write($$"""{"id": "{{versionId}}", "name": "{{versionId}}"}""");
    }

    private sealed class ServerWorkflowTestEnvironment : IDisposable
    {
        public string RootDirectory { get; } = Path.Combine(
            Path.GetTempPath(),
            "pcl-server-workflow-test-" + Guid.NewGuid().ToString("N"));
        public string DataDirectory => Path.Combine(RootDirectory, "data");
        public string SharedDirectory => Path.Combine(RootDirectory, "shared");
        public string TempDirectory => Path.Combine(RootDirectory, "temp");
        public string AppDataDirectory => Path.Combine(RootDirectory, "appdata");

        public ServerWorkflowTestEnvironment()
        {
            Directory.CreateDirectory(DataDirectory);
            Directory.CreateDirectory(SharedDirectory);
            Directory.CreateDirectory(TempDirectory);
            Directory.CreateDirectory(AppDataDirectory);
        }

        public FrontendRuntimePaths CreateRuntimePaths() => new(
            ExecutableDirectory: RootDirectory,
            TempDirectory: TempDirectory,
            DataDirectory: DataDirectory,
            SharedConfigDirectory: SharedDirectory,
            SharedConfigPath: Path.Combine(SharedDirectory, "config.v1.json"),
            LocalConfigPath: Path.Combine(DataDirectory, "config.v1.yml"),
            LauncherAppDataDirectory: AppDataDirectory,
            MigrationWarnings: []);

        public string CreateFakeJavaExecutable(FrontendPlatformAdapter platformAdapter)
        {
            if (OperatingSystem.IsWindows())
            {
                var cmdPath = Path.Combine(RootDirectory, "fake-java.cmd");
                File.WriteAllText(
                    cmdPath,
                    "@echo off\r\n" +
                    "powershell -NoProfile -Command \"[Console]::WriteLine('[Server thread/INFO]: Done (0.100s)! For help, type \\\"help\\\"'); while (($line = [Console]::In.ReadLine()) -ne $null) { [Console]::WriteLine('[Server thread/INFO]: Executed: ' + $line); if ($line -eq 'stop') { exit 0 } }\"\r\n",
                    new UTF8Encoding(false));
                return cmdPath;
            }

            var shPath = Path.Combine(RootDirectory, "fake-java.sh");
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

        public void Dispose()
        {
            if (Directory.Exists(RootDirectory))
            {
                Directory.Delete(RootDirectory, recursive: true);
            }
        }
    }
}
