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

        // Renaming updates metadata on disk while preserving ID and directory path.
        var renamedManaged = FrontendServerStorageService.RenameProfile(importedManaged, "  Renamed Paper Hub  ");
        Assert.AreEqual("Renamed Paper Hub", renamedManaged.Metadata.Name);
        Assert.AreEqual(importedManaged.Metadata.Id, renamedManaged.Metadata.Id);
        var reloadedManaged = FrontendServerStorageService.LoadProfiles(runtimePaths)
            .Single(p => p.Metadata.Id == importedManaged.Metadata.Id);
        Assert.AreEqual("Renamed Paper Hub", reloadedManaged.Metadata.Name);

        // Deleting external profile only unlinks it; precious world data must remain untouched!
        FrontendServerStorageService.DeleteServer(runtimePaths, importedExternal, deleteFilesIfExternal: false);
        Assert.IsTrue(File.Exists(worldMarkerPath));

        // Deleting managed profile deletes its managed directory.
        FrontendServerStorageService.DeleteServer(runtimePaths, renamedManaged);
        Assert.IsFalse(Directory.Exists(renamedManaged.Metadata.DirectoryPath));
        Assert.AreEqual(0, FrontendServerStorageService.LoadProfiles(runtimePaths).Count);

        // Guard against importing or deleting the managed Servers root directory itself.
        var managedRoot = FrontendServerStorageService.GetManagedServersRootDirectory(runtimePaths);
        Directory.CreateDirectory(managedRoot);
        File.WriteAllText(Path.Combine(managedRoot, "server.jar"), "stub");
        Assert.ThrowsExactly<InvalidOperationException>(() =>
            FrontendServerStorageService.ImportExistingTarget(runtimePaths, managedRoot));

        var craftedRootProfile = new FrontendServerProfile(
            new MinecraftServerMetadata(
                Id: "root-guard",
                Name: "Root Guard",
                DirectoryPath: managedRoot,
                CoreKind: MinecraftServerCoreKind.Vanilla,
                MinecraftVersion: "1.21.4",
                CoreVersion: "1.21.4",
                LaunchTarget: "server.jar"),
            new MinecraftServerPropertiesSnapshot(),
            IsManagedDirectory: true);
        FrontendServerStorageService.DeleteServer(runtimePaths, craftedRootProfile);
        Assert.IsTrue(Directory.Exists(managedRoot), "DeleteServer must never delete the Servers root directory.");
    }

    [TestMethod]
    public void ServerInstance_IntegratesIntoLauncherVersions_AndSharesModAndWorldComposition()
    {
        using var env = new ServerWorkflowTestEnvironment();
        var runtimePaths = env.CreateRuntimePaths();
        var launcherDir = Path.Combine(env.RootDirectory, "minecraft");
        Directory.CreateDirectory(launcherDir);

        var localConfig = runtimePaths.OpenLocalConfigProvider();
        localConfig.Set("LaunchFolderSelect", launcherDir);
        localConfig.Sync();

        // 1. Import a standalone Fabric server JAR into <launcherDir>/versions/<instanceName>/
        var incomingDir = Path.Combine(env.RootDirectory, "incoming");
        Directory.CreateDirectory(incomingDir);
        var fabricJar = Path.Combine(incomingDir, "fabric-server-mc.1.21.4.jar");
        CreateJarWithEmbeddedVersionJson(fabricJar, "1.21.4");

        var importedFabric = FrontendServerStorageService.ImportIntoLauncherDirectory(launcherDir, fabricJar, "My Fabric Server");
        Assert.IsTrue(importedFabric.IsManagedDirectory);
        Assert.IsTrue(FrontendRuntimePaths.IsRecognizedInstanceDirectory(importedFabric.ResolvedInstanceDirectory));
        Assert.AreEqual(MinecraftServerCoreKind.Fabric, importedFabric.Metadata.CoreKind);

        // Configure custom world folder + place a Fabric mod in <serverDir>/mods/
        FrontendServerStorageService.SaveServerInstance(
            importedFabric.ResolvedInstanceDirectory,
            importedFabric.Metadata,
            importedFabric.Properties with { LevelName = "season_world" });

        var worldDir = Path.Combine(importedFabric.Metadata.DirectoryPath, "season_world");
        Directory.CreateDirectory(worldDir);
        File.WriteAllText(Path.Combine(worldDir, "level.dat"), "stub");

        var modsDir = Path.Combine(importedFabric.Metadata.DirectoryPath, "mods");
        Directory.CreateDirectory(modsDir);
        CreateSampleFabricModJar(Path.Combine(modsDir, "lithium-fabric.jar"), "lithium", "Lithium");

        localConfig.Set("LaunchInstanceSelect", Path.GetFileName(importedFabric.ResolvedInstanceDirectory));
        localConfig.Sync();

        var composition = FrontendInstanceCompositionService.Compose(runtimePaths);
        Assert.IsTrue(composition.Selection.HasSelection);
        Assert.IsTrue(composition.Selection.IsServer);
        Assert.IsTrue(composition.Selection.IsModable);
        Assert.AreEqual("1.21.4", composition.Selection.VanillaVersion);
        Assert.AreEqual(1, composition.Mods.Entries.Count);
        Assert.AreEqual(1, composition.World.Entries.Count);
        Assert.AreEqual("season_world", composition.World.Entries[0].Title);

        // 2. Link an external Forge server directory into <launcherDir>/versions/ without copying world data
        var externalForgeDir = Path.Combine(env.RootDirectory, "external-forge-srv");
        var forgeArgDir = Path.Combine(externalForgeDir, "libraries", "net", "minecraftforge", "forge", "1.20.1-47.3.0");
        Directory.CreateDirectory(forgeArgDir);
        File.WriteAllText(Path.Combine(forgeArgDir, "unix_args.txt"), "-cp ...");
        File.WriteAllText(Path.Combine(forgeArgDir, "win_args.txt"), "-cp ...");

        var linkedForge = FrontendServerStorageService.ImportIntoLauncherDirectory(launcherDir, externalForgeDir, "Linked Forge");
        Assert.IsFalse(linkedForge.IsManagedDirectory);
        Assert.AreEqual(Path.GetFullPath(externalForgeDir), Path.GetFullPath(linkedForge.Metadata.DirectoryPath));
        Assert.AreNotEqual(
            Path.GetFullPath(linkedForge.ResolvedInstanceDirectory),
            Path.GetFullPath(linkedForge.Metadata.DirectoryPath));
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

        var customScriptPath = Path.Combine(serverDir, plan.StandaloneScriptFileName);
        File.WriteAllText(customScriptPath, "# user custom script");

        session.StartProcess(metadata.Id, metadata.Name, plan, platformAdapter);
        Assert.AreEqual("# user custom script", File.ReadAllText(customScriptPath), "StartProcess must not overwrite an existing user start script.");

        var exportedScriptPath = session.MaterializeStandaloneScript(plan, platformAdapter);
        Assert.AreEqual(customScriptPath, exportedScriptPath);
        Assert.AreNotEqual("# user custom script", File.ReadAllText(customScriptPath));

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
        Assert.AreEqual(0, session.GetLastExitCodeForServer(metadata.Id));
    }

    [TestMethod]
    public async Task SessionManager_TracksAnomalousExitCode_AndEntersFaultedState()
    {
        using var env = new ServerWorkflowTestEnvironment();
        var serverDir = Path.Combine(env.DataDirectory, "Servers", "crash-test");
        Directory.CreateDirectory(serverDir);
        File.WriteAllText(Path.Combine(serverDir, "server.jar"), "stub");

        var platformAdapter = new FrontendPlatformAdapter();
        var crashingJavaPath = env.CreateCrashingJavaExecutable(platformAdapter, exitCode: 1);

        var metadata = new MinecraftServerMetadata(
            Id: "crash-srv",
            Name: "Crash Test Server",
            DirectoryPath: serverDir,
            CoreKind: MinecraftServerCoreKind.Vanilla,
            MinecraftVersion: "1.21.4",
            CoreVersion: "1.21.4",
            LaunchTarget: "server.jar",
            JavaExecutablePath: crashingJavaPath,
            EulaAccepted: true);

        var plan = MinecraftServerLaunchPlanner.BuildLaunchPlan(
            metadata,
            crashingJavaPath,
            MinecraftServerLaunchPlanner.DetectCurrentPlatform());

        var exitedTcs = new TaskCompletionSource<(int Code, bool WasUserStop)>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var session = new FrontendServerSessionManager();
        session.ProcessExited += (code, userStop) => exitedTcs.TrySetResult((code, userStop));

        session.StartProcess(metadata.Id, metadata.Name, plan, platformAdapter);
        var completed = await Task.WhenAny(exitedTcs.Task, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.AreSame(exitedTcs.Task, completed, "Crashing server process did not exit in time.");

        var (exitCode, wasUserStop) = await exitedTcs.Task;
        Assert.AreEqual(1, exitCode);
        Assert.IsFalse(wasUserStop);
        Assert.AreEqual(MinecraftServerProcessState.Faulted, session.State);
        Assert.AreEqual(1, session.GetLastExitCodeForServer(metadata.Id));
        StringAssert.Contains(
            session.GetVisibleLogText(""),
            "OutOfMemoryError: Java heap space",
            "Fast-exiting process output must be completely drained before finalization.");

        // Stopping from Preparing without a running process must still transition cleanly and raise StateChanged.
        using var idleSession = new FrontendServerSessionManager();
        var stateChangedCount = 0;
        idleSession.StateChanged += () => stateChangedCount++;
        idleSession.SetPreparingState("prep-srv", "Preparing Server");
        stateChangedCount = 0;
        await idleSession.StopAsync(TimeSpan.FromSeconds(1));
        Assert.AreEqual(MinecraftServerProcessState.Stopped, idleSession.State);
        Assert.IsNull(idleSession.ActiveServerId);
        Assert.IsTrue(stateChangedCount >= 1, "StopAsync fast path must notify StateChanged.");
    }

    private static void CreateJarWithEmbeddedVersionJson(string jarPath, string versionId)
    {
        using var stream = File.Create(jarPath);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        var entry = archive.CreateEntry("version.json");
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write($$"""{"id": "{{versionId}}", "name": "{{versionId}}"}""");
    }

    private static void CreateSampleFabricModJar(string jarPath, string modId, string name)
    {
        using var stream = File.Create(jarPath);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        var entry = archive.CreateEntry("fabric.mod.json");
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write($$"""{"schemaVersion": 1, "id": "{{modId}}", "version": "0.14.0", "name": "{{name}}"}""");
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

        public string CreateCrashingJavaExecutable(FrontendPlatformAdapter platformAdapter, int exitCode)
        {
            if (OperatingSystem.IsWindows())
            {
                var cmdPath = Path.Combine(RootDirectory, "crashing-java.cmd");
                File.WriteAllText(
                    cmdPath,
                    $"@echo off\r\necho java.lang.OutOfMemoryError: Java heap space 1>&2\r\nexit /b {exitCode}\r\n",
                    new UTF8Encoding(false));
                return cmdPath;
            }

            var shPath = Path.Combine(RootDirectory, "crashing-java.sh");
            File.WriteAllText(
                shPath,
                $"#!/bin/sh\necho 'java.lang.OutOfMemoryError: Java heap space' >&2\nexit {exitCode}\n",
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
