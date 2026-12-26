using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PCL.Frontend.Avalonia.Test;

[TestClass]
[DoNotParallelize]
public sealed class PopupBehaviorTest
{
    [TestMethod]
    public Task OpeningDropdown_DoesNotScrollOuterPage_AtNormalScale() =>
        RunScenarioAsync(scale: 1.0, topHeight: 600, offset: 300, selectedIndex: 3, itemCount: 8, expectAbove: true);

    [TestMethod]
    public Task OpeningDropdown_DoesNotScrollOuterPage_AtScaledUi() =>
        RunScenarioAsync(scale: 1.25, topHeight: 600, offset: 300, selectedIndex: 3, itemCount: 8, expectAbove: true);

    [TestMethod]
    public Task OpeningDropdown_KeepsScaledPlacementAndHitTesting() =>
        RunScenarioAsync(scale: 1.25, topHeight: 28, offset: 0, selectedIndex: 1, itemCount: 4, expectAbove: false);

    [TestMethod]
    public Task OpeningDropdown_ScrollsInsideDropdown_NotOuterPage() =>
        RunScenarioAsync(scale: 1.25, topHeight: 300, offset: 120, selectedIndex: 18, itemCount: 20, expectAbove: null, expectInnerScroll: true);

    [TestMethod]
    public Task OpeningDropdown_KeepsOuterPageStable_ForEverySelectedItem() =>
        RunScenarioAsync(scale: 1.0, topHeight: 600, offset: 320, selectedIndex: 7, itemCount: 8, expectAbove: true);

    private static async Task RunScenarioAsync(
        double scale,
        double topHeight,
        double offset,
        int selectedIndex,
        int itemCount,
        bool? expectAbove = true,
        bool expectInnerScroll = false)
    {
        await FrontendDeferredContentTest.RunOnUiThread(() =>
        {
            var app = Application.Current!;
            app.Styles.Add(new StyleInclude(new Uri("avares://PCL.UI/")) { Source = new Uri("avares://PCL.UI/Themes/PclTheme.axaml") });
            var popupStyle = new Style(x => x.OfType<Popup>());
            popupStyle.Setters.Add(new Setter(Popup.ShouldUseOverlayLayerProperty, true));
            app.Styles.Add(popupStyle);
            app.Resources.MergedDictionaries.Add(new ResourceInclude(new Uri("avares://PCL.UI/")) { Source = new Uri("avares://PCL.UI/Themes/ThemeResources.axaml") });
            app.Resources.MergedDictionaries.Add(new ResourceInclude(new Uri("avares://PCL.UI/")) { Source = new Uri("avares://PCL.UI/Themes/SemanticResources.axaml") });

            var combo = new ComboBox { Width = 180, HorizontalAlignment = HorizontalAlignment.Left };
            for (var i = 0; i < itemCount; i++)
            {
                combo.Items.Add("Item " + i);
            }
            combo.SelectedIndex = selectedIndex;

            var stack = new StackPanel { Spacing = 10 };
            stack.Children.Add(new Border { Height = topHeight, Background = Brushes.LightGray });
            stack.Children.Add(combo);
            for (var i = 0; i < 20; i++)
            {
                stack.Children.Add(new Border { Height = 100, Background = Brushes.LightBlue });
            }

            var scroll = new ScrollViewer { Content = stack };
            var gridRoot = new Grid
            {
                Children = { scroll },
                RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Absolute),
                RenderTransform = new ScaleTransform(scale, scale),
                Width = 800 / scale,
                Height = 500 / scale
            };
            var window = new Window { Width = 800, Height = 500, Content = gridRoot };
            window.Show();
            Tick();
            scroll.Offset = new Vector(0, offset);
            Tick();
            window.UpdateLayout();
            Tick();

            var initialOffset = scroll.Offset;
            var comboRect = BoundsInWindow(combo, window);
            var comboPoint = combo.TranslatePoint(new Point(combo.Bounds.Width / 2, combo.Bounds.Height / 2), window)!.Value;
            var preHit = window.InputHitTest(comboPoint) as Visual;
            Assert.IsTrue(preHit is not null &&
                        (ReferenceEquals(preHit, combo) || preHit.GetVisualAncestors().Contains(combo)),
                $"The ComboBox must be hittable before opening its dropdown (hit {preHit?.GetType().Name} at {comboPoint}).");

            window.MouseMove(comboPoint);
            window.MouseDown(comboPoint, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(comboPoint, MouseButton.Left, RawInputModifiers.None);
            Tick();

            Assert.IsTrue(combo.IsDropDownOpen, "The dropdown did not open.");
            Assert.AreEqual(initialOffset, scroll.Offset,
                "Opening a dropdown must not scroll the outer page.");
            var popup = combo.GetVisualDescendants().OfType<Popup>().Single();
            Assert.IsTrue(popup.IsUsingOverlayLayer, "Dropdowns must stay in the window overlay layer.");
            Assert.AreSame(window, TopLevel.GetTopLevel(popup.Child!));
            var host = (Control)popup.Host!;
            var hostRect = BoundsInWindow(host, window);
            Assert.AreEqual(comboRect.Width, hostRect.Width, 1.5,
                "The dropdown width must match the scaled ComboBox width.");
            Assert.AreEqual(comboRect.X, hostRect.X, 1.5,
                "The dropdown must be horizontally aligned with its ComboBox.");
            if (expectAbove is { } above)
            {
                if (above)
                {
                    Assert.AreEqual(comboRect.Y, hostRect.Bottom, 1.5,
                        "At the bottom edge the dropdown must open flush above its ComboBox.");
                }
                else
                {
                    Assert.AreEqual(comboRect.Bottom, hostRect.Y, 1.5,
                        "With room below the dropdown must open flush under its ComboBox.");
                }
            }

            var contentRect = BoundsInWindow(popup.Child!, window);
            Assert.AreEqual(hostRect.Width, contentRect.Width, 3,
                "Scaled dropdown content must fill the scaled popup host.");
            Assert.IsTrue(contentRect.Left >= hostRect.Left - 0.5 && contentRect.Right <= hostRect.Right + 0.5,
                $"Dropdown content {contentRect} must stay within its host {hostRect}.");

            var popupChild = popup.Child!;
            var popupItem = popupChild.GetVisualDescendants().OfType<ComboBoxItem>()
                .First(item => item.IsEffectivelyVisible && !Equals(item.Content, "Item " + selectedIndex));
            var popupScroll = popupChild.GetVisualDescendants().OfType<ScrollViewer>().First();
            if (expectInnerScroll)
            {
                Assert.IsTrue(popupScroll.Offset.Y > 0,
                    "The dropdown must scroll internally to reveal the selected item.");
                Assert.AreEqual(initialOffset, scroll.Offset,
                    "Scrolling the dropdown must not scroll the outer page.");
            }

            var itemPoint = popupItem.TranslatePoint(
                new Point(popupItem.Bounds.Width / 2, popupItem.Bounds.Height / 2), window)!.Value;
            var itemHit = window.InputHitTest(itemPoint) as Visual;
            Assert.IsTrue(itemHit is not null &&
                        (ReferenceEquals(itemHit, popupChild) || itemHit.GetVisualAncestors().Contains(popupChild)),
                "The dropdown item must be hittable at its scaled screen position.");
            var expectedIndex = int.Parse(((string)popupItem.Content!)["Item ".Length..]);

            window.MouseMove(itemPoint);
            window.MouseDown(itemPoint, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(itemPoint, MouseButton.Left, RawInputModifiers.None);
            Tick();

            Assert.AreEqual(expectedIndex, combo.SelectedIndex, "Clicking a dropdown item must select it.");
            Assert.IsFalse(combo.IsDropDownOpen, "Clicking a dropdown item must close the dropdown.");
            Assert.AreEqual(initialOffset, scroll.Offset,
                "Selecting a dropdown item must not scroll the outer page.");

            window.Close();
        });
    }

    private static Rect BoundsInWindow(Visual visual, TopLevel window)
    {
        var topLeft = visual.TranslatePoint(default, window)!.Value;
        var bottomRight = visual.TranslatePoint(
            new Point(visual.Bounds.Width, visual.Bounds.Height), window)!.Value;
        return new Rect(topLeft.X, topLeft.Y, bottomRight.X - topLeft.X, bottomRight.Y - topLeft.Y);
    }

    private static void Tick()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }
}
