using System.Reflection;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Frontend.Avalonia.Desktop.Panes.Right;
using PCL.Frontend.Avalonia.ViewModels;
using static PCL.Frontend.Avalonia.E2E.DesktopFixture;

namespace PCL.Frontend.Avalonia.E2E;

[TestClass]
[DoNotParallelize]
public sealed class DownloadCatalogE2E
{
    [TestMethod]
    public Task InstallerCatalog_LongVersionListScrollsInsideFullPageHost() => Run(async () =>
    {
        await using var app = new DesktopFixture();
        await app.Start();
        await app.Session.NavigateAsync("Download/DownloadForge");
        await Wait(() => app.Window.GetVisualDescendants().OfType<DownloadCatalogRightPaneView>().Any(), "The installer catalog did not open.");
        var view = app.Window.GetVisualDescendants().OfType<DownloadCatalogRightPaneView>().Single();
        var section = SeedForgeVersionSection(app.Launcher, 120);
        SeedSecondSection(app.Launcher);
        PclCard? SectionCard() => view.GetVisualDescendants().OfType<PclCard>()
            .SingleOrDefault(card => ReferenceEquals(card.DataContext, section));
        await Wait(() => SectionCard() is { IsEffectivelyVisible: true }, "The seeded installer section did not appear.");
        await Click(app.Window, SectionCard()!.Find<Button>("HeaderButton")!);

        var expanded = view.FindControl<PclCard>("SectionExpandedHost")!;
        var scroller = view.FindControl<ScrollViewer>("SectionExpandedScroll")!;
        var outer = view.FindControl<ScrollViewer>("CatalogScrollViewer")!;
        var expandedList = view.FindControl<ItemsControl>("SectionExpandedList")!;
        await Wait(() => section.IsExpanded && expanded.IsVisible &&
                         expanded.GetVisualDescendants().OfType<PclListItem>().Any(),
            "Catalog versions did not appear in the full-page host.");
        await Settle();

        Assert.AreEqual(ScrollBarVisibility.Disabled, outer.VerticalScrollBarVisibility,
            "Drilling into a multi-section catalog must turn off outer page scrolling.");
        Assert.IsTrue(double.IsFinite(scroller.MaxHeight), "The expanded list must get a finite height bound.");
        Assert.IsTrue(scroller.Extent.Height > scroller.Viewport.Height * 2,
            $"The version list must scroll internally instead of stretching the card (extent {scroller.Extent.Height}, viewport {scroller.Viewport.Height}).");
        Assert.IsTrue(scroller.Viewport.Height <= scroller.MaxHeight + 0.5,
            $"The version list viewport must stay within its bound (was {scroller.Viewport.Height}, bound {scroller.MaxHeight}).");
        Assert.IsTrue(expanded.Bounds.Height <= view.Bounds.Height + 0.5,
            $"The expanded host must stay within the page (host {expanded.Bounds.Height}, page {view.Bounds.Height}).");
        Assert.IsTrue(scroller.GetVisualDescendants().OfType<PclListItem>().Count() < 80,
            "Long version lists must remain virtualized inside the bounded host.");
        Assert.AreEqual(section.Items.Count, expandedList.ItemCount);
        app.Screenshot("download-catalog-forge-expanded");

        scroller.ScrollToEnd();
        await Settle();
        var lastVersion = scroller.GetVisualDescendants().OfType<PclListItem>().Single(item => item.Title == "1.20.1 - 119");
        await Click(app.Window, lastVersion);

        await Click(app.Window, expanded.Find<Button>("HeaderButton")!);
        await Wait(() => !section.IsExpanded && !expanded.IsVisible &&
                        view.FindControl<ItemsControl>("SectionListHost")!.IsVisible,
            "The installer section did not collapse back to the catalog list.");
        await Wait(() => outer.VerticalScrollBarVisibility == ScrollBarVisibility.Auto,
            "Collapsing the expanded host must restore outer page scrolling.");
        app.Screenshot("download-catalog-forge-collapsed");
    });

    [TestMethod]
    public Task InstallerCatalog_SingleCategoryExpandsInlineAndScrollsWithOuterPage() => Run(async () =>
    {
        await using var app = new DesktopFixture();
        await app.Start();
        await app.Session.NavigateAsync("Download/DownloadForge");
        await Wait(() => app.Window.GetVisualDescendants().OfType<DownloadCatalogRightPaneView>().Any(), "The installer catalog did not open.");
        var view = app.Window.GetVisualDescendants().OfType<DownloadCatalogRightPaneView>().Single();
        var section = SeedForgeVersionSection(app.Launcher, 30);
        PclCard? SectionCard() => view.GetVisualDescendants().OfType<PclCard>()
            .SingleOrDefault(card => ReferenceEquals(card.DataContext, section));
        await Wait(() => SectionCard() is { IsEffectivelyVisible: true }, "The seeded installer section did not appear.");
        Assert.IsTrue(section.ExpandInPlace, "A single-category page must expand its category inline.");
        await Click(app.Window, SectionCard()!.Find<Button>("HeaderButton")!);
        await Wait(() => section.IsExpanded && SectionCard() is { IsChevronExpanded: true, Bounds.Height: > 600 },
            "The single installer category did not expand inline.");
        await Settle();

        var card = SectionCard()!;
        var scroller = card.GetVisualDescendants().OfType<ScrollViewer>()
            .Single(scroll => scroll.Content is ItemsControl { ItemCount: 30 });
        var outer = view.FindControl<ScrollViewer>("CatalogScrollViewer")!;
        var expanded = view.FindControl<PclCard>("SectionExpandedHost")!;
        Assert.AreEqual(double.PositiveInfinity, scroller.MaxHeight, 0.01);
        Assert.AreEqual(ScrollBarVisibility.Auto, outer.VerticalScrollBarVisibility,
            "Single-category pages must keep the outer page scroll.");
        Assert.IsFalse(expanded.IsVisible, "Single categories must not drill into the full-page host.");
        Assert.IsTrue(outer.Extent.Height > outer.Viewport.Height,
            $"The single category must extend the outer page (extent {outer.Extent.Height}, viewport {outer.Viewport.Height}).");
        app.Screenshot("download-catalog-single-category-inline");

        await Click(app.Window, card.Find<Button>("HeaderButton")!);
        await Wait(() => !section.IsExpanded && !card.IsChevronExpanded && card.Bounds.Height <= 45,
            "The inline installer section did not collapse back to its header height.");
    });

    private static DownloadCatalogSectionViewModel SeedForgeVersionSection(LauncherViewModel launcher, int count)
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        // Invalidate the in-flight network refresh so it cannot replace the synthetic section.
        var version = typeof(LauncherViewModel).GetField("_downloadCatalogRefreshVersion", flags)!;
        version.SetValue(launcher, (int)version.GetValue(launcher)! + 1);
        typeof(LauncherViewModel).GetMethod("SetDownloadCatalogLoading", flags)!
            .Invoke(launcher, [false]);
        var command = new ActionCommand(() => { });
        var section = new DownloadCatalogSectionViewModel(
            $"1.20.1 ({count})",
            Enumerable.Range(0, count).Select(index => new DownloadCatalogEntryViewModel(
                $"1.20.1 - {index}",
                $"47.2.{index}",
                string.Empty,
                "save_installer",
                command)).ToArray(),
            isCollapsible: true,
            isExpanded: false);
        launcher.DownloadCatalogSections.Clear();
        launcher.DownloadCatalogSections.Add(section);
        return section;
    }

    private static void SeedSecondSection(LauncherViewModel launcher)
    {
        var command = new ActionCommand(() => { });
        launcher.DownloadCatalogSections.Add(new DownloadCatalogSectionViewModel(
            "1.19.2 (2)",
            Enumerable.Range(0, 2).Select(index => new DownloadCatalogEntryViewModel(
                $"1.19.2 - {index}",
                $"47.2.{index}",
                string.Empty,
                "save_installer",
                command)).ToArray(),
            isCollapsible: true,
            isExpanded: false));
    }
}
