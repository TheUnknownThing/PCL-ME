using System.Reflection;
using System.Net;
using System.Net.Http;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.App.Essentials;
using PCL.Core.App.I18n;
using PCL.Core.App.Configuration.Storage;
using PCL.Core.IO.Net.Http.Proxying;
using PCL.Frontend.Avalonia.Cli;
using PCL.Frontend.Avalonia.Desktop.Controls;
using PCL.Frontend.Avalonia.Desktop;
using PCL.Frontend.Avalonia.Desktop.Panes.Right;
using PCL.UI.Animation;
using PCL.Frontend.Avalonia.Models;
using PCL.Frontend.Avalonia.ViewModels;
using PCL.Frontend.Avalonia.Workflows;
using static PCL.Frontend.Avalonia.Test.FrontendDeferredContentTest;

namespace PCL.Frontend.Avalonia.Test;

[TestClass]
[DoNotParallelize]
public sealed class FrontendAppearanceTest
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task MainWindow_ChromeFitsClientAreaAcrossWindowStates(bool usesTilingWindowManager)
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            using var fixture = new AppearanceFixture();
            var window = new MainWindow(usesTilingWindowManager) { DataContext = fixture.Launcher };
            try
            {
                window.Show();
                await Task.Delay(MotionDurations.WindowEnterDelay + TimeSpan.FromMilliseconds(50));
                Tick();
                await Task.Delay(MotionDurations.StartupLift + TimeSpan.FromMilliseconds(50));
                Tick();
                var border = window.FindControl<Border>("MainBorder")!;
                var clip = window.FindControl<Border>("MainClipBorder")!;
                var resize = window.FindControl<Grid>("GridResize")!;
                foreach (var scale in FrontendStartupScalingService.CommonUiScaleFactors)
                {
                    fixture.Launcher.UiScaleFactor = scale;
                    foreach (var state in new[] { WindowState.Normal, WindowState.Maximized,
                                 WindowState.Normal, WindowState.FullScreen, WindowState.Normal })
                    {
                        window.WindowState = state;
                        Tick();

                        var inset = !usesTilingWindowManager && state == WindowState.Normal ? 18d : 0d;
                        var renderedBounds = new Rect(border.Bounds.Size)
                            .TransformToAABB(border.TransformToVisual(window)!.Value);
                        Assert.AreEqual(inset * scale, renderedBounds.X, scale);
                        Assert.AreEqual(inset * scale, renderedBounds.Y, scale);
                        Assert.AreEqual(window.ClientSize.Width - 2 * inset * scale, renderedBounds.Width, scale);
                        Assert.AreEqual(window.ClientSize.Height - 2 * inset * scale, renderedBounds.Height, scale);
                        Assert.AreEqual(inset == 0 ? new CornerRadius(0) : new CornerRadius(6), clip.CornerRadius);
                        Assert.AreEqual(state == WindowState.Normal, resize.IsVisible);
                    }
                }

                if (usesTilingWindowManager)
                {
                    foreach (var name in new[] { "TopLeft", "Top", "TopRight", "Right",
                                 "BottomRight", "Bottom", "BottomLeft", "Left" })
                    {
                        var grip = window.FindControl<Border>(name)!;
                        var gripCenter = grip.TranslatePoint(new Point(grip.Bounds.Width / 2, grip.Bounds.Height / 2), window)!.Value;
                        var hit = window.InputHitTest(gripCenter);
                        Assert.AreSame(grip, hit, $"The {name} resize grip must remain reachable; hit {hit} at {gripCenter}.");
                    }

                    var center = new Point(window.ClientSize.Width / 2, window.ClientSize.Height / 2);
                    Assert.AreNotSame(resize, window.InputHitTest(center), "Resize grips must not block the content.");
                }

                fixture.Launcher.LockWindowSizeSetting = true;
                Tick();
                Assert.IsFalse(window.CanResize);
                Assert.IsFalse(resize.IsVisible);
                Assert.IsFalse(resize.IsHitTestVisible);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [TestMethod]
    public async Task MainWindow_UiScaleFitsClientAreaDuringStartupAndResize()
    {
        await RunOnUiThread(() =>
        {
            using var fixture = new AppearanceFixture();
            fixture.Launcher.UiScaleFactor = .75;
            var window = new MainWindow { DataContext = fixture.Launcher };
            try
            {
                window.Show();
                foreach (var scale in FrontendStartupScalingService.CommonUiScaleFactors)
                {
                    fixture.Launcher.UiScaleFactor = scale;
                    foreach (var size in new[] { new Size(900, 540), new Size(1600, 1000), new Size(900, 720) })
                    {
                        window.Width = size.Width;
                        window.Height = size.Height;
                        Tick();

                        var root = window.FindControl<Grid>("GridRoot")!;
                        var transform = root.TransformToVisual(window)!.Value;
                        var renderedBounds = new Rect(root.Bounds.Size).TransformToAABB(transform);
                        Assert.AreEqual(window.ClientSize.Width, renderedBounds.Width, scale,
                            $"The content width must fit the client area at {scale * 100}%.");
                        Assert.AreEqual(window.ClientSize.Height, renderedBounds.Height, scale,
                            $"The content height must fit the client area at {scale * 100}%.");
                    }
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [TestMethod]
    public async Task DesktopPreferences_PersistAcrossNavigationLocaleChangesAndReset()
    {
        await RunOnUiThread(() =>
        {
            using var fixture = new AppearanceFixture();
            fixture.Navigate(LauncherFrontendSubpageKey.SetupLauncherMisc);
            var launcher = fixture.Launcher;
            Assert.IsFalse(launcher.KeepRunningInTray);
            Assert.IsFalse(launcher.CanConfigureSingleInstance);
            Assert.IsTrue(launcher.EffectiveSingleInstance);
            launcher.EffectiveSingleInstance = false;
            Assert.IsFalse(launcher.SingleInstance);
            Assert.IsTrue(launcher.EffectiveSingleInstance);

            // Turning off tray residency lets the user decide whether to enforce single-instance mode.
            launcher.SelectedCloseActionIndex = 1; // Exit
            Assert.IsTrue(launcher.CanConfigureSingleInstance);
            Assert.IsFalse(launcher.EffectiveSingleInstance);
            launcher.EffectiveSingleInstance = true;
            Assert.IsTrue(launcher.SingleInstance);
            Assert.IsTrue(launcher.EffectiveSingleInstance);

            // Re-enabling tray residency enforces single-instance mode without discarding the saved user preference.
            launcher.KeepRunningInTray = true;
            Assert.IsFalse(launcher.CanConfigureSingleInstance);
            Assert.IsTrue(launcher.EffectiveSingleInstance);
            launcher.KeepRunningInTray = false;
            Assert.IsTrue(launcher.CanConfigureSingleInstance);
            Assert.IsTrue(launcher.SingleInstance);
            Assert.IsTrue(launcher.EffectiveSingleInstance);

            launcher.KeepRunningInTray = true;
            launcher.SelectedCloseActionIndex = 0; // MinimizeToTray
            fixture.Actions.FlushPendingSettings();
            var expected = new FrontendDesktopSettings(true, WindowCloseAction.MinimizeToTray, true);
            Assert.AreEqual(expected, FrontendDesktopSettingsService.Read(new YamlFileProvider(fixture.Paths.LocalConfigPath)));

            fixture.Navigate(LauncherFrontendSubpageKey.SetupLaunch);
            fixture.Navigate(LauncherFrontendSubpageKey.SetupLauncherMisc);
            Assert.AreEqual(expected, launcher.DesktopSettings);
            fixture.I18n.SetLocale("zh-Hans");
            Tick();
            Assert.AreEqual(expected, launcher.DesktopSettings);

            launcher.ResetLauncherMiscSettingsCommand.Execute(null);
            Tick();
            Assert.AreEqual(new FrontendDesktopSettings(), launcher.DesktopSettings);
            Assert.IsFalse(launcher.CanConfigureSingleInstance);
            Assert.IsTrue(launcher.EffectiveSingleInstance);
        });
    }

    [TestMethod]
    public async Task SettingsNavigation_PreservesActiveNetworkConfiguration()
    {
        await RunOnUiThread(() =>
        {
            var originalDns = FrontendHttpProxyService.CurrentSecureDnsConfiguration;
            var originalProxy = HttpClient.DefaultProxy;
            try
            {
                using var fixture = new AppearanceFixture();
                fixture.Actions.PersistLocalValue("SystemSystemUpdate", (int)LauncherUpdateMode.Disabled);
                var activeProxy = new WebProxy();
                var activeDns = new FrontendSecureDnsConfiguration(
                    FrontendSecureDnsMode.DnsOverTls, FrontendSecureDnsProvider.Cloudflare);
                HttpClient.DefaultProxy = activeProxy;
                FrontendHttpProxyService.ApplySecureDnsConfiguration(activeDns);

                // Exercise the same sidebar commands used by the UI, including repeat visits.
                var entries = fixture.Launcher.SidebarSections.SelectMany(section => section.Items).ToArray();
                foreach (var entry in entries.Concat(entries.Reverse()))
                {
                    entry.Command.Execute(null);
                    Assert.AreSame(activeProxy, HttpClient.DefaultProxy, entry.Title);
                    Assert.AreEqual(activeDns, FrontendHttpProxyService.CurrentSecureDnsConfiguration, entry.Title);
                }
            }
            finally
            {
                HttpClient.DefaultProxy = originalProxy;
                FrontendHttpProxyService.ApplySecureDnsConfiguration(originalDns);
            }
        });
    }

    [TestMethod]
    public async Task SettingsNetworkChanges_ApplyImmediatelyAndSurviveNavigation()
    {
        await RunOnUiThread(() =>
        {
            var originalDns = FrontendHttpProxyService.CurrentSecureDnsConfiguration;
            var originalProxy = HttpClient.DefaultProxy;
            try
            {
                using var fixture = new AppearanceFixture();
                fixture.Navigate(LauncherFrontendSubpageKey.SetupLauncherMisc);
                fixture.Launcher.SelectedHttpProxyTypeIndex = 0;
                fixture.Launcher.SelectedSecureDnsModeIndex = (int)FrontendSecureDnsMode.DnsOverTls;
                fixture.Launcher.SelectedSecureDnsProviderIndex = (int)FrontendSecureDnsProvider.Cloudflare;

                Assert.IsInstanceOfType<ProxyManager>(HttpClient.DefaultProxy);
                Assert.AreEqual(ProxyMode.NoProxy, ((ProxyManager)HttpClient.DefaultProxy).Mode);
                var expectedDns = new FrontendSecureDnsConfiguration(
                    FrontendSecureDnsMode.DnsOverTls, FrontendSecureDnsProvider.Cloudflare);
                Assert.AreEqual(expectedDns, FrontendHttpProxyService.CurrentSecureDnsConfiguration);

                fixture.Navigate(LauncherFrontendSubpageKey.SetupLaunch);
                fixture.Navigate(LauncherFrontendSubpageKey.SetupLauncherMisc);
                Assert.AreEqual(0, fixture.Launcher.SelectedHttpProxyTypeIndex);
                Assert.AreEqual((int)FrontendSecureDnsMode.DnsOverTls, fixture.Launcher.SelectedSecureDnsModeIndex);
                Assert.AreEqual((int)FrontendSecureDnsProvider.Cloudflare, fixture.Launcher.SelectedSecureDnsProviderIndex);
                Assert.AreEqual(ProxyMode.NoProxy, ((ProxyManager)HttpClient.DefaultProxy).Mode);
                Assert.AreEqual(expectedDns, FrontendHttpProxyService.CurrentSecureDnsConfiguration);
            }
            finally
            {
                HttpClient.DefaultProxy = originalProxy;
                FrontendHttpProxyService.ApplySecureDnsConfiguration(originalDns);
            }
        });
    }

    [TestMethod]
    public async Task AppearanceChoices_ReuseListsAndRefreshTranslationsAfterLocaleChange()
    {
        await RunOnUiThread(() =>
        {
            using var fixture = new AppearanceFixture();
            var launcher = fixture.Launcher;
            var fonts = launcher.FontOptions;
            var presets = launcher.HomepagePresetOptions;
            var groups = launcher.UiFeatureToggleGroups.ToArray();
            Assert.IsTrue(groups.Length > 0);
            Assert.AreSame(fonts, launcher.FontOptions);
            Assert.AreSame(presets, launcher.HomepagePresetOptions);

            fixture.Navigate(LauncherFrontendSubpageKey.SetupLauncherMisc);
            fixture.Navigate(LauncherFrontendSubpageKey.SetupUI);
            CollectionAssert.AreEqual(groups, launcher.UiFeatureToggleGroups.ToArray());

            var toggle = groups.SelectMany(group => group.Items).First(item => item.ConfigKey == "UiHiddenPageDownload");
            toggle.IsChecked = !toggle.IsChecked;
            Assert.AreSame(toggle, launcher.UiFeatureToggleGroups.SelectMany(group => group.Items)
                .First(item => item.ConfigKey == toggle.ConfigKey));
            Assert.AreEqual(toggle.IsChecked, fixture.Paths.OpenLocalConfigProvider().Get<bool>(toggle.ConfigKey!));

            fixture.Paths.OpenLocalConfigProvider().Set(toggle.ConfigKey!, !toggle.IsChecked);
            fixture.Paths.OpenLocalConfigProvider().Sync();
            fixture.Navigate(LauncherFrontendSubpageKey.SetupLauncherMisc);
            fixture.Navigate(LauncherFrontendSubpageKey.SetupUI);
            Assert.AreEqual(!toggle.IsChecked, launcher.UiFeatureToggleGroups.SelectMany(group => group.Items)
                .First(item => item.ConfigKey == toggle.ConfigKey).IsChecked);

            Assert.IsTrue(fixture.I18n.SetLocale("zh-Hans"));
            Tick();
            Assert.AreNotSame(fonts, launcher.FontOptions);
            Assert.AreNotSame(presets, launcher.HomepagePresetOptions);
            Assert.AreNotEqual(fonts[0], launcher.FontOptions[0]);
            Assert.AreNotEqual(presets[0], launcher.HomepagePresetOptions[0]);
            Assert.AreNotEqual(groups[0].Title, launcher.UiFeatureToggleGroups[0].Title);
            Assert.AreSame(launcher.FontOptions, launcher.FontOptions);
            Assert.AreSame(launcher.HomepagePresetOptions, launcher.HomepagePresetOptions);
        });
    }

    [TestMethod]
    [DataRow(LauncherFrontendSubpageKey.SetupLaunch, false)]
    [DataRow(LauncherFrontendSubpageKey.SetupLaunch, true)]
    [DataRow(LauncherFrontendSubpageKey.SetupGameManage, false)]
    [DataRow(LauncherFrontendSubpageKey.SetupGameManage, true)]
    [DataRow(LauncherFrontendSubpageKey.SetupLauncherMisc, false)]
    [DataRow(LauncherFrontendSubpageKey.SetupLauncherMisc, true)]
    [DataRow(LauncherFrontendSubpageKey.SetupUpdate, false)]
    [DataRow(LauncherFrontendSubpageKey.SetupUpdate, true)]
    public async Task SettingsChoices_PreserveSelectionsAfterLocaleChange(
        LauncherFrontendSubpageKey subpage, bool detachDuringLocaleChange)
    {
        await RunOnUiThread(() =>
        {
            using var fixture = new AppearanceFixture();
            fixture.Actions.PersistLocalValue("SystemSystemUpdate", (int)LauncherUpdateMode.Disabled);
            fixture.Navigate(subpage);
            UserControl view = subpage switch
            {
                LauncherFrontendSubpageKey.SetupLaunch => new SetupLaunchRightPaneView(),
                LauncherFrontendSubpageKey.SetupGameManage => new SetupGameManageRightPaneView(),
                LauncherFrontendSubpageKey.SetupLauncherMisc => new SetupLauncherMiscRightPaneView(),
                LauncherFrontendSubpageKey.SetupUpdate => new SetupUpdateRightPaneView(),
                _ => throw new ArgumentOutOfRangeException(nameof(subpage))
            };
            view.DataContext = fixture.Launcher;
            var window = new Window { Width = 1000, Height = 900, Content = view };
            window.Show();
            Tick();
            foreach (var card in view.GetVisualDescendants().OfType<PclCard>().ToArray())
            {
                card.IsChevronExpanded = true;
            }
            Tick();
            var combos = view.GetVisualDescendants().OfType<ComboBox>().ToArray();
            Assert.IsTrue(combos.Length > 0);
            if (subpage is LauncherFrontendSubpageKey.SetupLaunch or LauncherFrontendSubpageKey.SetupGameManage)
            {
                foreach (var combo in combos) combo.SelectedIndex = 1;
            }
            var selections = combos.Select(combo => combo.SelectedIndex).ToArray();
            Assert.IsTrue(selections.All(index => index >= 0), "Settings must initially have selections.");
            var properties = typeof(LauncherViewModel).GetProperties()
                .Where(property => property.PropertyType == typeof(int) &&
                    property.Name.StartsWith("Selected", StringComparison.Ordinal) &&
                    property.Name.EndsWith("Index", StringComparison.Ordinal)).ToArray();
            var modelSelections = properties.Select(property => property.GetValue(fixture.Launcher)).ToArray();

            foreach (var locale in new[] { "zh-Hans", "zh-Hant", "en-US" })
            {
                if (detachDuringLocaleChange)
                {
                    window.Content = null;
                    fixture.Navigate(LauncherFrontendSubpageKey.SetupUI);
                }
                Assert.IsTrue(fixture.I18n.SetLocale(locale));
                Tick();
                if (detachDuringLocaleChange)
                {
                    fixture.Navigate(subpage);
                    window.Content = view;
                    Tick();
                }
                // Card templates can recreate their controls when the pane is reattached.
                combos = view.GetVisualDescendants().OfType<ComboBox>().ToArray();
                Assert.AreEqual(selections.Length, combos.Length);
                for (var index = 0; index < combos.Length; index++)
                {
                    Assert.AreEqual(selections[index], combos[index].SelectedIndex, $"{subpage}, {locale}, option {index}");
                    Assert.AreEqual(combos[index].Items[selections[index]], combos[index].SelectedItem);
                    Assert.IsFalse(string.IsNullOrWhiteSpace(combos[index].SelectedItem?.ToString()));
                }
                foreach (var (property, index) in properties.Select((property, index) => (property, index)))
                {
                    if (property.Name == nameof(LauncherViewModel.SelectedLauncherLocaleIndex)) continue;
                    Assert.AreEqual(modelSelections[index], property.GetValue(fixture.Launcher), property.Name);
                }
            }
            window.Close();
        });
    }

    [TestMethod]
    public async Task AppearanceSections_LoadCurrentSelectionsAndRetainScrollPositionOnReattach()
    {
        await RunOnUiThread(() =>
        {
            using var fixture = new AppearanceFixture();
            var launcher = fixture.Launcher;
            var view = new SetupUiRightPaneView { DataContext = launcher };
            var window = new Window { Width = 900, Height = 300, Content = view };
            window.Show();
            Tick();
            var items = view.FindControl<StackPanel>("AppearanceSections")!;
            var sections = items.Children.Cast<PclDeferredContentControl>().ToArray();
            Assert.IsNull(sections[4].Content, "Homepage content should start outside the viewport.");

            launcher.SelectedHomepagePresetIndex = 2;
            Assert.IsTrue(fixture.I18n.SetLocale("zh-Hans"));
            Tick();
            sections[4].BringIntoView();
            Tick();
            var homepage = (Control)sections[4].Content!;
            var combo = ((Control)((PclCard)homepage).CardContent!).GetLogicalDescendants().OfType<ComboBox>()
                .Single(control => control.Name == "HomepagePresetComboBox");
            Assert.IsNotNull(combo, "Deferred templates must retain their named selection controls.");
            Assert.AreEqual(launcher.SelectedHomepagePresetIndex, combo.SelectedIndex);
            Assert.AreSame(launcher.HomepagePresetOptions, combo.ItemsSource);
            Assert.IsTrue(fixture.I18n.SetLocale("en-US"));
            Tick();
            Assert.AreEqual(launcher.SelectedHomepagePresetIndex, combo.SelectedIndex);
            Assert.AreSame(launcher.HomepagePresetOptions, combo.ItemsSource);
            var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().First();
            var offset = scroll.Offset;
            Assert.IsTrue(offset.Y > 0);

            window.Content = null;
            window.Content = view;
            Tick();
            Assert.AreSame(homepage, sections[4].Content);
            Assert.AreEqual(offset, scroll.Offset);
            Assert.AreEqual(launcher.SelectedHomepagePresetIndex, combo.SelectedIndex);

            for (var repeat = 0; repeat < 2; repeat++)
            {
                foreach (var index in new[] { 1, 2, 3, 4, 5, 0 })
                {
                    sections[index].BringIntoView();
                    Tick();
                }
            }
            scroll.ScrollToHome();
            Tick();
            Assert.AreEqual(0d, sections[0].Bounds.Y, .01, "Returning home must preserve the start of the layout.");

            launcher.UiFeatureToggleGroups.SelectMany(group => group.Items)
                .Single(item => item.ConfigKey == "UiHiddenFunctionHidden").IsChecked = true;
            Tick();
            sections[5].BringIntoView();
            Tick();
            Assert.IsFalse(launcher.ShowUiFeatureHiddenCard);
            Assert.AreEqual(0d, sections[5].DesiredSize.Height, .01, "A hidden final card must not leave a spacing gap.");
            launcher.ToggleHiddenItemsOverride();
            Tick();
            sections[5].BringIntoView();
            Tick();
            Assert.IsTrue(((PclCard)sections[5].Content!).IsEffectivelyVisible);
            window.Close();
        });
    }

    [TestMethod]
    public async Task JavaSettings_RowsAndFooterFitWhenResizingWithLongPaths()
    {
        await RunOnUiThread(() =>
        {
            using var fixture = new AppearanceFixture();
            var command = new ActionCommand(() => { });
            var entry = new JavaRuntimeEntryViewModel("java", "25.0.2",
                "/home/player/Java installations/" + new string('x', 180) + "/jdk-25",
                ["Enabled", "Automatically installed Java runtime"], true, command, command, command, command);
            fixture.Launcher.JavaRuntimeEntries.Clear();
            fixture.Launcher.JavaRuntimeEntries.Add(entry);
            var view = new SetupJavaRightPaneView { DataContext = fixture.Launcher };
            var window = new Window { Width = 800, Height = 600, Content = view };
            try
            {
                window.Show();
                Tick();
                Assert.IsFalse(view.GetVisualDescendants().OfType<TextBlock>().Any(text => entry.Tags.Contains(text.Text ?? "")),
                    "Runtime tags must not appear on this page.");
                var download = view.FindControl<PclButton>("DownloadJavaButton")!;
                var install = view.FindControl<PclButton>("InstallJavaButton")!;
                Assert.AreSame(fixture.Launcher.DownloadJavaRuntimeCommand, download.Command);
                Assert.AreSame(fixture.Launcher.AddJavaRuntimeCommand, install.Command);
                foreach (var width in new[] { 800d, 480d, 320d, 600d })
                {
                    window.Width = width;
                    Tick();
                    var row = view.GetVisualDescendants().OfType<Border>()
                        .Single(control => control.Classes.Contains("java-row") && ReferenceEquals(control.DataContext, entry));
                    var choice = row.GetVisualDescendants().OfType<RadioButton>().Single();
                    var actions = row.GetVisualDescendants().OfType<StackPanel>()
                        .Single(control => control.Classes.Contains("java-actions"));
                    var choiceBounds = new Rect(choice.Bounds.Size).TransformToAABB(choice.TransformToVisual(row)!.Value);
                    var actionBounds = new Rect(actions.Bounds.Size).TransformToAABB(actions.TransformToVisual(row)!.Value);
                    Assert.IsTrue(actionBounds.Right <= row.Bounds.Width + .1, $"Actions overflow at {width} px.");
                    Assert.IsTrue(choiceBounds.Right <= row.Bounds.Width + .1, $"Selection overflows at {width} px.");
                    if (width < 520)
                        Assert.IsTrue(actionBounds.Top >= choiceBounds.Bottom - .1, "Narrow rows must put actions below the runtime.");
                    else
                        Assert.IsTrue(actionBounds.Left >= choiceBounds.Right - .1, "Wide rows must put actions beside the runtime.");
                    var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single();
                    Assert.IsTrue(scroll.Extent.Width <= scroll.Viewport.Width + .1, "The page must not require horizontal scrolling.");
                    var path = row.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == entry.Info);
                    Assert.AreEqual(TextTrimming.CharacterEllipsis, path.TextTrimming);
                    Assert.AreEqual(entry.Info, ToolTip.GetTip(path));
                    foreach (var button in new[] { download, install })
                    {
                        var bounds = new Rect(button.Bounds.Size).TransformToAABB(button.TransformToVisual(view)!.Value);
                        Assert.IsTrue(bounds.Left >= 0 && bounds.Right <= width, $"Footer button overflows at {width} px.");
                    }
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [TestMethod]
    public async Task JavaSettings_SelectionSupportsRowClicksAndKeyboardWhileDisabledActionsRemainUsable()
    {
        await RunOnUiThread(() =>
        {
            using var fixture = new AppearanceFixture();
            var selections = 0;
            var opens = 0;
            var details = 0;
            var toggles = 0;
            var entry = new JavaRuntimeEntryViewModel("java", "25.0.2", "/usr/lib/jvm/java-25",
                ["Enabled", "Auto scanned"], true, new ActionCommand(() => selections++),
                new ActionCommand(() => opens++), new ActionCommand(() => details++), new ActionCommand(() => toggles++));
            fixture.Launcher.JavaRuntimeEntries.Clear();
            fixture.Launcher.JavaRuntimeEntries.Add(entry);
            var view = new SetupJavaRightPaneView { DataContext = fixture.Launcher };
            var window = new Window { Width = 700, Height = 500, Content = view };
            try
            {
                window.Show();
                Tick();
                var choice = view.GetVisualDescendants().OfType<RadioButton>()
                    .Single(control => ReferenceEquals(control.DataContext, entry));
                var title = choice.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == entry.Title);
                Click(title);
                Assert.AreEqual(1, selections, "Clicking runtime text must select the runtime.");
                Assert.IsTrue(choice.Focus());
                window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
                Assert.AreEqual(2, selections, "Keyboard activation must use the same selection command.");

                entry.IsEnabled = false;
                Tick();
                Assert.IsTrue(title.TextDecorations?.Any(decoration => decoration.Location == TextDecorationLocation.Strikethrough) == true);
                Assert.AreEqual(1d, choice.Opacity, "Disabled runtime information must remain readable.");
                Assert.IsTrue(choice.GetVisualDescendants().OfType<global::Avalonia.Controls.Shapes.Path>()
                    .Single(path => path.Name == "DisabledMark").IsVisible);
                Click(title);
                Assert.AreEqual(2, selections, "Disabled runtimes must not be selectable.");
                var actions = view.GetVisualDescendants().OfType<PclIconButton>()
                    .Where(control => ReferenceEquals(control.DataContext, entry)).ToArray();
                Assert.AreEqual(3, actions.Length);
                foreach (var action in actions)
                {
                    Assert.IsTrue(action.IsEffectivelyEnabled);
                    Click(action);
                }
                Assert.AreEqual(1, opens);
                Assert.AreEqual(1, details);
                Assert.AreEqual(1, toggles, "A disabled runtime must still offer its enable action.");
                Assert.AreEqual(2, selections, "Action buttons must not select the runtime.");
                Assert.AreEqual(entry.ToggleIconData, actions[2].IconData);
                Assert.AreEqual(entry.EnableText, ToolTip.GetTip(actions[2]));
            }
            finally
            {
                window.Close();
            }

            void Click(Control control)
            {
                var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
                window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
                window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
                Tick();
            }
        });
    }

    [TestMethod]
    public async Task JavaSettings_HoverFadesTheAccentWithoutInterpolatingThroughWhite()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            using var fixture = new AppearanceFixture();
            var accent = Color.Parse("#245775");
            Application.Current!.Resources["ColorBrushEntryHoverBackground"] = new SolidColorBrush(accent);
            var command = new ActionCommand(() => { });
            var entry = new JavaRuntimeEntryViewModel("java", "21", "/java", [], true, command, command, command, command);
            fixture.Launcher.JavaRuntimeEntries.Clear();
            fixture.Launcher.JavaRuntimeEntries.Add(entry);
            var view = new SetupJavaRightPaneView { DataContext = fixture.Launcher };
            var window = new Window { Width = 700, Height = 500, Content = view };
            try
            {
                window.Show();
                Tick();
                var row = view.GetVisualDescendants().OfType<Border>()
                    .Single(control => control.Classes.Contains("java-row") && ReferenceEquals(control.DataContext, entry));
                var highlight = row.GetVisualDescendants().OfType<Border>()
                    .Single(control => control.Classes.Contains("java-highlight"));
                Assert.AreEqual(0d, highlight.Opacity);
                window.MouseMove(row.TranslatePoint(new Point(70, 15), window)!.Value);
                foreach (var delay in new[] { 30, 60, 160 })
                {
                    await FrontendMotionTest.Advance(delay);
                    Assert.AreEqual(accent, ((ISolidColorBrush)highlight.Background!).Color,
                        "Every hover frame must retain the accent color while its opacity changes.");
                    Assert.IsTrue(highlight.Opacity > 0);
                }
                Assert.AreEqual(1d, highlight.Opacity);
                window.MouseMove(new Point(2, 2));
                await FrontendMotionTest.Advance(160);
                Assert.AreEqual(0d, highlight.Opacity);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [TestMethod]
    public async Task JavaSettings_DownloadOffersVersionsAndCancellationRestoresTheButton()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            using var fixture = new AppearanceFixture();
            var selection = new TaskCompletionSource<string?>();
            var prompts = 0;
            fixture.Actions.ChoicePresenter = (_, _, options, selectedId, _) =>
            {
                prompts++;
                Assert.IsTrue(options.Any(option => option.Id == "8"));
                Assert.IsTrue(options.Any(option => option.Id == "21"));
                Assert.IsTrue(options.Any(option => option.Id == selectedId));
                return selection.Task;
            };
            var download = fixture.Launcher.DownloadJavaRuntimeCommand;
            var entries = fixture.Launcher.JavaRuntimeEntries.ToArray();
            download.Execute(null);
            Assert.IsFalse(download.CanExecute(null), "A second download must not start while the chooser is open.");
            download.Execute(null);
            Assert.AreEqual(1, prompts);
            selection.SetResult(null);
            await FrontendMotionTest.Advance(30);
            Assert.IsTrue(download.CanExecute(null));
            CollectionAssert.AreEqual(entries, fixture.Launcher.JavaRuntimeEntries.ToArray());
        });
    }

    [TestMethod]
    public async Task SettingsCard_RefreshesItsSurfaceAfterAThemeChangeWithoutHovering()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            using var fixture = new AppearanceFixture();
            var card = new PclCard { Header = "Settings", CardContent = new TextBlock { Text = "Content" } };
            var window = new Window { Width = 500, Height = 300, Content = card };
            try
            {
                window.Show();
                Tick();
                foreach (var darkMode in new[] { 1, 0, 1 })
                {
                    FrontendAppearanceService.ApplyAppearance(Application.Current, new(darkMode, 0, 0, null, null, null, null));
                    await FrontendMotionTest.Advance(300);
                    var expected = PclTheme.GetBrush("ColorBrushMyCard");
                    var actual = card.FindControl<Border>("CardBorder")!.Background;
                    Assert.AreEqual(((ISolidColorBrush)expected).Color, ((ISolidColorBrush)actual!).Color);
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    private sealed class AppearanceFixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "pcl-appearance-test", Guid.NewGuid().ToString("N"));

        public FrontendRuntimePaths Paths { get; }
        public I18nService I18n { get; }
        public LauncherViewModel Launcher { get; }
        public LauncherActionService Actions { get; }

        public AppearanceFixture()
        {
            Paths = new FrontendRuntimePaths(_root, Path.Combine(_root, "temp"), Path.Combine(_root, "data"),
                Path.Combine(_root, "shared"), Path.Combine(_root, "shared", "config.json"),
                Path.Combine(_root, "data", "config.yml"), Path.Combine(_root, "appdata"), []);
            I18n = new I18nService(new I18nSettingsManager(new FrontendConfigProviderAdapter(Paths)));
            Actions = new LauncherActionService(Paths, new FrontendPlatformAdapter(), () => { }, I18n);
            Launcher = LauncherViewModel.CreateBootstrap(AvaloniaCommandParser.CreateDefaultOptions(), Actions, I18n);
            Navigate(LauncherFrontendSubpageKey.SetupUI);
        }

        public void Navigate(LauncherFrontendSubpageKey subpage)
        {
            var navigate = typeof(LauncherViewModel).GetMethod("NavigateTo", BindingFlags.Instance | BindingFlags.NonPublic)!;
            navigate.Invoke(Launcher, [new LauncherFrontendRoute(LauncherFrontendPageKey.Setup, subpage),
                "Appearance test navigation", Activator.CreateInstance(navigate.GetParameters()[2].ParameterType)]);
            Tick();
        }

        public void Dispose()
        {
            Actions.FlushPendingSettings();
            I18n.Dispose();
            Directory.Delete(_root, recursive: true);
        }
    }

    [TestMethod]
    public async Task AppearanceSlider_UpdatesImmediatelyAndSavesOnReleaseKeyboardCompletionAndClose()
    {
        await RunOnUiThread(() =>
        {
            using var fixture = new AppearanceFixture();
            var window = new MainWindow { DataContext = fixture.Launcher };
            var slider = new Slider { Minimum = 0, Maximum = 600 };
            slider.Bind(RangeBase.ValueProperty, new Binding(nameof(LauncherViewModel.LauncherOpacity))
            {
                Source = fixture.Launcher,
                Mode = BindingMode.TwoWay
            });
            window.Content = slider;
            window.Show();
            Tick();
            fixture.Actions.FlushPendingSettings();
            fixture.Actions.PersistLocalValue("UiLauncherTransparent", (int)Math.Round(fixture.Launcher.LauncherOpacity));
            var before = File.ReadAllText(fixture.Paths.LocalConfigPath);

            slider.Value = 400;
            Assert.AreEqual(.8d, window.Opacity, .0001);
            Assert.AreEqual(400d, fixture.Launcher.LauncherOpacity);
            Assert.AreEqual(before, File.ReadAllText(fixture.Paths.LocalConfigPath));
            window.MouseUp(new Point(20, 20), MouseButton.Left, RawInputModifiers.None);
            Assert.AreEqual(400, new YamlFileProvider(fixture.Paths.LocalConfigPath).Get<int>("UiLauncherTransparent"));

            Assert.IsTrue(slider.Focus());
            window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
            Assert.AreEqual((int)Math.Round(slider.Value),
                new YamlFileProvider(fixture.Paths.LocalConfigPath).Get<int>("UiLauncherTransparent"));

            slider.Value = 420;
            window.Close();
            Assert.AreEqual(420, new YamlFileProvider(fixture.Paths.LocalConfigPath).Get<int>("UiLauncherTransparent"));
        });
    }

    [TestMethod]
    public async Task AppearanceSlider_UsesCurrentValuesForNavigationAndSettingsSnapshots()
    {
        await RunOnUiThread(() =>
        {
            using var fixture = new AppearanceFixture();
            fixture.Launcher.LauncherOpacity = 410;
            fixture.Actions.FlushPendingSettings();
            var snapshot = FrontendSettingsSnapshotWorkflowService.CreateSnapshot(fixture.Paths);
            Assert.AreEqual(410, new YamlFileProvider(Path.Combine(snapshot, Path.GetFileName(fixture.Paths.LocalConfigPath)))
                .Get<int>("UiLauncherTransparent"));

            fixture.Launcher.LauncherOpacity = 430;
            fixture.Navigate(LauncherFrontendSubpageKey.SetupLauncherMisc);
            Assert.AreEqual(430, new YamlFileProvider(fixture.Paths.LocalConfigPath).Get<int>("UiLauncherTransparent"));
            fixture.Actions.FlushPendingSettings();
            FrontendSettingsSnapshotWorkflowService.RestoreSnapshot(fixture.Paths, snapshot);
            fixture.Actions.FlushPendingSettings();
            Assert.AreEqual(410, fixture.Paths.OpenLocalConfigProvider().Get<int>("UiLauncherTransparent"));
        });
    }

    [TestMethod]
    public async Task InstanceSlider_PreservesOtherEditsAndExitSavesPendingGlobalValues()
    {
        await RunOnUiThread(() =>
        {
            using var fixture = new AppearanceFixture();
            var instance = Path.Combine(fixture.Paths.DataDirectory, "TestInstance");
            Directory.CreateDirectory(Path.Combine(instance, "mods"));
            var config = Path.Combine(instance, "PCL", "config.v1.yml");
            fixture.Actions.PersistInstanceValue(instance, "VersionRamCustom", 3d);
            fixture.Actions.PersistInstanceValueDeferred(instance, "VersionRamCustom", 6d);
            fixture.Actions.PersistInstanceValueDeferred(instance, "VersionRamCustom", 8d);
            Assert.AreEqual(3d, new YamlFileProvider(config).Get<double>("VersionRamCustom"));
            fixture.Actions.PersistInstanceValue(instance, "VersionArgumentTitle", "My Minecraft");
            Assert.AreEqual(8d, new YamlFileProvider(config).Get<double>("VersionRamCustom"));
            Assert.AreEqual("My Minecraft", new YamlFileProvider(config).Get<string>("VersionArgumentTitle"));

            fixture.Actions.PersistLocalValueDeferred("UiLauncherTransparent", 470);
            fixture.Actions.ExitLauncher();
            Assert.AreEqual(470, new YamlFileProvider(fixture.Paths.LocalConfigPath).Get<int>("UiLauncherTransparent"));
        });
    }
}
