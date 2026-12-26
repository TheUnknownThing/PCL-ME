using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using PCL.UI.Animation;
using PCL.Frontend.Avalonia.ViewModels;

namespace PCL.Frontend.Avalonia.Desktop.Controls;

internal sealed partial class PclLaunchRightPanel : UserControl
{
    private static readonly Easing RouteEnterOpacityEasing = new CubicEaseOut();
    private static readonly Easing RouteEnterTranslateEasing = new BackEaseOut();
    private const double EnterOffsetY = -16d;
    private const double ExitOffsetY = -10d;

    private LauncherViewModel? _launcher;
    private int _launchAnnouncementAnimationVersion;
    private int _routeEnterAnimationVersion;
    private bool _isLaunchHintRendered;

    public PclLaunchRightPanel()
    {
        InitializeComponent();
        ConfigureLaunchHintMotion();
        DataContextChanged += OnDataContextChanged;
        AttachedToVisualTree += OnAttachedToVisualTree;
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        QueueLaunchAnnouncementSync();
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_launcher is not null)
        {
            _launcher.PropertyChanged -= OnLauncherPropertyChanged;
        }

        _launcher = DataContext as LauncherViewModel;
        if (_launcher is not null)
        {
            _launcher.PropertyChanged += OnLauncherPropertyChanged;
        }

        QueueLaunchAnnouncementSync();
    }

    private void OnLauncherPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LauncherViewModel.ShowLaunchAnnouncement) or nameof(LauncherViewModel.IsSelectedInstanceServer))
        {
            QueueLaunchAnnouncementSync();
        }
    }

    private void QueueLaunchAnnouncementSync()
    {
        var version = ++_launchAnnouncementAnimationVersion;
        Dispatcher.UIThread.Post(
            () =>
            {
                if (version != _launchAnnouncementAnimationVersion || VisualRoot is null)
                {
                    return;
                }

                SyncLaunchAnnouncement();
            },
            DispatcherPriority.Render);
    }

    private void SyncLaunchAnnouncement()
    {
        var shouldShow = _launcher is { ShowLaunchAnnouncement: true, IsSelectedInstanceServer: false };
        if (shouldShow == _isLaunchHintRendered)
        {
            return;
        }

        if (shouldShow)
        {
            _isLaunchHintRendered = true;
            LaunchAnnouncementHost.IsVisible = true;
            return;
        }

        if (!_isLaunchHintRendered)
        {
            LaunchAnnouncementHost.IsVisible = false;
            return;
        }

        _isLaunchHintRendered = false;
        LaunchAnnouncementHost.IsVisible = false;
    }

    private void ConfigureLaunchHintMotion()
    {
        Motion.SetAnimateOnVisible(LaunchAnnouncementHost, true);
        Motion.SetInitialOpacity(LaunchAnnouncementHost, 0);
        Motion.SetOffsetX(LaunchAnnouncementHost, 0);
        Motion.SetOffsetY(LaunchAnnouncementHost, EnterOffsetY);
        Motion.SetOvershootTranslation(LaunchAnnouncementHost, true);
        Motion.SetExitOffsetX(LaunchAnnouncementHost, 0);
        Motion.SetExitOffsetY(LaunchAnnouncementHost, ExitOffsetY);
    }

    internal void QueueRouteEnterAnimation()
    {
        if (!_isLaunchHintRendered)
        {
            return;
        }

        var version = ++_routeEnterAnimationVersion;
        Dispatcher.UIThread.Post(
            async () =>
            {
                if (version != _routeEnterAnimationVersion || VisualRoot is null || !_isLaunchHintRendered)
                {
                    return;
                }

                await PlayRouteEnterAnimationAsync(version);
            },
            DispatcherPriority.Loaded);
    }

    private async Task PlayRouteEnterAnimationAsync(int version)
    {
        LaunchAnnouncementHost.Transitions = null;
        LaunchAnnouncementHost.Opacity = 0;
        LaunchAnnouncementHost.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);

        var transform = LaunchAnnouncementHost.RenderTransform as TranslateTransform ?? new TranslateTransform();
        transform.Transitions = null;
        transform.X = 0;
        transform.Y = EnterOffsetY;
        LaunchAnnouncementHost.RenderTransform = transform;

        await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Render);
        if (version != _routeEnterAnimationVersion || !_isLaunchHintRendered || !LaunchAnnouncementHost.IsVisible)
        {
            return;
        }

        LaunchAnnouncementHost.Transitions =
        [
            new DoubleTransition
            {
                Property = Visual.OpacityProperty,
                Duration = MotionDurations.EntranceFade,
                Easing = RouteEnterOpacityEasing
            }
        ];

        transform.Transitions =
        [
            new DoubleTransition
            {
                Property = TranslateTransform.YProperty,
                Duration = MotionDurations.EntranceTranslateOvershoot,
                Easing = RouteEnterTranslateEasing
            }
        ];

        LaunchAnnouncementHost.Opacity = 1;
        transform.Y = 0;
    }

    private void ServerConsoleCommandTextBox_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        if (_launcher is { SendToolsServerCommandCommand: { } cmd } && cmd.CanExecute(null))
        {
            cmd.Execute(null);
            e.Handled = true;
        }
    }

    private void ServerLiveLogConsole_OnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == TextBox.TextProperty && sender is TextBox console && !console.IsFocused)
        {
            var text = console.Text;
            if (!string.IsNullOrEmpty(text))
            {
                console.CaretIndex = text.Length;
            }
        }
    }
}
