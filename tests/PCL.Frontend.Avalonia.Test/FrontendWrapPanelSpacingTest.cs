using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Frontend.Avalonia.Desktop.Panes.Right;
using static PCL.Frontend.Avalonia.Test.FrontendDeferredContentTest;
using static PCL.Frontend.Avalonia.Test.FrontendProfileEditingTest;

namespace PCL.Frontend.Avalonia.Test;

[TestClass]
[DoNotParallelize]
public sealed class FrontendWrapPanelSpacingTest
{
    [TestMethod]
    public async Task SetupLogActions_WrappedRowsKeepVerticalSpacing()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            await using var fixture = new ProfileFixture();
            var view = new SetupLogRightPaneView { DataContext = fixture.Launcher };
            var window = new Window { Width = 560, Height = 500, Content = view };
            try
            {
                window.Show();
                Tick();
                view.UpdateLayout();
                var buttons = view.GetVisualDescendants().OfType<PclButton>().ToArray();
                Assert.AreEqual(4, buttons.Length);
                var rows = buttons
                    .GroupBy(button => Math.Round(button.Bounds.Top, 1))
                    .Select(group => (Top: group.Key, Bottom: group.Min(button => button.Bounds.Bottom)))
                    .OrderBy(row => row.Top)
                    .ToArray();

                Assert.IsTrue(rows.Length >= 2, "The test window must be narrow enough to wrap the action buttons.");
                Assert.IsTrue(rows[1].Top - rows[0].Bottom >= 9.5,
                    $"Wrapped action rows must keep their line spacing, got {rows[1].Top - rows[0].Bottom:0.##}px.");
            }
            finally
            {
                window.Close();
            }
        });
    }
}
