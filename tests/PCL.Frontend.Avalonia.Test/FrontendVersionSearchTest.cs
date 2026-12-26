using System.Reflection;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Frontend.Avalonia.ViewModels;
using PCL.Frontend.Avalonia.Desktop.Controls;
using PCL.Frontend.Avalonia.Desktop.Panes.Right;
using PCL.Frontend.Avalonia.Workflows;
using static PCL.Frontend.Avalonia.Test.FrontendProfileEditingTest;
using static PCL.Frontend.Avalonia.Test.FrontendDeferredContentTest;

namespace PCL.Frontend.Avalonia.Test;

[TestClass]
[DoNotParallelize]
public sealed class FrontendVersionSearchTest
{
    [TestMethod]
    public async Task AutomaticCatalog_SearchesAllGroupsAndClearsWithoutChangingTheSelection()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            await using var fixture = new ProfileFixture();
            var launcher = fixture.Launcher;
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            void Set(string name, object value) => typeof(LauncherViewModel).GetField(name, flags)!.SetValue(launcher, value);
            Set("_downloadInstallMinecraftCatalogVersion", (int)GetField(launcher, "_downloadInstallMinecraftCatalogVersion")! + 1);
            Set("_downloadInstallMinecraftCatalogLoaded", true);
            Set("_isDownloadInstallMinecraftCatalogLoading", false);
            FrontendInstallChoice[] choices =
            [
                CreateChoice("1.21", "release"),
                CreateChoice("1.8.9", "release"),
                CreateChoice("24w14a", "preview"),
                CreateChoice("b1.8.1", "legacy")
            ];
            Set("_downloadInstallMinecraftCatalogChoices", choices);
            var selection = GetField(launcher, "_downloadInstallMinecraftChoice");
            launcher.DownloadInstallMinecraftSearchQuery = " 1.8.9 ";
            Assert.AreEqual(1, launcher.DownloadInstallMinecraftSections.Count);
            Assert.AreEqual("1.8.9", launcher.DownloadInstallMinecraftSections[0].Choices.Single().Title);
            Assert.IsTrue(launcher.DownloadInstallMinecraftSections[0].IsExpanded);
            Assert.IsFalse(launcher.DownloadInstallMinecraftSections[0].CanCollapse);
            Assert.IsNull(launcher.DownloadInstallMinecraftSections[0].HeaderCommand);

            launcher.DownloadInstallMinecraftSearchQuery = "24W14A";
            Assert.AreEqual("24w14a", launcher.DownloadInstallMinecraftSections.Single().Choices.Single().Title);
            launcher.DownloadInstallMinecraftSearchQuery = "missing";
            Assert.IsTrue(launcher.ShowDownloadInstallMinecraftCatalogEmptyState);
            Assert.AreEqual(launcher.DownloadVersionSearchEmptyText, launcher.DownloadInstallMinecraftCatalogStatus);

            launcher.DownloadInstallMinecraftSearchQuery = string.Empty;
            Assert.IsTrue(launcher.DownloadInstallMinecraftSections.Count > 1);
            var legacy = launcher.DownloadInstallMinecraftSections.Single(section => section.Title.StartsWith("Legacy (", StringComparison.Ordinal));
            legacy.IsExpanded = true;
            Assert.AreEqual("b1.8.1", legacy.Choices.Single().Title);
            Assert.AreSame(selection, GetField(launcher, "_downloadInstallMinecraftChoice"));
        });
    }

    [TestMethod]
    public async Task AutomaticCatalog_RevisitingLoadedDataPreservesSectionsAndExpansion()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            await using var fixture = new ProfileFixture();
            var launcher = fixture.Launcher;
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(LauncherViewModel).GetField("_downloadInstallMinecraftCatalogLoaded", flags)!.SetValue(launcher, true);
            typeof(LauncherViewModel).GetField("_isDownloadInstallMinecraftCatalogLoading", flags)!.SetValue(launcher, false);
            typeof(LauncherViewModel).GetField("_downloadInstallMinecraftCatalogChoices", flags)!.SetValue(launcher,
                new[] { CreateChoice("1.21", "release"), CreateChoice("24w14a", "preview") });
            launcher.DownloadInstallMinecraftSearchQuery = "1.21";
            var originalSection = launcher.DownloadInstallMinecraftSections.Single();
            var originalChoice = originalSection.Choices.Single();
            originalSection.IsExpanded = false;

            typeof(LauncherViewModel).GetMethod("EnsureDownloadInstallMinecraftCatalogLoaded", flags)!
                .Invoke(launcher, [false]);

            Assert.AreSame(originalSection, launcher.DownloadInstallMinecraftSections.Single());
            Assert.AreSame(originalChoice, launcher.DownloadInstallMinecraftSections.Single().Choices.Single());
            Assert.IsFalse(originalSection.IsExpanded);
        });
    }

    [TestMethod]
    public async Task AutomaticCatalog_BuildsCollapsedGroupsOnExpansionAndCachesThem()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            await using var fixture = new ProfileFixture();
            var launcher = fixture.Launcher;
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var version = typeof(LauncherViewModel).GetField("_downloadInstallMinecraftCatalogVersion", flags)!;
            version.SetValue(launcher, (int)version.GetValue(launcher)! + 1);
            typeof(LauncherViewModel).GetField("_downloadInstallMinecraftCatalogLoaded", flags)!.SetValue(launcher, true);
            typeof(LauncherViewModel).GetField("_isDownloadInstallMinecraftCatalogLoading", flags)!.SetValue(launcher, false);
            var choices = Enumerable.Range(0, 400).Select(index => CreateChoice($"1.{index}", "release"))
                .Append(CreateChoice("24w14a", "preview")).ToArray();
            typeof(LauncherViewModel).GetField("_downloadInstallMinecraftCatalogChoices", flags)!.SetValue(launcher, choices);
            launcher.DownloadInstallMinecraftSearchQuery = "matched";

            // Replacing synthetic catalog data still requires the normal collection refresh.
            launcher.DownloadInstallMinecraftSearchQuery = string.Empty;
            var release = launcher.DownloadInstallMinecraftSections.Single(section => section.Title.StartsWith("Release (", StringComparison.Ordinal));
            var preview = launcher.DownloadInstallMinecraftSections.Single(section => section.Title.StartsWith("Preview (", StringComparison.Ordinal));
            Assert.AreEqual("Release (400)", release.Title);
            Assert.AreEqual(0, release.Choices.Count);
            Assert.AreEqual(0, preview.Choices.Count);
            Assert.AreEqual(1, launcher.DownloadInstallMinecraftSections.Sum(section => section.Choices.Count),
                "Only the visible latest-version entry needs a view model before a group is expanded.");

            release.HeaderCommand!.Execute(null);
            Assert.IsTrue(release.IsExpanded);
            Assert.AreEqual(400, release.Choices.Count);
            var materialized = release.Choices;
            Assert.AreEqual(0, preview.Choices.Count);
            release.HeaderCommand.Execute(null);
            release.HeaderCommand.Execute(null);

            Assert.AreSame(materialized, release.Choices, "Repeated expansion must reuse its materialized list.");
        });
    }

    [TestMethod]
    public void ManualCatalog_FiltersEntriesAndRestoresTheCollapsedState()
    {
        var first = CreateEntry("1.8.9", "Release");
        var snapshot = CreateEntry("24w14a", "Snapshot");
        var section = new DownloadCatalogSectionViewModel("Minecraft", [first, snapshot], isCollapsible: true, isExpanded: false);
        section.ApplySearch(" 24W14A ");
        Assert.IsTrue(section.IsSearchMatch);
        Assert.IsTrue(section.IsExpanded);
        Assert.IsFalse(section.CanCollapse);
        Assert.IsNull(section.HeaderCommand);
        Assert.AreSame(snapshot, section.Items.Single());
        section.ApplySearch("missing");
        Assert.IsFalse(section.IsSearchMatch);
        Assert.AreEqual(0, section.Items.Count);
        section.ApplySearch(" ");
        CollectionAssert.AreEqual(new[] { first, snapshot }, section.Items.ToArray());
        Assert.IsTrue(section.IsSearchMatch);
        Assert.IsFalse(section.IsExpanded);
        Assert.IsTrue(section.CanCollapse);
        var toggle = section.HeaderCommand;
        Assert.IsNotNull(toggle);
        Assert.AreSame(toggle, section.HeaderCommand, "The header command must be cached across reads.");
    }

    [TestMethod]
    public async Task ManualLoaderCatalog_FiltersMinecraftVersionGroupsWithoutFetchingThem()
    {
        var loads = 0;
        var pending = new TaskCompletionSource<IReadOnlyList<DownloadCatalogEntryViewModel>>();
        var section = new DownloadCatalogSectionViewModel("1.8.9", [], isCollapsible: true, isExpanded: false,
            loadEntriesAsync: _ => { loads++; return pending.Task; });
        section.ApplySearch("1.8.9");
        Assert.IsTrue(section.IsSearchMatch);
        Assert.AreEqual(0, loads);
        section.ApplySearch("1.20");
        Assert.IsFalse(section.IsSearchMatch);
        Assert.AreEqual(0, loads);

        section.ApplySearch("1.8.9");
        section.IsExpanded = true;
        Assert.AreEqual(1, loads);
        section.ApplySearch("missing");
        pending.SetResult([CreateEntry("11.15.1.2318", "Forge for 1.8.9")]);
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (section.IsLoading && DateTime.UtcNow < deadline) await Task.Delay(10);
        Assert.IsFalse(section.IsLoading);
        Assert.IsFalse(section.IsSearchMatch, "A late response must respect the latest search.");
        Assert.AreEqual(0, section.Items.Count);
        section.ApplySearch("11.15");
        Assert.IsTrue(section.IsSearchMatch);
        Assert.AreEqual(1, section.Items.Count);
        section.ApplySearch(string.Empty);
        Assert.AreEqual(1, loads, "Clearing the query must reuse the loaded entries.");
    }

    [TestMethod]
    public async Task ManualLoaderCatalog_ClickingAFilteredGroupLoadsItsVersions()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            await using var fixture = new ProfileFixture();
            var loads = 0;
            var section = new DownloadCatalogSectionViewModel("1.8.9", [], isCollapsible: true, isExpanded: false,
                loadEntriesAsync: _ =>
                {
                    loads++;
                    return Task.FromResult<IReadOnlyList<DownloadCatalogEntryViewModel>>([CreateEntry("11.15.1.2318", "Forge for 1.8.9")]);
                });
            fixture.Launcher.DownloadCatalogSections.Add(section);
            fixture.Launcher.DownloadCatalogSearchQuery = "1.8.9";
            var view = new DownloadCatalogRightPaneView { DataContext = fixture.Launcher };
            var window = new Window { Width = 700, Height = 450, Content = view };
            try
            {
                window.Show();
                Tick();
                var card = view.GetVisualDescendants().OfType<PclCard>().Single(item => ReferenceEquals(item.DataContext, section));
                Assert.AreEqual(0, loads);
                Assert.IsTrue(card.ShowChevron, "Unloaded groups still need an action to load their versions.");
                card.FindControl<Button>("HeaderButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Tick();
                await Task.Yield();
                Assert.AreEqual(1, loads, "The card's expansion must reach the section view model.");
                Assert.IsTrue(section.IsExpanded);
                Assert.IsFalse(card.ShowChevron, "Loaded search results must have a static header.");
                Assert.IsNull(card.HeaderCommand, "Loaded search results must not expose a toggle command.");
                Assert.IsFalse(card.FindControl<Button>("HeaderButton")!.IsHitTestVisible,
                    "Loaded search results must not react to header clicks.");
                card.FindControl<Button>("HeaderButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Tick();
                Assert.IsTrue(section.IsExpanded, "Clicking a static search-result card must not toggle it.");
                Assert.AreEqual("11.15.1.2318", section.Items.Single().Title);
                fixture.Launcher.DownloadCatalogSearchQuery = "missing";
                Tick();
                Assert.IsFalse(card.IsVisible);
                Assert.IsTrue(fixture.Launcher.ShowDownloadCatalogSearchEmpty);
                fixture.Launcher.DownloadCatalogSearchQuery = string.Empty;
                Tick();
                Assert.IsTrue(card.IsVisible);
                Assert.IsFalse(card.IsChevronExpanded);
                Assert.IsTrue(card.ShowChevron);
                Assert.IsNotNull(card.HeaderCommand);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [TestMethod]
    public async Task LoaderCatalog_SingleCategoryExpandsInlineAndScrollsWithThePage()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            await using var fixture = new ProfileFixture();
            var launcher = fixture.Launcher;
            PrepareCatalogContent(launcher);

            var section = new DownloadCatalogSectionViewModel(
                "Fabric",
                Enumerable.Range(0, 20).Select(index => CreateEntry($"Fabric ${index}", "Stable")).ToArray(),
                isCollapsible: false,
                isExpanded: true);
            launcher.DownloadCatalogSections.Add(section);

            var view = new DownloadCatalogRightPaneView { DataContext = launcher };
            var window = new Window { Width = 700, Height = 450, Content = view };
            try
            {
                window.Show();
                Tick();
                var outer = view.FindControl<ScrollViewer>("CatalogScrollViewer")!;
                var expanded = view.FindControl<PclCard>("SectionExpandedHost")!;
                var card = view.GetVisualDescendants().OfType<PclCard>()
                    .Single(item => ReferenceEquals(item.DataContext, section));
                var inlineScroll = card.GetVisualDescendants().OfType<ScrollViewer>().Single();

                Assert.IsTrue(section.ExpandInPlace, "A single-category page must expand its category inline.");
                Assert.AreEqual(double.PositiveInfinity, section.ScrollMaxHeight);
                Assert.AreEqual(double.PositiveInfinity, inlineScroll.MaxHeight,
                    "The category card must not scroll internally on a single-category page.");
                Assert.AreEqual(ScrollBarVisibility.Auto, outer.VerticalScrollBarVisibility,
                    "The outer catalog page owns scrolling on a single-category page.");
                Assert.IsFalse(expanded.IsVisible, "A single category must not drill into the full-page host.");
                Assert.IsTrue(outer.Extent.Height > outer.Viewport.Height,
                    "The single category must extend the outer page instead of scrolling inside the card.");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [TestMethod]
    public async Task LoaderCatalog_SmallGroupExpandsInPlaceWithoutDrillingIn()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            await using var fixture = new ProfileFixture();
            var launcher = fixture.Launcher;
            PrepareCatalogContent(launcher);

            var small = new DownloadCatalogSectionViewModel(
                "1.12.2 (4)",
                Enumerable.Range(0, 4).Select(index => CreateEntry($"LiteLoader ${index}", "Stable")).ToArray(),
                isCollapsible: true,
                isExpanded: false);
            var five = new DownloadCatalogSectionViewModel(
                "1.20.1 (5)",
                Enumerable.Range(0, 5).Select(index => CreateEntry($"Group ${index}", "Stable")).ToArray(),
                isCollapsible: true,
                isExpanded: false);
            var large = new DownloadCatalogSectionViewModel(
                "1.19.2 (8)",
                Enumerable.Range(0, 8).Select(index => CreateEntry($"Other ${index}", "Stable")).ToArray(),
                isCollapsible: true,
                isExpanded: false);
            launcher.DownloadCatalogSections.Add(small);
            launcher.DownloadCatalogSections.Add(five);
            launcher.DownloadCatalogSections.Add(large);

            var view = new DownloadCatalogRightPaneView { DataContext = launcher };
            var window = new Window { Width = 700, Height = 450, Content = view };
            try
            {
                window.Show();
                Tick();
                var outer = view.FindControl<ScrollViewer>("CatalogScrollViewer")!;
                var expanded = view.FindControl<PclCard>("SectionExpandedHost")!;
                var sectionList = view.FindControl<ItemsControl>("SectionListHost")!;
                var groupCard = view.GetVisualDescendants().OfType<PclCard>()
                    .Single(item => ReferenceEquals(item.DataContext, small));

                Assert.IsTrue(small.ExpandInPlace, "Fewer than five entries must expand inside their own card.");
                Assert.IsFalse(five.ExpandInPlace, "Five entries is not fewer than five and must drill in.");
                Assert.IsFalse(large.ExpandInPlace);
                Assert.AreEqual(double.PositiveInfinity, small.ScrollMaxHeight);
                Assert.AreEqual(420d, five.ScrollMaxHeight);

                ClickHeader(groupCard);
                Assert.IsTrue(small.IsExpanded);
                Assert.IsTrue(groupCard.IsChevronExpanded);
                await Advance(150);

                Assert.IsTrue(groupCard.IsVisible);
                Assert.IsTrue(sectionList.IsVisible);
                Assert.IsFalse(expanded.IsVisible, "Small groups must never open the full-page host.");
                Assert.AreEqual(ScrollBarVisibility.Auto, outer.VerticalScrollBarVisibility,
                    "In-place expansion must keep the outer page scroll.");

                ClickHeader(groupCard);
                Assert.IsFalse(small.IsExpanded);
                Assert.IsFalse(groupCard.IsChevronExpanded);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [TestMethod]
    public async Task LoaderCatalog_ExpandingGroupFoldsPreviouslyExpandedGroup()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            await using var fixture = new ProfileFixture();
            var launcher = fixture.Launcher;
            PrepareCatalogContent(launcher);

            var first = new DownloadCatalogSectionViewModel(
                "1.12.2 (4)",
                Enumerable.Range(0, 4).Select(index => CreateEntry($"LiteLoader {index}", "Stable")).ToArray(),
                isCollapsible: true,
                isExpanded: false);
            var second = new DownloadCatalogSectionViewModel(
                "1.7.10 (3)",
                Enumerable.Range(0, 3).Select(index => CreateEntry($"LiteLoader Legacy {index}", "Stable")).ToArray(),
                isCollapsible: true,
                isExpanded: false);
            var staticSection = new DownloadCatalogSectionViewModel(
                "Pinned",
                [CreateEntry("Pinned entry", "Static")],
                isCollapsible: false,
                isExpanded: true);
            launcher.DownloadCatalogSections.Add(first);
            launcher.DownloadCatalogSections.Add(second);
            launcher.DownloadCatalogSections.Add(staticSection);

            var view = new DownloadCatalogRightPaneView { DataContext = launcher };
            var window = new Window { Width = 700, Height = 450, Content = view };
            try
            {
                window.Show();
                Tick();
                var sectionList = view.FindControl<ItemsControl>("SectionListHost")!;
                var revealDeadline = DateTime.UtcNow.AddSeconds(3);
                while (!sectionList.IsVisible && DateTime.UtcNow < revealDeadline)
                {
                    Tick();
                    await Task.Delay(16);
                }

                PclCard CardFor(DownloadCatalogSectionViewModel section) => view.GetVisualDescendants().OfType<PclCard>()
                    .Single(card => ReferenceEquals(card.DataContext, section));
                var firstCard = CardFor(first);
                var secondCard = CardFor(second);

                ClickHeader(firstCard);
                await Advance(150);
                Assert.IsTrue(first.IsExpanded);
                Assert.IsTrue(firstCard.IsChevronExpanded);

                ClickHeader(secondCard);
                await Advance(150);
                Assert.IsTrue(second.IsExpanded, "The newly expanded group must stay open.");
                Assert.IsTrue(secondCard.IsChevronExpanded);
                Assert.IsFalse(first.IsExpanded, "Expanding another loader category must fold the previous one.");
                Assert.IsFalse(firstCard.IsChevronExpanded);
                Assert.IsTrue(staticSection.IsExpanded, "Non-collapsible sections must not be folded.");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [TestMethod]
    public async Task LoaderCatalog_SearchDoesNotClobberPreSearchExpandedGroup()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            await using var fixture = new ProfileFixture();
            var launcher = fixture.Launcher;
            PrepareCatalogContent(launcher);

            var first = new DownloadCatalogSectionViewModel(
                "1.12.2",
                [CreateEntry("Matching first entry", "Stable")],
                isCollapsible: true,
                isExpanded: false);
            var second = new DownloadCatalogSectionViewModel(
                "1.7.10",
                [CreateEntry("Matching second entry", "Stable")],
                isCollapsible: true,
                isExpanded: false);
            launcher.DownloadCatalogSections.Add(first);
            launcher.DownloadCatalogSections.Add(second);

            var view = new DownloadCatalogRightPaneView { DataContext = launcher };
            var window = new Window { Width = 700, Height = 450, Content = view };
            try
            {
                window.Show();
                Tick();
                var sectionList = view.FindControl<ItemsControl>("SectionListHost")!;
                var revealDeadline = DateTime.UtcNow.AddSeconds(3);
                while (!sectionList.IsVisible && DateTime.UtcNow < revealDeadline)
                {
                    Tick();
                    await Task.Delay(16);
                }

                PclCard CardFor(DownloadCatalogSectionViewModel section) => view.GetVisualDescendants().OfType<PclCard>()
                    .Single(card => ReferenceEquals(card.DataContext, section));

                ClickHeader(CardFor(second));
                await Advance(150);
                Assert.IsTrue(second.IsExpanded);
                Assert.IsFalse(first.IsExpanded);

                launcher.DownloadCatalogSearchQuery = "Matching";
                Tick();
                Assert.IsTrue(first.IsExpanded, "Search matches must expand together.");
                Assert.IsTrue(second.IsExpanded, "Search must not fold another matching group through the accordion.");
                Assert.IsFalse(first.CanCollapse);
                Assert.IsFalse(second.CanCollapse);

                launcher.DownloadCatalogSearchQuery = string.Empty;
                Tick();
                Assert.IsFalse(first.IsExpanded, "Clearing search must restore the originally collapsed group.");
                Assert.IsTrue(second.IsExpanded,
                    "Clearing search must restore the group that was expanded before searching, even when listed later.");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [TestMethod]
    public async Task LoaderCatalog_DrillInHidesTheSectionListBeforeTheDescriptionCard()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            await using var fixture = new ProfileFixture();
            var launcher = fixture.Launcher;
            PrepareCatalogContent(launcher);

            var section = new DownloadCatalogSectionViewModel(
                "1.20.1",
                Enumerable.Range(0, 40).Select(index => CreateEntry($"Forge ${index}", "Recommended")).ToArray(),
                isCollapsible: true,
                isExpanded: false);
            launcher.DownloadCatalogSections.Add(section);
            launcher.DownloadCatalogSections.Add(new DownloadCatalogSectionViewModel(
                "Other", [CreateEntry("Other", "Stable")], isCollapsible: true, isExpanded: false));

            var view = new DownloadCatalogRightPaneView { DataContext = launcher };
            var window = new Window { Width = 700, Height = 450, Content = view };
            try
            {
                window.Show();
                Tick();
                var sectionList = view.FindControl<ItemsControl>("SectionListHost")!;
                var contentHost = view.FindControl<StackPanel>("ContentHost")!;
                var expanded = view.FindControl<PclCard>("SectionExpandedHost")!;
                var revealDeadline = DateTime.UtcNow.AddSeconds(3);
                while ((!sectionList.IsVisible || !contentHost.IsVisible) && DateTime.UtcNow < revealDeadline)
                {
                    Tick();
                    await Task.Delay(16);
                }

                Assert.IsTrue(sectionList.IsVisible);
                Assert.IsTrue(contentHost.IsVisible);
                Assert.IsFalse(expanded.IsVisible);
                var transitions = new List<string>();
                sectionList.PropertyChanged += (_, change) =>
                {
                    if (change.Property == Visual.IsVisibleProperty && !change.GetNewValue<bool>())
                    {
                        transitions.Add("list-hidden");
                    }
                };
                contentHost.PropertyChanged += (_, change) =>
                {
                    if (change.Property == Visual.IsVisibleProperty && !change.GetNewValue<bool>())
                    {
                        transitions.Add("description-hidden");
                    }
                };
                expanded.PropertyChanged += (_, change) =>
                {
                    if (change.Property == Visual.IsVisibleProperty && change.GetNewValue<bool>())
                    {
                        transitions.Add("expanded-shown");
                    }
                };

                var groupCard = view.GetVisualDescendants().OfType<PclCard>()
                    .Single(item => ReferenceEquals(item.DataContext, section));
                ClickHeader(groupCard);
                var expandDeadline = DateTime.UtcNow.AddSeconds(3);
                while (!expanded.IsVisible && DateTime.UtcNow < expandDeadline)
                {
                    Tick();
                    await Task.Delay(16);
                }

                Assert.IsTrue(expanded.IsVisible);
                CollectionAssert.AreEqual(
                    new[] { "list-hidden", "description-hidden", "expanded-shown" },
                    transitions,
                    "Drilling in must animate out the category list before the description card to avoid a flash.");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [TestMethod]
    public async Task LoaderCatalog_CollapsibleGroupDrillsIntoTheFullPageHost()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            await using var fixture = new ProfileFixture();
            var launcher = fixture.Launcher;
            // Stop an in-flight catalog fetch from replacing the synthetic section.
            typeof(LauncherViewModel).GetField("_downloadCatalogRefreshVersion", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(launcher, (int)GetField(launcher, "_downloadCatalogRefreshVersion")! + 1);
            typeof(LauncherViewModel).GetField("_isDownloadCatalogLoading", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(launcher, false);
            var raiseProperty = typeof(ViewModelBase).GetMethod("RaisePropertyChanged", BindingFlags.Instance | BindingFlags.NonPublic)!;
            foreach (var property in new[] { nameof(LauncherViewModel.ShowDownloadCatalogLoadingCard), nameof(LauncherViewModel.ShowDownloadCatalogContent) })
            {
                raiseProperty.Invoke(launcher, [property]);
            }

            var section = new DownloadCatalogSectionViewModel(
                "1.20.1",
                Enumerable.Range(0, 40).Select(index => CreateEntry($"Forge ${index}", "Recommended")).ToArray(),
                isCollapsible: true,
                isExpanded: false);
            launcher.DownloadCatalogSections.Add(section);
            launcher.DownloadCatalogSections.Add(new DownloadCatalogSectionViewModel(
                "Other", [CreateEntry("Other", "Stable")], isCollapsible: true, isExpanded: false));

            var view = new DownloadCatalogRightPaneView { DataContext = launcher };
            var window = new Window { Width = 700, Height = 450, Content = view };
            try
            {
                window.Show();
                Tick();
                var groupCard = view.GetVisualDescendants().OfType<PclCard>()
                    .Single(card => ReferenceEquals(card.DataContext, section));
                var expanded = view.FindControl<PclCard>("SectionExpandedHost")!;
                var expandedContent = view.FindControl<Grid>("SectionExpandedContent")!;
                var expandedScroll = view.FindControl<ScrollViewer>("SectionExpandedScroll")!;
                var catalogExtras = view.FindControl<Control>("CatalogExtrasHost")!;
                var outer = view.FindControl<ScrollViewer>("CatalogScrollViewer")!;
                var sectionList = view.FindControl<ItemsControl>("SectionListHost")!;

                // Wait for the section list reveal to complete before interacting.
                var revealDeadline = DateTime.UtcNow.AddSeconds(3);
                while (!sectionList.IsVisible && DateTime.UtcNow < revealDeadline)
                {
                    Tick();
                    await Task.Delay(16);
                }

                Assert.IsTrue(groupCard.IsVisible);
                Assert.IsTrue(sectionList.IsVisible);
                Assert.IsTrue(catalogExtras.IsVisible, "Catalog extension extras must be visible on the normal catalog page.");
                Assert.IsFalse(expanded.IsVisible);
                Assert.AreEqual(ScrollBarVisibility.Auto, outer.VerticalScrollBarVisibility);

                groupCard.FindControl<Button>("HeaderButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var deadline = DateTime.UtcNow.AddSeconds(3);
                while (!expanded.IsVisible && DateTime.UtcNow < deadline)
                {
                    Tick();
                    await Task.Delay(16);
                }

                Assert.IsTrue(section.IsExpanded);
                Assert.IsTrue(expanded.IsVisible, "Expanding a collapsible group must drill into the full-page host.");
                Assert.IsFalse(sectionList.IsVisible, "The compact section list must be hidden while the group is expanded.");
                Assert.IsFalse(catalogExtras.IsVisible, "Catalog extension extras must stay out of the full-page fill row.");
                Assert.AreEqual(ScrollBarVisibility.Disabled, outer.VerticalScrollBarVisibility, "The outer page scroll must be disabled in fill mode.");
                Assert.AreEqual(section.Title, expanded.Header);
                Assert.AreSame(section, expandedContent.DataContext, "The expanded host content must bind to the drilled-in section.");
                var list = view.FindControl<ItemsControl>("SectionExpandedList")!;
                Assert.AreEqual(section.Items.Count, list.Items.Count);

                var boundDeadline = DateTime.UtcNow.AddSeconds(3);
                while ((!double.IsFinite(expandedScroll.MaxHeight)
                        || expandedScroll.Extent.Height <= expandedScroll.Viewport.Height)
                       && DateTime.UtcNow < boundDeadline)
                {
                    Tick();
                    await Task.Delay(16);
                }

                Assert.IsTrue(double.IsFinite(expandedScroll.MaxHeight),
                    "The expanded list must get a finite height bound after the category list and description hide.");
                var fillRowHeight = view.FindControl<Grid>("CatalogPageGrid")!.RowDefinitions[4].ActualHeight;
                Assert.AreEqual(Math.Max(120d, fillRowHeight - 52d), expandedScroll.MaxHeight, 0.5,
                    "The expanded list bound must account for the card header (40) and bottom padding (12).");
                Assert.IsTrue(expandedScroll.Viewport.Height <= expandedScroll.MaxHeight + 0.5,
                    "The expanded list viewport must stay within its bound.");
                Assert.IsTrue(expandedScroll.Extent.Height > expandedScroll.Viewport.Height,
                    "A long expanded list must scroll internally inside the full-page host.");

                // The expanded host's chevron collapses the group back to the list. The
                // section list is re-shown after the expanded host's exit animation, so
                // wait for it to become visible.
                expanded.FindControl<Button>("HeaderButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var collapseDeadline = DateTime.UtcNow.AddSeconds(3);
                while (sectionList.IsVisible != true && DateTime.UtcNow < collapseDeadline)
                {
                    Tick();
                    if (expanded.IsVisible)
                    {
                        Assert.AreEqual(ScrollBarVisibility.Disabled, outer.VerticalScrollBarVisibility,
                            "The expanded host must stay in fill mode while fading out.");
                        Assert.IsFalse(catalogExtras.IsVisible,
                            "Catalog extras must wait for the expanded host to finish its exit animation.");
                    }

                    await Task.Delay(16);
                }

                Assert.IsFalse(section.IsExpanded);
                Assert.IsFalse(expanded.IsVisible);
                Assert.IsTrue(catalogExtras.IsVisible, "Catalog extension extras must return after collapsing back to the list.");
                Assert.IsTrue(sectionList.IsVisible, "Collapsing must restore the compact section list.");
                Assert.AreEqual(ScrollBarVisibility.Auto, outer.VerticalScrollBarVisibility);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [TestMethod]
    public async Task LoaderCatalog_ReturningFromDrillInRestoresTheExpandedCategoryPosition()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            await using var fixture = new ProfileFixture();
            var launcher = fixture.Launcher;
            PrepareCatalogContent(launcher);

            var sections = new List<DownloadCatalogSectionViewModel>();
            for (var index = 0; index < 12; index++)
            {
                var count = index == 4 ? 4 : 8;
                var section = new DownloadCatalogSectionViewModel(
                    $"1.{index}.1 ({count})",
                    Enumerable.Range(0, count).Select(item => CreateEntry($"Version {index}-{item}", "Stable")).ToArray(),
                    isCollapsible: true,
                    isExpanded: false);
                sections.Add(section);
                launcher.DownloadCatalogSections.Add(section);
            }

            var small = sections[4];
            var target = sections[9];
            var view = new DownloadCatalogRightPaneView { DataContext = launcher };
            var window = new Window { Width = 700, Height = 450, Content = view };
            try
            {
                window.Show();
                Tick();
                var sectionList = view.FindControl<ItemsControl>("SectionListHost")!;
                var expanded = view.FindControl<PclCard>("SectionExpandedHost")!;
                var outer = view.FindControl<ScrollViewer>("CatalogScrollViewer")!;
                var revealDeadline = DateTime.UtcNow.AddSeconds(3);
                while (!sectionList.IsVisible && DateTime.UtcNow < revealDeadline)
                {
                    Tick();
                    await Task.Delay(16);
                }

                PclCard CardFor(DownloadCatalogSectionViewModel section) => view.GetVisualDescendants().OfType<PclCard>()
                    .Single(card => ReferenceEquals(card.DataContext, section));

                ClickHeader(CardFor(small));
                await Advance(350);
                Assert.IsTrue(small.IsExpanded);
                Assert.IsTrue(CardFor(small).IsChevronExpanded);

                outer.UpdateLayout();
                var targetCard = CardFor(target);
                var targetTop = targetCard.TranslatePoint(default, outer)!.Value.Y;
                outer.Offset = new Vector(0, outer.Offset.Y + targetTop - 90);
                Tick();
                await Advance(50);
                targetTop = CardFor(target).TranslatePoint(default, outer)!.Value.Y;
                var savedOffset = outer.Offset.Y;
                Assert.IsTrue(savedOffset > 0, "The target category must be scrolled into the page before drilling in.");

                ClickHeader(CardFor(target));
                var expandDeadline = DateTime.UtcNow.AddSeconds(3);
                while (!expanded.IsVisible && DateTime.UtcNow < expandDeadline)
                {
                    Tick();
                    await Task.Delay(16);
                }

                Assert.IsTrue(expanded.IsVisible);
                Assert.IsFalse(small.IsExpanded, "Drilling into another category must fold the inline sibling.");

                ClickHeader(expanded);
                var collapseDeadline = DateTime.UtcNow.AddSeconds(3);
                while (!sectionList.IsVisible && DateTime.UtcNow < collapseDeadline)
                {
                    Tick();
                    await Task.Delay(16);
                }

                Tick();
                Assert.IsFalse(expanded.IsVisible);
                Assert.IsTrue(sectionList.IsVisible);
                Assert.IsTrue(outer.Offset.Y > 0, "Returning from drill-in must not scroll the category list back to the top.");
                var restoredTop = CardFor(target).TranslatePoint(default, outer)!.Value.Y;
                Assert.AreEqual(targetTop, restoredTop, 1.5,
                    "Returning from drill-in must restore the expanded category to the same viewport position.");
                Assert.IsTrue(outer.Offset.Y < savedOffset - 20,
                    "The restored offset must account for the inline sibling that folded when drilling in.");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [TestMethod]
    [DataRow(4, true)]
    [DataRow(5, false)]
    public async Task LoaderCatalog_UnloadedGroupLoadsInlineOnCategoryPageBeforeChoosingExpansionMode(int itemCount, bool staysInline)
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            await using var fixture = new ProfileFixture();
            var launcher = fixture.Launcher;
            PrepareCatalogContent(launcher);

            var pending = new TaskCompletionSource<IReadOnlyList<DownloadCatalogEntryViewModel>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var section = new DownloadCatalogSectionViewModel(
                "1.20.1",
                [],
                isCollapsible: true,
                isExpanded: false,
                loadEntriesAsync: _ => pending.Task);
            launcher.DownloadCatalogSections.Add(section);
            launcher.DownloadCatalogSections.Add(new DownloadCatalogSectionViewModel(
                "Other", [CreateEntry("Other", "Stable")], isCollapsible: true, isExpanded: false));

            var view = new DownloadCatalogRightPaneView { DataContext = launcher };
            var window = new Window { Width = 700, Height = 450, Content = view };
            try
            {
                window.Show();
                Tick();
                var sectionList = view.FindControl<ItemsControl>("SectionListHost")!;
                var expanded = view.FindControl<PclCard>("SectionExpandedHost")!;
                var expandedLoading = view.FindControl<PclLoading>("SectionExpandedLoading")!;
                var expandedList = view.FindControl<ItemsControl>("SectionExpandedList")!;
                var outer = view.FindControl<ScrollViewer>("CatalogScrollViewer")!;
                var groupCard = view.GetVisualDescendants().OfType<PclCard>()
                    .Single(card => ReferenceEquals(card.DataContext, section));
                var revealDeadline = DateTime.UtcNow.AddSeconds(3);
                while (!sectionList.IsVisible && DateTime.UtcNow < revealDeadline)
                {
                    Tick();
                    await Task.Delay(16);
                }

                Assert.IsTrue(section.ExpandInPlace, "An unloaded group should expand on the category page while its count is unknown.");
                ClickHeader(groupCard);
                await Advance(150);
                var cardLoading = groupCard.GetVisualDescendants().OfType<PclLoading>().Single();
                var cardItems = (ItemsControl)groupCard.GetVisualDescendants().OfType<ScrollViewer>().Single().Content!;

                Assert.IsTrue(section.IsLoading);
                Assert.IsTrue(groupCard.IsChevronExpanded, "The category card should expand inline while loading.");
                Assert.IsTrue(cardLoading.IsVisible, "The inline card must show the loading indicator.");
                Assert.AreEqual(section.LoadingText, cardLoading.Text);
                Assert.IsFalse(cardItems.IsVisible, "The inline item list must stay hidden while loading.");
                Assert.IsTrue(sectionList.IsVisible, "Loading must stay on the category page.");
                Assert.IsFalse(expanded.IsVisible, "An unloaded group must not open the full-page host before its count is known.");
                Assert.AreEqual(ScrollBarVisibility.Auto, outer.VerticalScrollBarVisibility);

                pending.SetResult(Enumerable.Range(0, itemCount)
                    .Select(index => CreateEntry($"Version {index}", "Stable")).ToArray());
                var loadDeadline = DateTime.UtcNow.AddSeconds(3);
                while ((section.IsLoading || section.Items.Count != itemCount) && DateTime.UtcNow < loadDeadline)
                {
                    Tick();
                    await Task.Delay(16);
                }

                Assert.IsFalse(section.IsLoading);
                Assert.IsTrue(section.HasLoadedItems);
                Assert.AreEqual(itemCount, section.TotalItemCount);
                Assert.AreEqual(itemCount, section.Items.Count);
                Assert.IsFalse(cardLoading.IsVisible);
                Assert.IsTrue(cardItems.IsVisible);

                if (staysInline)
                {
                    await Advance(150);
                    Assert.IsTrue(section.ExpandInPlace);
                    Assert.IsTrue(groupCard.IsChevronExpanded, "Loaded small groups should stay expanded inline.");
                    Assert.IsTrue(sectionList.IsVisible);
                    Assert.IsFalse(expanded.IsVisible, "Loaded small groups must not drill into the full-page host.");
                    Assert.AreEqual(ScrollBarVisibility.Auto, outer.VerticalScrollBarVisibility);
                }
                else
                {
                    var drillDeadline = DateTime.UtcNow.AddSeconds(3);
                    while (!expanded.IsVisible && DateTime.UtcNow < drillDeadline)
                    {
                        Tick();
                        await Task.Delay(16);
                    }

                    Assert.IsFalse(section.ExpandInPlace);
                    Assert.IsTrue(expanded.IsVisible, "Loaded groups with five or more entries should drill into the full-page host.");
                    Assert.IsFalse(sectionList.IsVisible);
                    Assert.IsFalse(expandedLoading.IsVisible,
                        "The full-page host must not flash the loading indicator after the inline fetch finishes.");
                    Assert.AreEqual(itemCount, expandedList.ItemCount);
                    Assert.AreEqual(ScrollBarVisibility.Disabled, outer.VerticalScrollBarVisibility);
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [TestMethod]
    public async Task LoaderCatalog_DrilledInGroupLeavesFullPageHostWhenSearchNoLongerMatches()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            await using var fixture = new ProfileFixture();
            var launcher = fixture.Launcher;
            PrepareCatalogContent(launcher);

            var section = new DownloadCatalogSectionViewModel(
                "1.20.1",
                Enumerable.Range(0, 8).Select(index => CreateEntry($"Forge {index}", "Recommended")).ToArray(),
                isCollapsible: true,
                isExpanded: false);
            launcher.DownloadCatalogSections.Add(section);
            launcher.DownloadCatalogSections.Add(new DownloadCatalogSectionViewModel(
                "Other", [CreateEntry("Other", "Stable")], isCollapsible: true, isExpanded: false));

            var view = new DownloadCatalogRightPaneView { DataContext = launcher };
            var window = new Window { Width = 700, Height = 450, Content = view };
            try
            {
                window.Show();
                Tick();
                var sectionList = view.FindControl<ItemsControl>("SectionListHost")!;
                var expanded = view.FindControl<PclCard>("SectionExpandedHost")!;
                var outer = view.FindControl<ScrollViewer>("CatalogScrollViewer")!;
                var revealDeadline = DateTime.UtcNow.AddSeconds(3);
                while (!sectionList.IsVisible && DateTime.UtcNow < revealDeadline)
                {
                    Tick();
                    await Task.Delay(16);
                }

                var groupCard = view.GetVisualDescendants().OfType<PclCard>()
                    .Single(card => ReferenceEquals(card.DataContext, section));
                ClickHeader(groupCard);
                var expandDeadline = DateTime.UtcNow.AddSeconds(3);
                while (!expanded.IsVisible && DateTime.UtcNow < expandDeadline)
                {
                    Tick();
                    await Task.Delay(16);
                }

                Assert.IsTrue(expanded.IsVisible);
                launcher.DownloadCatalogSearchQuery = "Other";
                var leaveDeadline = DateTime.UtcNow.AddSeconds(3);
                while ((expanded.IsVisible || !sectionList.IsVisible) && DateTime.UtcNow < leaveDeadline)
                {
                    Tick();
                    await Task.Delay(16);
                }

                Assert.IsFalse(section.IsSearchMatch);
                Assert.IsFalse(expanded.IsVisible, "A drilled-in group must leave the full-page host when it no longer matches the search.");
                Assert.IsTrue(sectionList.IsVisible);
                Assert.AreEqual(ScrollBarVisibility.Auto, outer.VerticalScrollBarVisibility);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [TestMethod]
    public async Task LoaderCatalog_LoadingHidesSectionListAndExtrasAndRestoresThem()
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            await using var fixture = new ProfileFixture();
            var launcher = fixture.Launcher;
            PrepareCatalogContent(launcher);

            launcher.DownloadCatalogSections.Add(new DownloadCatalogSectionViewModel(
                "1.20.1",
                [CreateEntry("Forge 1", "Recommended")],
                isCollapsible: true,
                isExpanded: false));

            var view = new DownloadCatalogRightPaneView { DataContext = launcher };
            var window = new Window { Width = 700, Height = 450, Content = view };
            try
            {
                window.Show();
                Tick();
                var sectionList = view.FindControl<ItemsControl>("SectionListHost")!;
                var catalogExtras = view.FindControl<Control>("CatalogExtrasHost")!;
                var revealDeadline = DateTime.UtcNow.AddSeconds(3);
                while ((!sectionList.IsVisible || !catalogExtras.IsVisible) && DateTime.UtcNow < revealDeadline)
                {
                    Tick();
                    await Task.Delay(16);
                }

                Assert.IsTrue(sectionList.IsVisible);
                Assert.IsTrue(catalogExtras.IsVisible);

                var setLoading = typeof(LauncherViewModel).GetMethod(
                    "SetDownloadCatalogLoading",
                    BindingFlags.Instance | BindingFlags.NonPublic)!;
                setLoading.Invoke(launcher, [true]);
                var loadingDeadline = DateTime.UtcNow.AddSeconds(3);
                while ((sectionList.IsVisible || catalogExtras.IsVisible) && DateTime.UtcNow < loadingDeadline)
                {
                    Tick();
                    await Task.Delay(16);
                }

                Assert.IsFalse(sectionList.IsVisible, "Loading must hide the section list even when no loading card is active.");
                Assert.IsFalse(catalogExtras.IsVisible, "Loading must hide catalog extension extras.");

                setLoading.Invoke(launcher, [false]);
                var restoreDeadline = DateTime.UtcNow.AddSeconds(3);
                while ((!sectionList.IsVisible || !catalogExtras.IsVisible) && DateTime.UtcNow < restoreDeadline)
                {
                    Tick();
                    await Task.Delay(16);
                }

                Assert.IsTrue(sectionList.IsVisible);
                Assert.IsTrue(catalogExtras.IsVisible);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task LoaderCatalog_RapidHeaderClicksKeepTheLatestViewVisible(bool finishExpanded)
    {
        await FrontendMotionTest.RunAsync(async () =>
        {
            await using var fixture = new ProfileFixture();
            var launcher = fixture.Launcher;
            // Stop an in-flight catalog fetch from replacing the synthetic section.
            typeof(LauncherViewModel).GetField("_downloadCatalogRefreshVersion", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(launcher, (int)GetField(launcher, "_downloadCatalogRefreshVersion")! + 1);
            typeof(LauncherViewModel).GetField("_isDownloadCatalogLoading", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(launcher, false);
            var raiseProperty = typeof(ViewModelBase).GetMethod("RaisePropertyChanged", BindingFlags.Instance | BindingFlags.NonPublic)!;
            foreach (var property in new[] { nameof(LauncherViewModel.ShowDownloadCatalogLoadingCard), nameof(LauncherViewModel.ShowDownloadCatalogContent) })
            {
                raiseProperty.Invoke(launcher, [property]);
            }

            var section = new DownloadCatalogSectionViewModel(
                "1.20.1",
                Enumerable.Range(0, 40).Select(index => CreateEntry($"Forge ${index}", "Recommended")).ToArray(),
                isCollapsible: true,
                isExpanded: false);
            launcher.DownloadCatalogSections.Add(section);
            launcher.DownloadCatalogSections.Add(new DownloadCatalogSectionViewModel(
                "Other", [CreateEntry("Other", "Stable")], isCollapsible: true, isExpanded: false));

            var view = new DownloadCatalogRightPaneView { DataContext = launcher };
            var window = new Window { Width = 700, Height = 450, Content = view };
            try
            {
                window.Show();
                Tick();
                var groups = view.FindControl<ItemsControl>("SectionListHost")!;
                var expanded = view.FindControl<PclCard>("SectionExpandedHost")!;
                var outer = view.FindControl<ScrollViewer>("CatalogScrollViewer")!;
                var revealDeadline = DateTime.UtcNow.AddSeconds(3);
                while (!groups.IsVisible && DateTime.UtcNow < revealDeadline)
                {
                    Tick();
                    await Task.Delay(16);
                }

                var groupCard = groups.GetVisualDescendants().OfType<PclCard>()
                    .Single(card => ReferenceEquals(card.DataContext, section));
                ClickHeader(groupCard);
                var expandDeadline = DateTime.UtcNow.AddSeconds(3);
                while (!expanded.IsVisible && DateTime.UtcNow < expandDeadline)
                {
                    Tick();
                    await Task.Delay(16);
                }

                Assert.IsTrue(expanded.IsVisible);

                // Reverse the collapse while its exit fade is still running.
                ClickHeader(expanded);
                await Advance(40);
                ClickHeader(expanded);
                if (!finishExpanded)
                {
                    await Advance(40);
                    ClickHeader(expanded);
                }

                await Advance(600);
                Assert.AreEqual(finishExpanded, section.IsExpanded);
                Assert.AreEqual(finishExpanded, expanded.IsVisible);
                Assert.AreEqual(!finishExpanded, groups.IsVisible);
                Assert.AreEqual(finishExpanded ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto,
                    outer.VerticalScrollBarVisibility);
                if (finishExpanded)
                {
                    Assert.AreEqual(1d, expanded.Opacity, .01, "Reversing an exit must restore opacity as well as visibility.");
                }
                else
                {
                    Assert.IsTrue(groups.GetVisualDescendants().OfType<PclCard>()
                        .All(card => Math.Abs(card.Opacity - 1) < .01));
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static void ClickHeader(PclCard card)
    {
        card.FindControl<Button>("HeaderButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Tick();
    }

    private static void PrepareCatalogContent(LauncherViewModel launcher)
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(LauncherViewModel).GetField("_downloadCatalogRefreshVersion", flags)!
            .SetValue(launcher, (int)GetField(launcher, "_downloadCatalogRefreshVersion")! + 1);
        typeof(LauncherViewModel).GetField("_isDownloadCatalogLoading", flags)!.SetValue(launcher, false);
        var raiseProperty = typeof(ViewModelBase).GetMethod("RaisePropertyChanged", flags)!;
        foreach (var property in new[]
                 {
                     nameof(LauncherViewModel.ShowDownloadCatalogLoadingCard),
                     nameof(LauncherViewModel.ShowDownloadCatalogContent)
                 })
        {
            raiseProperty.Invoke(launcher, [property]);
        }
    }

    private static async Task Advance(int milliseconds)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(milliseconds);
        do
        {
            Tick();
            await Task.Delay(16);
        } while (DateTime.UtcNow < deadline);
        Tick();
    }

    private static FrontendInstallChoice CreateChoice(string version, string group) =>
        new(version, version, version, version, FrontendInstallChoiceKind.Minecraft,
            Metadata: new JsonObject { ["catalogGroup"] = group });

    private static DownloadCatalogEntryViewModel CreateEntry(string title, string info) =>
        new(title, info, string.Empty, "Download", new ActionCommand(() => { }));
}
