using Avalonia.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.App.Essentials;
using PCL.Core.App.I18n;
using PCL.Core.App.Tasks;
using PCL.Frontend.Avalonia.Cli;
using PCL.Frontend.Avalonia.ViewModels;
using PCL.Frontend.Avalonia.Workflows;
using static PCL.Frontend.Avalonia.Test.FrontendDeferredContentTest;

namespace PCL.Frontend.Avalonia.Test;

[TestClass]
[DoNotParallelize]
public sealed class FrontendTaskManagerTest
{
    [TestMethod]
    public async Task TaskManager_HidesCompletedAndCanceledTasks_AndStripsStrayStageText()
    {
        await RunOnUiThread(() =>
        {
            ClearTaskCenter();
            using var fixture = new TaskManagerFixture();
            try
            {
                var completed = new TestTask("Completed install");
                TaskCenter.Register(completed, start: false);
                completed.ReportState(TaskState.Success, "Done");

                var canceled = new TestTask("Canceled download");
                TaskCenter.Register(canceled, start: false);
                canceled.ReportState(TaskState.Canceled, "Canceled");

                var running = new TestGroupedTask("Auto download Java 8u202 (Mojang)");
                var prepareStage = new TestStageTask("Prepare");
                var downloadStage = new TestStageTask("Support Files");
                var finalizeStage = new TestStageTask("Finalize");
                TaskCenter.Register(running, start: false);
                running.AddStage(prepareStage);
                running.AddStage(downloadStage);
                running.AddStage(finalizeStage);
                prepareStage.Report(TaskState.Success, "Preparing environment", 1d);
                downloadStage.Report(TaskState.Running, "Downloading dependencies: 8/300 (bin/javaws)", 0.25d);
                finalizeStage.Report(TaskState.Waiting, "Waiting to finalize", 0d);
                running.ReportProgress(0.35d, "35%", "2.5 MB/s", 292);
                running.ReportState(TaskState.Running, "Processing bin/javaws...");

                PumpUi();

                Assert.AreEqual(1, fixture.Launcher.TaskManagerEntries.Count);
                Assert.AreEqual(3, TaskCenter.Tasks.Count);

                var entry = fixture.Launcher.TaskManagerEntries[0];
                Assert.AreEqual("Auto download Java 8u202 (Mojang)", entry.Title);
                Assert.IsFalse(entry.ShowStateBadge);
                Assert.IsTrue(entry.ShowProgressBar);
                Assert.IsFalse(entry.ShowSummary);
                Assert.AreEqual("35%", entry.ProgressText);
                Assert.AreEqual("2.5 MB/s", fixture.Launcher.TaskManagerDownloadSpeedText);
                Assert.AreEqual("292", fixture.Launcher.TaskManagerRemainingFilesText);

                Assert.AreEqual(3, entry.StageEntries.Count);
                Assert.AreEqual("✓", entry.StageEntries[0].Indicator);
                Assert.IsFalse(entry.StageEntries[0].HasMessageDetail);
                Assert.AreEqual(string.Empty, entry.StageEntries[0].Message);

                Assert.AreEqual("25%", entry.StageEntries[1].Indicator);
                Assert.IsTrue(entry.StageEntries[1].HasMessageDetail);
                Assert.AreEqual("Downloading dependencies: 8/300 (bin/javaws)", entry.StageEntries[1].Message);
                Assert.IsFalse(entry.StageEntries[1].Message.Contains('•'));

                Assert.AreEqual("···", entry.StageEntries[2].Indicator);
                Assert.IsFalse(entry.StageEntries[2].HasMessageDetail);
                Assert.AreEqual(string.Empty, entry.StageEntries[2].Message);
            }
            finally
            {
                ClearTaskCenter();
            }
        });
    }

    [TestMethod]
    public async Task TaskManager_AutoClosesWhenLastActiveTaskCompletes()
    {
        await RunOnUiThread(() =>
        {
            ClearTaskCenter();
            using var fixture = new TaskManagerFixture();
            try
            {
                var task = new TestTask("Auto download Java 8u202 (Mojang)");
                TaskCenter.Register(task, start: false);
                task.ReportState(TaskState.Running, "Downloading...");
                PumpUi();

                fixture.Launcher.OpenTaskManagerShortcutCommand.Execute(null);
                PumpUi();

                Assert.IsTrue(fixture.Launcher.ShowTaskManagerSurface);
                Assert.AreEqual(1, fixture.Launcher.TaskManagerEntries.Count);

                task.ReportState(TaskState.Success, "Completed");
                PumpUi();

                Assert.AreEqual(0, fixture.Launcher.TaskManagerEntries.Count);
                Assert.IsFalse(fixture.Launcher.ShowTaskManagerSurface);
                Assert.IsTrue(fixture.Launcher.IsLaunchRoute);
            }
            finally
            {
                ClearTaskCenter();
            }
        });
    }

    [TestMethod]
    public async Task TaskManager_AutoClosesWhenLastActiveTaskIsCanceled()
    {
        await RunOnUiThread(() =>
        {
            ClearTaskCenter();
            using var fixture = new TaskManagerFixture();
            try
            {
                var task = new TestTask("Cancelable download");
                TaskCenter.Register(task, start: false);
                task.ReportState(TaskState.Running, "Downloading...");
                PumpUi();

                fixture.Launcher.OpenTaskManagerShortcutCommand.Execute(null);
                PumpUi();

                Assert.IsTrue(fixture.Launcher.ShowTaskManagerSurface);
                var entry = fixture.Launcher.TaskManagerEntries.Single();
                entry.PrimaryActionCommand.Execute(null);
                PumpUi();

                Assert.AreEqual(0, fixture.Launcher.TaskManagerEntries.Count);
                Assert.IsFalse(fixture.Launcher.ShowTaskManagerSurface);
                Assert.IsTrue(fixture.Launcher.IsLaunchRoute);
            }
            finally
            {
                ClearTaskCenter();
            }
        });
    }

    [TestMethod]
    public async Task TaskManager_StaysOpenOnFailure_AndAutoClosesAfterDismissingFailedTask()
    {
        await RunOnUiThread(() =>
        {
            ClearTaskCenter();
            using var fixture = new TaskManagerFixture();
            try
            {
                var task = new TestTask("Failing download");
                TaskCenter.Register(task, start: false);
                task.ReportState(TaskState.Running, "Downloading...");
                PumpUi();

                fixture.Launcher.OpenTaskManagerShortcutCommand.Execute(null);
                PumpUi();

                task.ReportState(TaskState.Failed, "Network timeout");
                PumpUi();

                Assert.IsTrue(fixture.Launcher.ShowTaskManagerSurface);
                Assert.AreEqual(1, fixture.Launcher.TaskManagerEntries.Count);
                var entry = fixture.Launcher.TaskManagerEntries[0];
                Assert.IsTrue(entry.ShowStateBadge);
                Assert.IsFalse(entry.ShowProgressBar);
                Assert.IsTrue(entry.ShowSummary);
                Assert.AreEqual("Network timeout", entry.Summary);

                entry.PrimaryActionCommand.Execute(null);
                PumpUi();

                Assert.AreEqual(0, fixture.Launcher.TaskManagerEntries.Count);
                Assert.IsFalse(fixture.Launcher.ShowTaskManagerSurface);
                Assert.IsTrue(fixture.Launcher.IsLaunchRoute);
            }
            finally
            {
                ClearTaskCenter();
            }
        });
    }

    [TestMethod]
    public async Task TaskManager_OpenedWhileIdle_StaysOpenShowingEmptyState()
    {
        await RunOnUiThread(() =>
        {
            ClearTaskCenter();
            using var fixture = new TaskManagerFixture();
            try
            {
                fixture.Launcher.OpenTaskManagerShortcutCommand.Execute(null);
                PumpUi();

                Assert.IsTrue(fixture.Launcher.ShowTaskManagerSurface);
                Assert.IsTrue(fixture.Launcher.HasNoTaskManagerEntries);
            }
            finally
            {
                ClearTaskCenter();
            }
        });
    }

    private static void PumpUi()
    {
        for (var i = 0; i < 4; i++)
        {
            Dispatcher.UIThread.RunJobs();
            Tick();
        }
    }

    private static void ClearTaskCenter()
    {
        foreach (var task in TaskCenter.Tasks.ToArray())
        {
            TaskCenter.Remove(task);
        }

        Dispatcher.UIThread.RunJobs();
    }

    private sealed class TaskManagerFixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "pcl-task-manager-test", Guid.NewGuid().ToString("N"));
        private readonly I18nService _i18n;
        private readonly LauncherActionService _actions;

        public TaskManagerFixture()
        {
            var paths = new FrontendRuntimePaths(_root, _root + "/temp", _root + "/data", _root + "/shared",
                _root + "/shared/config.json", _root + "/data/config.yml", _root + "/appdata", []);
            _i18n = new I18nService(new I18nSettingsManager(new FrontendConfigProviderAdapter(paths)));
            _actions = new LauncherActionService(paths, new FrontendPlatformAdapter(), () => { }, _i18n);
            Launcher = LauncherViewModel.CreateBootstrap(AvaloniaCommandParser.CreateDefaultOptions(), _actions, _i18n);
        }

        public LauncherViewModel Launcher { get; }

        public void Dispose()
        {
            _actions.FlushPendingSettings();
            _i18n.Dispose();
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
    }

    private class TestTask(string title) : ITask, ITaskProgressive, ITaskProgressStatus, ITaskCancelable
    {
        private TaskProgressStatusSnapshot _status = new("0%", "0 B/s", 0, null);

        public string Title { get; } = title;

        public TaskProgressStatusSnapshot ProgressStatus => _status;

        public event TaskStateEvent StateChanged = delegate { };

        public event TaskProgressEvent ProgressChanged = delegate { };

        public event TaskProgressStatusEvent ProgressStatusChanged = delegate { };

        public Task ExecuteAsync(CancellationToken cancelToken = default) => Task.CompletedTask;

        public void Cancel()
        {
            StateChanged(TaskState.Canceled, "Canceled");
        }

        public void ReportState(TaskState state, string message)
        {
            StateChanged(state, message);
        }

        public void ReportProgress(double progress, string progressText, string speedText, int? remainingFiles)
        {
            ProgressChanged(progress);
            _status = new(progressText, speedText, remainingFiles, null);
            ProgressStatusChanged(_status);
        }
    }

    private sealed class TestGroupedTask(string title) : TestTask(title), ITaskGroup
    {
        public event TaskGroupEvent AddTask = delegate { };

        public event TaskGroupEvent RemoveTask = delegate { };

        public void AddStage(ITask stage) => AddTask(stage);

        public void RemoveStage(ITask stage) => RemoveTask(stage);
    }

    private sealed class TestStageTask(string title) : ITask, ITaskProgressive
    {
        public string Title { get; } = title;

        public event TaskStateEvent StateChanged = delegate { };

        public event TaskProgressEvent ProgressChanged = delegate { };

        public Task ExecuteAsync(CancellationToken cancelToken = default) => Task.CompletedTask;

        public void Report(TaskState state, string message, double progress)
        {
            ProgressChanged(progress);
            StateChanged(state, message);
        }
    }
}
