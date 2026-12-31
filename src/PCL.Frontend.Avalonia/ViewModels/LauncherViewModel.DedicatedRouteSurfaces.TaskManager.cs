using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Threading;
using PCL.Core.App.Essentials;
using PCL.Core.App.Tasks;
using PCL.Frontend.Avalonia.Workflows;

namespace PCL.Frontend.Avalonia.ViewModels;

internal sealed partial class LauncherViewModel
{
    private static bool IsTaskVisibleInTaskManager(TaskModel task)
    {
        return task.State is TaskState.Running or TaskState.Waiting or TaskState.Failed;
    }

    private static bool HasVisibleTaskManagerTasks()
    {
        return TaskCenter.Tasks.Any(IsTaskVisibleInTaskManager);
    }

    private void RefreshTaskManagerSurface()
    {
        SyncTaskSubscriptions();

        var tasks = TaskCenter.Tasks.ToArray();
        var visibleTasks = tasks
            .Where(IsTaskVisibleInTaskManager)
            .OrderByDescending(task => task.State == TaskState.Running)
            .ThenByDescending(task => task.State == TaskState.Waiting)
            .ThenBy(task => task.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
        var activeTasks = visibleTasks
            .Where(task => task.State is TaskState.Running or TaskState.Waiting)
            .ToArray();

        _taskManagerWaitingCount = tasks.Count(task => task.State == TaskState.Waiting);
        _taskManagerRunningCount = tasks.Count(task => task.State == TaskState.Running);
        _taskManagerFinishedCount = tasks.Count(task => task.State == TaskState.Success || task.State == TaskState.Canceled);
        _taskManagerFailedCount = tasks.Count(task => task.State == TaskState.Failed);

        SyncTaskManagerEntries(visibleTasks);

        var primaryTask = activeTasks.FirstOrDefault() ?? visibleTasks.FirstOrDefault();
        var progressiveActiveTasks = activeTasks.Where(task => task.SupportProgress).ToArray();
        var zeroSpeedText = T("launch.dialog.download_speed.zero");
        var activeSpeedTask = activeTasks.FirstOrDefault(task =>
            !string.IsNullOrWhiteSpace(task.SpeedText)
            && !string.Equals(task.SpeedText, zeroSpeedText, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(task.SpeedText, "0 B/s", StringComparison.OrdinalIgnoreCase));
        var remainingFiles = activeTasks
            .Where(task => task.RemainingFileCount.HasValue)
            .Sum(task => Math.Max(0, task.RemainingFileCount!.Value));

        _taskManagerActiveTaskTitle = primaryTask?.Title ?? LT("shell.task_manager.summary.none");
        _taskManagerOverallProgress = activeTasks.Length == 0
            ? (visibleTasks.Length == 0 ? 1d : 0d)
            : progressiveActiveTasks.Length > 0
                ? Math.Clamp(progressiveActiveTasks.Average(task => task.Progress), 0d, 1d)
                : 0d;
        _taskManagerDownloadSpeedText = activeTasks.Length == 0
            ? zeroSpeedText
            : !string.IsNullOrWhiteSpace(activeSpeedTask?.SpeedText)
                ? activeSpeedTask.SpeedText
                : !string.IsNullOrWhiteSpace(primaryTask?.SpeedText)
                    ? primaryTask.SpeedText
                    : zeroSpeedText;
        _taskManagerRemainingFilesText = activeTasks.Length == 0 ? "0" : remainingFiles.ToString();

        RaisePropertyChanged(nameof(HasTaskManagerEntries));
        RaisePropertyChanged(nameof(HasNoTaskManagerEntries));
        RaisePropertyChanged(nameof(TaskManagerActiveTaskTitle));
        RaisePropertyChanged(nameof(TaskManagerWaitingCount));
        RaisePropertyChanged(nameof(TaskManagerRunningCount));
        RaisePropertyChanged(nameof(TaskManagerFinishedCount));
        RaisePropertyChanged(nameof(TaskManagerFailedCount));
        RaisePropertyChanged(nameof(TaskManagerEmptyTitle));
        RaisePropertyChanged(nameof(TaskManagerEmptyDescription));
        RaisePropertyChanged(nameof(TaskManagerLeftOverallProgressLabel));
        RaisePropertyChanged(nameof(TaskManagerLeftDownloadSpeedLabel));
        RaisePropertyChanged(nameof(TaskManagerLeftRemainingFilesLabel));
        RaisePropertyChanged(nameof(TaskManagerOverallProgress));
        RaisePropertyChanged(nameof(TaskManagerOverallProgressValue));
        RaisePropertyChanged(nameof(TaskManagerOverallProgressText));
        RaisePropertyChanged(nameof(TaskManagerDownloadSpeedText));
        RaisePropertyChanged(nameof(TaskManagerRemainingFilesText));
        RaisePropertyChanged(nameof(TaskManagerSummary));
        RaisePropertyChanged(nameof(HasRunningTaskManagerTasks));
        RaisePropertyChanged(nameof(ShowTaskManagerShortcutButton));
        RaisePropertyChanged(nameof(ShowBottomRightExtraButtons));
        RefreshDynamicUtilityEntries();

        UpdateTaskManagerAutoCloseState(visibleTasks.Length);
    }

    private void UpdateTaskManagerAutoCloseState(int visibleTaskCount)
    {
        if (!ShowTaskManagerSurface)
        {
            _taskManagerShouldAutoCloseWhenEmpty = false;
            return;
        }

        if (visibleTaskCount > 0)
        {
            _taskManagerShouldAutoCloseWhenEmpty = true;
            return;
        }

        if (!_taskManagerShouldAutoCloseWhenEmpty || _taskManagerAutoCloseQueued)
        {
            return;
        }

        _taskManagerAutoCloseQueued = true;
        Dispatcher.UIThread.Post(CloseTaskManagerSurface);
    }

    private void CloseTaskManagerSurface()
    {
        _taskManagerAutoCloseQueued = false;
        if (!ShowTaskManagerSurface || HasVisibleTaskManagerTasks())
        {
            return;
        }

        _taskManagerShouldAutoCloseWhenEmpty = false;
        if (_currentNavigation?.BackTarget?.Route is not null)
        {
            NavigateBack();
            return;
        }

        var launchRoute = new LauncherFrontendRoute(LauncherFrontendPageKey.Launch);
        NavigateTo(
            launchRoute,
            LauncherLocalizationService.DescribeReturnedHome(launchRoute, _i18n),
            RouteNavigationBehavior.Reset);
    }

    private TaskManagerEntryViewModel CreateTaskManagerEntry(TaskModel task)
    {
        if (_taskManagerEntryLookup.TryGetValue(task, out var existingEntry))
        {
            UpdateTaskManagerEntry(existingEntry, task);
            return existingEntry;
        }

        var entry = new TaskManagerEntryViewModel(
            this,
            new ActionCommand(() =>
            {
                if ((task.State is TaskState.Waiting or TaskState.Running) && task.Cancel.CanExecute(null))
                {
                    task.Cancel.Execute(null);
                    return;
                }

                if (task.State is TaskState.Success or TaskState.Canceled or TaskState.Failed)
                {
                    TaskCenter.Remove(task);
                }
            }, () =>
                ((task.State is TaskState.Waiting or TaskState.Running) && task.Cancel.CanExecute(null)) ||
                task.State is TaskState.Success or TaskState.Canceled or TaskState.Failed),
            new ActionCommand(() => task.Pause.Execute(null), () => task.Pause.CanExecute(null)));
        _taskManagerEntryLookup[task] = entry;
        UpdateTaskManagerEntry(entry, task);
        return entry;
    }

    private void UpdateTaskManagerEntry(TaskManagerEntryViewModel entry, TaskModel task)
    {
        var canCancel = (task.State is TaskState.Waiting or TaskState.Running) && task.Cancel.CanExecute(null);
        var canDismiss = task.State is TaskState.Success or TaskState.Canceled or TaskState.Failed;
        var summary = task.State switch
        {
            TaskState.Waiting => string.IsNullOrWhiteSpace(task.StateMessage)
                ? LT("shell.task_manager.placeholders.waiting_state_message")
                : task.StateMessage,
            TaskState.Running => string.IsNullOrWhiteSpace(task.StateMessage) || string.Equals(task.StateMessage, task.Title, StringComparison.Ordinal)
                ? string.Empty
                : task.StateMessage,
            TaskState.Failed => string.IsNullOrWhiteSpace(task.StateMessage)
                ? MapTaskStateLabel(task.State)
                : task.StateMessage,
            _ => string.Empty
        };

        entry.Update(
            task.Title,
            task.State,
            MapTaskStateLabel(task.State),
            summary,
            task.SupportProgress
                ? (string.IsNullOrWhiteSpace(task.ProgressText)
                    ? $"{Math.Round(task.Progress * 100, 1, MidpointRounding.AwayFromZero):0.#}%"
                    : task.ProgressText)
                : string.Empty,
            task.Progress,
            task.SupportProgress,
            string.IsNullOrWhiteSpace(task.SpeedText) ? "0 B/s" : task.SpeedText,
            task.RemainingFileCount?.ToString() ?? "0",
            task.Children.Count,
            task.Children.Select(CreateTaskManagerStageEntry).ToArray(),
            canCancel || canDismiss,
            task.Pause.CanExecute(null));
    }

    private void SyncTaskManagerEntries(IReadOnlyList<TaskModel> orderedTasks)
    {
        var activeTaskSet = orderedTasks.ToHashSet();
        foreach (var staleTask in _taskManagerEntryLookup.Keys.Where(task => !activeTaskSet.Contains(task)).ToArray())
        {
            _taskManagerEntryLookup.Remove(staleTask);
        }

        var desiredEntries = orderedTasks
            .Select(CreateTaskManagerEntry)
            .ToArray();
        var desiredEntrySet = desiredEntries.ToHashSet();

        for (var index = TaskManagerEntries.Count - 1; index >= 0; index--)
        {
            if (!desiredEntrySet.Contains(TaskManagerEntries[index]))
            {
                TaskManagerEntries.RemoveAt(index);
            }
        }

        for (var index = 0; index < desiredEntries.Length; index++)
        {
            var desiredEntry = desiredEntries[index];
            if (index < TaskManagerEntries.Count && ReferenceEquals(TaskManagerEntries[index], desiredEntry))
            {
                continue;
            }

            var existingIndex = TaskManagerEntries.IndexOf(desiredEntry);
            if (existingIndex >= 0)
            {
                TaskManagerEntries.Move(existingIndex, index);
                continue;
            }

            TaskManagerEntries.Insert(index, desiredEntry);
        }

        while (TaskManagerEntries.Count > desiredEntries.Length)
        {
            TaskManagerEntries.RemoveAt(TaskManagerEntries.Count - 1);
        }
    }

    private static TaskManagerStageEntryViewModel CreateTaskManagerStageEntry(TaskModel task)
    {
        var indicator = task.State switch
        {
            TaskState.Success => "✓",
            TaskState.Failed => "×",
            TaskState.Canceled => "×",
            TaskState.Running when task.SupportProgress => $"{Math.Round(task.Progress * 100, MidpointRounding.AwayFromZero)}%",
            TaskState.Running => "···",
            TaskState.Waiting => "···",
            _ => "·"
        };
        var message = task.State switch
        {
            TaskState.Running => string.IsNullOrWhiteSpace(task.StateMessage) ? string.Empty : task.StateMessage,
            TaskState.Failed => string.IsNullOrWhiteSpace(task.StateMessage) ? string.Empty : task.StateMessage,
            _ => string.Empty
        };

        return new TaskManagerStageEntryViewModel(task.State, indicator, task.Title, message);
    }

    private string MapTaskStateLabel(TaskState state)
    {
        return state switch
        {
            TaskState.Waiting => LT("shell.task_manager.states.waiting"),
            TaskState.Running => LT("shell.task_manager.states.running"),
            TaskState.Success => LT("shell.task_manager.states.success"),
            TaskState.Failed => LT("shell.task_manager.states.failed"),
            TaskState.Canceled => LT("shell.task_manager.states.canceled"),
            _ => state.ToString()
        };
    }

    private void OnTaskCenterCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        SyncTaskSubscriptions();
        QueueTaskManagerSurfaceRefresh(immediate: true);
    }

    private void SyncTaskSubscriptions()
    {
        var observedModels = new HashSet<TaskModel>();
        foreach (var task in TaskCenter.Tasks)
        {
            observedModels.Add(task);
            foreach (var child in task.Children)
            {
                observedModels.Add(child);
            }
        }

        foreach (var staleTask in _observedTaskModels.Where(task => !observedModels.Contains(task)).ToArray())
        {
            staleTask.PropertyChanged -= OnTaskModelPropertyChanged;
            staleTask.Children.CollectionChanged -= OnTaskChildrenChanged;
            _observedTaskModels.Remove(staleTask);
            _taskManagerEntryLookup.Remove(staleTask);
        }

        foreach (var activeTask in observedModels)
        {
            if (_observedTaskModels.Add(activeTask))
            {
                activeTask.PropertyChanged += OnTaskModelPropertyChanged;
                activeTask.Children.CollectionChanged += OnTaskChildrenChanged;
            }
        }
    }

    private void OnTaskModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        var isStateTransition = string.Equals(e.PropertyName, nameof(TaskModel.State), StringComparison.Ordinal);
        QueueTaskManagerSurfaceRefresh(immediate: isStateTransition);
    }

    private void OnTaskChildrenChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        SyncTaskSubscriptions();
        QueueTaskManagerSurfaceRefresh(immediate: true);
    }

    private void QueueTaskManagerSurfaceRefresh(bool immediate = false)
    {
        Dispatcher.UIThread.Post(() =>
        {
            EnsureTaskManagerRefreshTimer();
            var refreshTimer = _taskManagerRefreshTimer!;
            if (immediate)
            {
                refreshTimer.Stop();
                RefreshTaskManagerSurface();
                return;
            }

            if (!refreshTimer.IsEnabled)
            {
                refreshTimer.Start();
            }
        });
    }

    private void EnsureTaskManagerRefreshTimer()
    {
        if (_taskManagerRefreshTimer is not null)
        {
            return;
        }

        _taskManagerRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _taskManagerRefreshTimer.Tick += (_, _) =>
        {
            _taskManagerRefreshTimer?.Stop();
            RefreshTaskManagerSurface();
        };
    }
}

