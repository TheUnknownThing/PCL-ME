using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Frontend.Avalonia.Desktop.Panes.Right;
using PCL.Frontend.Avalonia.Desktop.Panes.Right.Sections;
using PCL.Frontend.Avalonia.Workflows;
using PCL.UI.Controls;
using static PCL.Frontend.Avalonia.Test.FrontendDeferredContentTest;

namespace PCL.Frontend.Avalonia.Test;

[TestClass]
[DoNotParallelize]
public sealed class FrontendButtonLayoutTest
{
    [TestMethod]
    public async Task PclButton_WrapsLongLabelInsteadOfEllipsisWhenConstrained()
    {
        await RunOnUiThread(() =>
        {
            var button = new PclButton
            {
                Width = 120,
                Text = "A button label that is too long to fit on one line inside a constrained slot"
            };
            var window = new Window { Width = 400, Height = 300, Content = button };
            try
            {
                window.Show();
                Tick();
                var label = button.GetVisualDescendants().OfType<TextBlock>()
                    .Single(text => text.Name == "LabText");
                Assert.AreEqual(TextWrapping.Wrap, label.TextWrapping);
                Assert.AreEqual(TextTrimming.None, label.TextTrimming);
                Assert.IsTrue(label.Bounds.Height > 20,
                    $"The wrapped label must grow vertically instead of ellipsizing, got {label.Bounds.Height:0.##}.");
                Assert.IsTrue(button.Bounds.Height > 35,
                    $"The button must grow with its wrapped label, got {button.Bounds.Height:0.##}.");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [TestMethod]
    public async Task ActionRows_WrapWholeButtonsAndKeepFullLabels()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            await using var fixture = new FrontendProfileEditingTest.ProfileFixture();
            var i18n = (I18nService)FrontendProfileEditingTest.GetField(fixture.Launcher, "_i18n")!;
            i18n.SetLocale("en-US");
            var view = new InstanceOverviewAdvancedActionsSection { DataContext = fixture.Launcher };
            var window = new Window { Width = 480, Height = 700, Content = view };
            try
            {
                window.Show();
                Tick();
                view.UpdateLayout();
                var buttons = view.GetVisualDescendants().OfType<PclButton>().ToArray();
                Assert.AreEqual(7, buttons.Length);

                var export = buttons.Single(button => button.Text == "Export Launch Script");
                AssertNoLabelOverflow(export);
                Assert.IsTrue(export.Bounds.Width > 140,
                    $"A label wider than the minimum width must widen its whole button, got {export.Bounds.Width:0.##}.");
                Assert.AreEqual(0, export.GetVisualDescendants().OfType<TextBlock>()
                    .Count(text => text.Name == "LabText" && text.Bounds.Height > 20),
                    "The widened button must keep its label on one line.");

                var rows = buttons
                    .GroupBy(button => Math.Round(button.Bounds.Top, 1))
                    .ToArray();
                Assert.IsTrue(rows.Length >= 2,
                    "Buttons that do not fit on one row must wrap as whole buttons to the next line.");
                foreach (var button in buttons)
                {
                    AssertNoLabelOverflow(button);
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [TestMethod]
    public async Task FixedWidthActionViews_DoNotTruncateButtonLabels()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            await using var fixture = new FrontendProfileEditingTest.ProfileFixture();
            var i18n = (I18nService)FrontendProfileEditingTest.GetField(fixture.Launcher, "_i18n")!;
            i18n.SetLocale("en-US");
            UserControl[] views =
            [
                new SetupFeedbackRightPaneView { DataContext = fixture.Launcher },
                new SetupUpdateRightPaneView { DataContext = fixture.Launcher },
                new ToolsTestRightPaneView { DataContext = fixture.Launcher }
            ];
            foreach (var view in views)
            {
                var window = new Window { Width = 900, Height = 800, Content = view };
                try
                {
                    window.Show();
                    Tick();
                    view.UpdateLayout();
                    var visibleButtons = view.GetVisualDescendants().OfType<PclButton>()
                        .Where(button => button.IsEffectivelyVisible)
                        .ToArray();
                    Assert.IsTrue(visibleButtons.Length > 0, $"{view.GetType().Name} must expose action buttons.");
                    foreach (var button in visibleButtons)
                    {
                        AssertNoLabelOverflow(button);
                    }
                }
                finally
                {
                    window.Close();
                }
            }
        });
    }

    private static void AssertNoLabelOverflow(PclButton button)
    {
        var label = button.GetVisualDescendants().OfType<TextBlock>()
            .Single(text => text.Name == "LabText");
        Assert.AreEqual(TextWrapping.Wrap, label.TextWrapping, button.Text);
        Assert.AreEqual(TextTrimming.None, label.TextTrimming, button.Text);
        label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var naturalWidth = label.DesiredSize.Width - label.Margin.Left - label.Margin.Right;
        Assert.IsTrue(naturalWidth <= label.Bounds.Width + 0.5,
            $"Button '{button.Text}' clipped its label: needs {naturalWidth:0.##}px but has {label.Bounds.Width:0.##}px.");
    }
}
