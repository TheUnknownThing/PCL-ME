using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.UI;
using PCL.UI.Controls;
using static PCL.Frontend.Avalonia.Test.FrontendDeferredContentTest;

namespace PCL.Frontend.Avalonia.Test;

[TestClass]
[DoNotParallelize]
public sealed class PclHoverTest
{
    [TestMethod]
    public async Task Scrolling_KeepsHoverOnTheOriginalItemUntilThePointerMoves()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            var idleColor = Color.Parse("#111111");
            var hoverColor = Color.Parse("#2277AA");
            var accentColor = Color.Parse("#BB3311");
            var secondaryIdleColor = Color.Parse("#888888");
            var idleBrush = new SolidColorBrush(idleColor);
            var hoverBrush = new SolidColorBrush(hoverColor);
            var accentBrush = new SolidColorBrush(accentColor);
            var resources = Application.Current!.Resources;
            resources["ColorBrushSemiTransparent"] = new SolidColorBrush(Colors.Transparent);
            resources["ColorBrush6"] = new SolidColorBrush(Colors.Transparent);
            resources["ColorBrush7"] = hoverBrush;
            resources["ColorBrushEntryHoverBackground"] = hoverBrush;
            resources["ColorBrushHalfWhite"] = idleBrush;
            resources["ColorBrush3"] = accentBrush;
            resources["ColorBrushGray1"] = new SolidColorBrush(secondaryIdleColor);

            var buttons = Enumerable.Range(0, 30).Select(index => new PclOutlineButton
            {
                Text = $"Item {index}",
                Height = 40,
                Width = 180,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 8)
            }).ToArray();
            var panel = new StackPanel();
            foreach (var button in buttons)
            {
                panel.Children.Add(button);
            }

            var scroll = new ScrollViewer { Content = panel };
            var window = new Window { Width = 400, Height = 300, Content = scroll };
            try
            {
                window.Show();
                Tick();

                Point PointFor(int index) =>
                    buttons[index].TranslatePoint(new Point(80, 20), window)!.Value;

                int LogicalIndex() => Array.FindIndex(buttons, button => PclHover.IsHovered(button));
                int PseudoIndex() => Array.FindIndex(
                    buttons,
                    button => ((IPseudoClasses)button.Classes).Contains(":pointerover"));
                Color ForegroundOf(int index) =>
                    ((ISolidColorBrush)buttons[index].FindControl<TextBlock>("LabText")!.Foreground!).Color;

                window.MouseMove(PointFor(3));
                Tick();
                Assert.AreEqual(3, LogicalIndex(), "Hover should start on the item under the pointer.");
                Assert.AreEqual(3, PseudoIndex());
                Assert.AreEqual(accentColor, ForegroundOf(3));

                var pointer = PointFor(3);
                window.MouseWheel(pointer, new Vector(0, -4));
                Tick();
                Assert.IsTrue(scroll.Offset.Y > 0, "The wheel should have scrolled the list.");
                Assert.AreEqual(3, LogicalIndex(), "Scrolling must keep hover on the previous item.");
                Assert.AreEqual(3, PseudoIndex(), "Scrolling must keep :pointerover on the previous item.");
                Assert.AreEqual(accentColor, ForegroundOf(3), "The hovered item must not flash while scrolling.");
                Assert.AreNotEqual(accentColor, ForegroundOf(7), "The item scrolled under the pointer must not light up.");

                window.MouseMove(new Point(pointer.X + 1, pointer.Y));
                Tick();
                var indexUnderPointer = Array.FindIndex(buttons, button =>
                {
                    var top = button.TranslatePoint(default, window)!.Value.Y;
                    return pointer.Y >= top && pointer.Y < top + button.Bounds.Height;
                });
                Assert.AreEqual(indexUnderPointer, LogicalIndex(), "Pointer movement should resync hover after scrolling.");
                Assert.AreEqual(indexUnderPointer, PseudoIndex());
                Assert.AreEqual(accentColor, ForegroundOf(indexUnderPointer));
                Assert.AreEqual(secondaryIdleColor, ForegroundOf(3));

                scroll.ScrollToHome();
                Tick();
                var programmaticPointer = PointFor(2);
                window.MouseMove(programmaticPointer);
                Tick();
                Assert.AreEqual(2, LogicalIndex());

                scroll.Offset = scroll.Offset.WithY(scroll.Offset.Y + 96);
                Tick();
                Assert.AreEqual(2, LogicalIndex(), "Programmatic scrolling must keep hover frozen as well.");
                Assert.AreEqual(2, PseudoIndex());

                window.MouseMove(new Point(programmaticPointer.X + 1, programmaticPointer.Y));
                Tick();
                var indexAfterProgrammaticScroll = Array.FindIndex(buttons, button =>
                {
                    var top = button.TranslatePoint(default, window)!.Value.Y;
                    return programmaticPointer.Y >= top && programmaticPointer.Y < top + button.Bounds.Height;
                });
                Assert.AreEqual(indexAfterProgrammaticScroll, LogicalIndex());
                Assert.AreEqual(indexAfterProgrammaticScroll, PseudoIndex());

                window.MouseMove(new Point(320, 150));
                Tick();
                Assert.AreEqual(-1, LogicalIndex(), "Moving off the list must clear hover.");
                Assert.AreEqual(-1, PseudoIndex());
            }
            finally
            {
                window.Close();
            }

            await Task.Yield();
        });
    }

    [TestMethod]
    public async Task Scrolling_KeepsPointerOverPseudoClassOnDefaultButtons()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            var buttons = Enumerable.Range(0, 30).Select(index => new Button
            {
                Content = $"Button {index}",
                Height = 40,
                Width = 180,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 8)
            }).ToArray();
            var panel = new StackPanel();
            foreach (var button in buttons)
            {
                panel.Children.Add(button);
            }

            var scroll = new ScrollViewer { Content = panel };
            var window = new Window { Width = 400, Height = 300, Content = scroll };
            try
            {
                Assert.IsFalse(PclHover.IsHovered(buttons[0]));
                window.Show();
                Tick();

                Point PointFor(int index) =>
                    buttons[index].TranslatePoint(new Point(80, 20), window)!.Value;
                int PseudoIndex() => Array.FindIndex(
                    buttons,
                    button => ((IPseudoClasses)button.Classes).Contains(":pointerover"));

                var pointer = PointFor(3);
                window.MouseMove(pointer);
                Tick();
                Assert.AreEqual(3, PseudoIndex());

                window.MouseWheel(pointer, new Vector(0, -4));
                Tick();
                Assert.IsTrue(scroll.Offset.Y > 0);
                Assert.AreEqual(3, PseudoIndex(), "Default controls must not flash hover while scrolling.");
                var rawIndexUnderPointer = Array.FindIndex(buttons, button => button.IsPointerOver);
                Assert.AreNotEqual(3, rawIndexUnderPointer, "The scene invalidation should have moved Avalonia's raw pointer-over.");
                Assert.AreNotEqual(-1, rawIndexUnderPointer);

                window.MouseMove(new Point(pointer.X + 1, pointer.Y));
                Tick();
                Assert.AreEqual(rawIndexUnderPointer, PseudoIndex(), "Mouse movement must transfer :pointerover to the item under the pointer.");
            }
            finally
            {
                window.Close();
            }

            await Task.Yield();
        });
    }

    [TestMethod]
    public async Task Scrolling_ClearsFrozenHoverWhenTheHoveredContainerIsRecycled()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            var buttons = Enumerable.Range(0, 30).Select(index => new PclOutlineButton
            {
                Text = $"Item {index}",
                DataContext = new object(),
                Height = 40,
                Width = 180,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 8)
            }).ToArray();
            var panel = new StackPanel();
            foreach (var button in buttons)
            {
                panel.Children.Add(button);
            }

            var scroll = new ScrollViewer { Content = panel };
            var window = new Window { Width = 400, Height = 300, Content = scroll };
            try
            {
                window.Show();
                Tick();
                var pointer = buttons[0].TranslatePoint(new Point(80, 20), window)!.Value;
                window.MouseMove(pointer);
                Tick();
                Assert.IsTrue(PclHover.IsHovered(buttons[0]));

                buttons[0].DataContext = new object();
                scroll.Offset = scroll.Offset.WithY(scroll.Offset.Y + 96);
                Tick();
                Assert.IsTrue(scroll.Offset.Y > 0);
                Assert.IsFalse(PclHover.IsHovered(buttons[0]),
                    "Recycled containers must drop frozen hover when their data context changes.");
                Assert.IsFalse(((IPseudoClasses)buttons[0].Classes).Contains(":pointerover"));
            }
            finally
            {
                window.Close();
            }

            await Task.Yield();
        });
    }

    [TestMethod]
    public async Task MovingIntoGap_ClearsHoverWithoutFlashingWhenContentShiftsUnderThePointer()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            var buttons = Enumerable.Range(0, 10).Select(index => new PclOutlineButton
            {
                Text = $"Item {index}",
                Height = 40,
                Width = 180,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 8)
            }).ToArray();
            var panel = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0)
            };
            foreach (var button in buttons)
            {
                panel.Children.Add(button);
            }

            var window = new Window { Width = 400, Height = 300, Content = panel };
            try
            {
                window.Show();
                Tick();
                int LogicalIndex() => Array.FindIndex(buttons, button => PclHover.IsHovered(button));
                int PseudoIndex() => Array.FindIndex(
                    buttons,
                    button => ((IPseudoClasses)button.Classes).Contains(":pointerover"));

                var buttonPoint = buttons[0].TranslatePoint(new Point(80, 20), window)!.Value;
                window.MouseMove(buttonPoint);
                Tick();
                Assert.AreEqual(0, LogicalIndex());
                Assert.AreEqual(0, PseudoIndex());

                var gapPoint = buttons[0].TranslatePoint(new Point(80, 44), window)!.Value;
                window.MouseMove(gapPoint);
                Tick();
                Assert.AreEqual(-1, LogicalIndex(), "Moving into the gap between buttons must clear hover.");
                Assert.AreEqual(-1, PseudoIndex());

                panel.Margin = new Thickness(0, -40, 0, 0);
                Tick();
                Assert.AreEqual(-1, LogicalIndex(),
                    "Content shifting under a stationary pointer in the gap must not flash hover.");
                Assert.AreEqual(-1, PseudoIndex());

                window.MouseMove(new Point(gapPoint.X + 1, gapPoint.Y));
                Tick();
                var indexUnderPointer = Array.FindIndex(buttons, button =>
                {
                    var top = button.TranslatePoint(default, window)!.Value.Y;
                    return gapPoint.Y >= top && gapPoint.Y < top + button.Bounds.Height;
                });
                Assert.AreNotEqual(-1, indexUnderPointer, "The shift should place a button under the pointer.");
                Assert.AreEqual(indexUnderPointer, LogicalIndex());
                Assert.AreEqual(indexUnderPointer, PseudoIndex());
            }
            finally
            {
                window.Close();
            }

            await Task.Yield();
        });
    }
    [TestMethod]
    public async Task ClickingAfterScrolling_TransfersHoverBeforePressHandling()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            var buttons = Enumerable.Range(0, 30).Select(index => new PclOutlineButton
            {
                Text = $"Item {index}",
                Height = 40,
                Width = 180,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 8)
            }).ToArray();
            var panel = new StackPanel();
            foreach (var button in buttons)
            {
                panel.Children.Add(button);
            }

            var scroll = new ScrollViewer { Content = panel };
            var window = new Window { Width = 400, Height = 300, Content = scroll };
            try
            {
                window.Show();
                Tick();
                Point PointFor(int index) =>
                    buttons[index].TranslatePoint(new Point(80, 20), window)!.Value;
                int LogicalIndex() => Array.FindIndex(buttons, button => PclHover.IsHovered(button));
                int PseudoIndex() => Array.FindIndex(
                    buttons,
                    button => ((IPseudoClasses)button.Classes).Contains(":pointerover"));

                var pointer = PointFor(3);
                window.MouseMove(pointer);
                Tick();
                Assert.AreEqual(3, LogicalIndex());

                window.MouseWheel(pointer, new Vector(0, -4));
                Tick();
                Assert.AreEqual(3, LogicalIndex(), "Scrolling must keep hover frozen before the click.");

                var indexUnderPointer = Array.FindIndex(buttons, button =>
                {
                    var top = button.TranslatePoint(default, window)!.Value.Y;
                    return pointer.Y >= top && pointer.Y < top + button.Bounds.Height;
                });
                Assert.AreNotEqual(3, indexUnderPointer, "The wheel should place a different item under the pointer.");

                window.MouseDown(pointer, MouseButton.Left, RawInputModifiers.None);
                Tick();
                Assert.AreEqual(indexUnderPointer, LogicalIndex(),
                    "Pressing without prior pointer movement must transfer hover to the pressed item.");
                Assert.AreEqual(indexUnderPointer, PseudoIndex());
                window.MouseUp(pointer, MouseButton.Left, RawInputModifiers.None);
                Tick();
            }
            finally
            {
                window.Close();
            }

            await Task.Yield();
        });
    }

    [TestMethod]
    public async Task DisabledHiddenOrDetachedHover_ClearsWithoutWaitingForPointerMove()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            var buttons = Enumerable.Range(0, 3).Select(index => new PclOutlineButton
            {
                Text = $"Item {index}",
                Height = 40,
                Width = 180,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 8)
            }).ToArray();
            var panel = new StackPanel();
            foreach (var button in buttons)
            {
                panel.Children.Add(button);
            }

            var window = new Window { Width = 400, Height = 300, Content = panel };
            try
            {
                window.Show();
                Tick();
                Point PointFor(int index) =>
                    buttons[index].TranslatePoint(new Point(80, 20), window)!.Value;
                void AssertCleared(int index, string reason)
                {
                    Assert.IsFalse(PclHover.IsHovered(buttons[index]), reason);
                    Assert.IsFalse(((IPseudoClasses)buttons[index].Classes).Contains(":pointerover"), reason);
                }

                window.MouseMove(PointFor(0));
                Tick();
                Assert.IsTrue(PclHover.IsHovered(buttons[0]));
                buttons[0].IsEnabled = false;
                Tick();
                AssertCleared(0, "A disabled control must not retain hover state.");

                buttons[0].IsEnabled = true;
                Tick();
                window.MouseMove(PointFor(1));
                Tick();
                Assert.IsTrue(PclHover.IsHovered(buttons[1]));
                buttons[1].IsVisible = false;
                Tick();
                AssertCleared(1, "A hidden control must not retain hover state.");

                window.MouseMove(PointFor(2));
                Tick();
                Assert.IsTrue(PclHover.IsHovered(buttons[2]));
                panel.Children.Remove(buttons[2]);
                Tick();
                AssertCleared(2, "A detached control must not retain hover state.");
            }
            finally
            {
                window.Close();
            }

            await Task.Yield();
        });
    }

    [TestMethod]
    public async Task ChangingDataContextWithoutScrolling_ClearsFrozenHover()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            var button = new PclOutlineButton
            {
                Text = "Item",
                DataContext = new object(),
                Height = 40,
                Width = 180,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            var window = new Window { Width = 400, Height = 300, Content = button };
            try
            {
                window.Show();
                Tick();
                window.MouseMove(button.TranslatePoint(new Point(80, 20), window)!.Value);
                Tick();
                Assert.IsTrue(PclHover.IsHovered(button));

                button.DataContext = new object();
                Tick();
                Assert.IsFalse(PclHover.IsHovered(button),
                    "Replacing a hovered container's data context without scrolling must clear frozen hover.");
                Assert.IsFalse(((IPseudoClasses)button.Classes).Contains(":pointerover"));
            }
            finally
            {
                window.Close();
            }

            await Task.Yield();
        });
    }

}
