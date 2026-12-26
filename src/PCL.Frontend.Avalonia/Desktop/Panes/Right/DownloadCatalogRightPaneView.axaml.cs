using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PCL.UI.Animation;
using PCL.Frontend.Avalonia.Desktop.Controls;
using PCL.Frontend.Avalonia.Desktop.Extensions;
using PCL.Frontend.Avalonia.ViewModels;

namespace PCL.Frontend.Avalonia.Desktop.Panes.Right;

internal sealed partial class DownloadCatalogRightPaneView : UserControl
{
    private const int InPlaceExpansionItemLimit = 5;

    private readonly ScrollViewer _catalogScrollViewer;
    private readonly Grid _catalogPageGrid;
    private readonly StackPanel _contentHost;
    private readonly PCL.UI.Controls.PclCard _loadingCard;
    private readonly ItemsControl _sectionListHost;
    private readonly PCL.UI.Controls.PclCard _sectionExpandedHost;
    private readonly Grid _sectionExpandedContent;
    private readonly ItemsControl _sectionExpandedList;
    private readonly PclLoading _sectionExpandedLoading;
    private readonly ScrollViewer _sectionExpandedScroll;
    private readonly ExtensionRegionHost _catalogExtrasHost;
    private LauncherViewModel? _observedLauncher;
    private int _visualStateVersion;
    private DownloadCatalogSectionViewModel? _expandedSection;
    private readonly HashSet<DownloadCatalogSectionViewModel> _observedSections = new();
    private bool _fillModeSyncScheduled;
    private DownloadCatalogSectionViewModel? _drillInSection;
    private double _drillInScrollOffset;
    private double? _drillInViewportTop;
    private bool _hasPendingDiveInRestore;

    public DownloadCatalogRightPaneView()
    {
        InitializeComponent();
        _catalogScrollViewer = this.FindControl<ScrollViewer>("CatalogScrollViewer")
            ?? throw new InvalidOperationException("The download catalog page did not contain the scroll viewer.");
        _catalogPageGrid = this.FindControl<Grid>("CatalogPageGrid")
            ?? throw new InvalidOperationException("The download catalog page did not contain the page grid.");
        _contentHost = this.FindControl<StackPanel>("ContentHost")
            ?? throw new InvalidOperationException("The download catalog page did not contain the content host.");
        _loadingCard = this.FindControl<PCL.UI.Controls.PclCard>("LoadingCard")
            ?? throw new InvalidOperationException("The download catalog page did not contain the loading card.");
        _sectionListHost = this.FindControl<ItemsControl>("SectionListHost")
            ?? throw new InvalidOperationException("The download catalog page did not contain the section list.");
        _sectionExpandedHost = this.FindControl<PCL.UI.Controls.PclCard>("SectionExpandedHost")
            ?? throw new InvalidOperationException("The download catalog page did not contain the expanded section host.");
        _sectionExpandedContent = this.FindControl<Grid>("SectionExpandedContent")
            ?? throw new InvalidOperationException("The download catalog page did not contain the expanded section content.");
        _sectionExpandedList = this.FindControl<ItemsControl>("SectionExpandedList")
            ?? throw new InvalidOperationException("The download catalog page did not contain the expanded section list.");
        _sectionExpandedLoading = this.FindControl<PclLoading>("SectionExpandedLoading")
            ?? throw new InvalidOperationException("The download catalog page did not contain the expanded section loading indicator.");
        _sectionExpandedScroll = this.FindControl<ScrollViewer>("SectionExpandedScroll")
            ?? throw new InvalidOperationException("The download catalog page did not contain the expanded section scroll.");
        _catalogExtrasHost = this.FindControl<ExtensionRegionHost>("CatalogExtrasHost")
            ?? throw new InvalidOperationException("The download catalog page did not contain the extension region host.");
        DataContextChanged += OnDataContextChanged;
        SizeChanged += OnSizeChanged;
        _catalogPageGrid.LayoutUpdated += OnCatalogPageLayoutUpdated;
        DetachedFromVisualTree += (_, _) =>
        {
            ObserveLauncher(null);
            _visualStateVersion++;
        };
        ConfigureSurfaceMotion();
        ConfigureSectionMotion();
        ScheduleVisualStateSync();
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        ObserveLauncher(DataContext as LauncherViewModel);
        ScheduleVisualStateSync();
    }

    private void ObserveLauncher(LauncherViewModel? shell)
    {
        if (ReferenceEquals(_observedLauncher, shell))
        {
            return;
        }

        if (_observedLauncher is not null)
        {
            _observedLauncher.PropertyChanged -= OnLauncherPropertyChanged;
            _observedLauncher.DownloadCatalogSections.CollectionChanged -= OnSectionsCollectionChanged;
        }

        _observedLauncher = shell;
        if (_observedLauncher is not null)
        {
            _observedLauncher.PropertyChanged += OnLauncherPropertyChanged;
            _observedLauncher.DownloadCatalogSections.CollectionChanged += OnSectionsCollectionChanged;
        }

        UnobserveAllSections();
        DetachExpandedSectionLoading();
        _expandedSection = null;
        ResetDiveInScrollRestore();
        if (_observedLauncher is not null)
        {
            foreach (var section in _observedLauncher.DownloadCatalogSections)
            {
                ObserveSection(section);
            }
        }

        ScheduleFillModeSync();
        ScheduleVisualStateSync();
    }

    private void OnLauncherPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (
            nameof(LauncherViewModel.ShowDownloadCatalogLoadingCard)
            or nameof(LauncherViewModel.ShowDownloadCatalogContent)))
        {
            return;
        }

        ScheduleVisualStateSync();
    }

    private void OnSectionsCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        // A Reset (ReplaceItems / Clear) reports OldItems == null, so drop the
        // subscriptions we already hold before observing the replacement sections.
        if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
        {
            UnobserveAllSections();
            DetachExpandedSectionLoading();
            _expandedSection = null;
            ResetDiveInScrollRestore();
        }
        else
        {
            if (e.OldItems is not null)
            {
                foreach (var item in e.OldItems)
                {
                    if (item is DownloadCatalogSectionViewModel section)
                    {
                        UnobserveSection(section);
                    }
                }
            }

            if (e.NewItems is not null)
            {
                foreach (var item in e.NewItems)
                {
                    if (item is DownloadCatalogSectionViewModel section)
                    {
                        ObserveSection(section);
                    }
                }
            }
        }

        ScheduleVisualStateSync();
        ScheduleFillModeSync();
    }

    private void ObserveSection(DownloadCatalogSectionViewModel section)
    {
        if (!_observedSections.Add(section))
        {
            return;
        }

        section.PropertyChanged += OnSectionPropertyChanged;
    }

    private void UnobserveSection(DownloadCatalogSectionViewModel section)
    {
        if (!_observedSections.Remove(section))
        {
            return;
        }

        section.PropertyChanged -= OnSectionPropertyChanged;
    }

    private void UnobserveAllSections()
    {
        foreach (var section in _observedSections.ToArray())
        {
            UnobserveSection(section);
        }
    }

    private void OnSectionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DownloadCatalogSectionViewModel.IsExpanded)
            && sender is DownloadCatalogSectionViewModel expandedSection
            && expandedSection.IsExpanded
            && expandedSection.IsCollapsible)
        {
            if (IsDrillInSection(expandedSection))
            {
                // Capture the card's place before folding a sibling category changes
                // the layout above it, so returning can reveal the same spot.
                CaptureDiveInPosition(expandedSection);
            }

            // Loader categories behave as an accordion: expanding one folds the
            // previously expanded collapsible category. Static sections stay open,
            // and search matches all expand together without clobbering each other's
            // pre-search expansion state.
            if (expandedSection.CanCollapse
                && string.IsNullOrWhiteSpace(_observedLauncher?.DownloadCatalogSearchQuery))
            {
                CollapseOtherExpandedSections(expandedSection);
            }
        }

        if (e.PropertyName is nameof(DownloadCatalogSectionViewModel.IsExpanded)
            or nameof(DownloadCatalogSectionViewModel.CanCollapse)
            or nameof(DownloadCatalogSectionViewModel.HasLoadedItems)
            or nameof(DownloadCatalogSectionViewModel.TotalItemCount)
            or nameof(DownloadCatalogSectionViewModel.IsSearchMatch))
        {
            // Expanding/collapsing a group switches between the section list and the
            // full-page expanded view, and toggles the outer page scroll, exactly like
            // the Minecraft version groups on the Auto Install page.
            ScheduleVisualStateSync();
            ScheduleFillModeSync();
        }
    }

    private void CollapseOtherExpandedSections(DownloadCatalogSectionViewModel expandedSection)
    {
        var sections = _observedLauncher?.DownloadCatalogSections;
        if (sections is null)
        {
            return;
        }

        foreach (var section in sections)
        {
            if (!ReferenceEquals(section, expandedSection)
                && section.IsCollapsible
                && section.IsExpanded)
            {
                section.IsExpanded = false;
            }
        }
    }

    private void ScheduleFillModeSync()
    {
        if (_fillModeSyncScheduled)
        {
            return;
        }

        _fillModeSyncScheduled = true;
        Dispatcher.UIThread.Post(() =>
        {
            _fillModeSyncScheduled = false;
            SyncFillMode();
        }, DispatcherPriority.Background);
    }

    private void SyncFillMode()
    {
        // Row 0 is the pinned search box, row 1 the overview card, row 2 the section
        // list, and row 3 the page loading card, all always Auto. Row 4 is the * / Auto
        // content row that hosts the full-page expanded section. Only the expanded
        // section keeps the page in fill mode (outer scroll off). Keep the expanded
        // host bounded through its exit animation as well: releasing the star row
        // while the card is still visible remeasures its virtualized list against an
        // unlimited height and briefly reveals previously clipped rows.
        var fillMode = ResolveExpandedSection() is not null || _sectionExpandedHost.IsVisible;
        var desiredScroll = fillMode ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        var desiredRow = fillMode ? GridLength.Star : GridLength.Auto;
        var wasFillMode = _catalogScrollViewer.VerticalScrollBarVisibility == ScrollBarVisibility.Disabled;

        if (_catalogScrollViewer.VerticalScrollBarVisibility != desiredScroll)
        {
            _catalogScrollViewer.VerticalScrollBarVisibility = desiredScroll;
        }

        if (_catalogPageGrid.RowDefinitions[4].Height != desiredRow)
        {
            _catalogPageGrid.RowDefinitions[4].Height = desiredRow;
        }

        if (fillMode)
        {
            SyncExpandedListBound();
        }

        if (!wasFillMode && fillMode && !_hasPendingDiveInRestore)
        {
            CaptureDiveInPosition(ResolveExpandedSection());
        }
    }

    private void CaptureDiveInPosition(DownloadCatalogSectionViewModel? section)
    {
        if (section is null)
        {
            return;
        }

        _drillInSection = section;
        _drillInScrollOffset = _catalogScrollViewer.Offset.Y;
        _drillInViewportTop = FindSectionCard(section)?.TranslatePoint(default, _catalogScrollViewer)?.Y;
        _hasPendingDiveInRestore = true;
    }

    private void RestoreDiveInPosition(int version)
    {
        if (!_hasPendingDiveInRestore || !IsAnimationCurrent(version))
        {
            return;
        }

        var section = _drillInSection;
        var savedScrollOffset = _drillInScrollOffset;
        var savedViewportTop = _drillInViewportTop;
        ResetDiveInScrollRestore();

        if (!_sectionListHost.IsVisible)
        {
            return;
        }

        // Let the restored section list arrange before converting the remembered
        // card position back into a vertical offset.
        _catalogScrollViewer.UpdateLayout();
        var desiredOffset = savedScrollOffset;
        if (section is not null
            && savedViewportTop is double viewportTop
            && FindSectionCard(section) is { } card
            && card.TranslatePoint(default, _catalogScrollViewer)?.Y is double currentTop)
        {
            // Keep the category card at the same spot in the viewport even if a
            // sibling category folded while drilling in.
            desiredOffset = _catalogScrollViewer.Offset.Y + currentTop - viewportTop;
        }

        var maxOffset = Math.Max(0, _catalogScrollViewer.Extent.Height - _catalogScrollViewer.Viewport.Height);
        desiredOffset = Math.Clamp(desiredOffset, 0, maxOffset);
        _catalogScrollViewer.Offset = new Vector(_catalogScrollViewer.Offset.X, desiredOffset);
    }

    private PCL.UI.Controls.PclCard? FindSectionCard(DownloadCatalogSectionViewModel section)
    {
        return _sectionListHost.GetVisualDescendants()
            .OfType<PCL.UI.Controls.PclCard>()
            .FirstOrDefault(card => card.IsVisible && ReferenceEquals(card.DataContext, section));
    }

    private void ResetDiveInScrollRestore()
    {
        _drillInSection = null;
        _drillInScrollOffset = 0;
        _drillInViewportTop = null;
        _hasPendingDiveInRestore = false;
    }

    private void OnSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (ResolveExpandedSection() is not null || _sectionExpandedHost.IsVisible)
        {
            SyncExpandedListBound();
        }
    }

    private void OnCatalogPageLayoutUpdated(object? sender, EventArgs e)
    {
        // Rows 1 and 2 hidden for drill-in do not resize this view, so SizeChanged
        // never fires even though the * row (and thus the inner list bound) grew.
        if (ResolveExpandedSection() is not null || _sectionExpandedHost.IsVisible)
        {
            SyncExpandedListBound();
        }
    }

    // The expanded card is not a ContentFill card, so its content row is Auto and the
    // inner scroll sizes to its (unbounded) content, overflowing the * row without
    // scrolling. Bound the scroll to the height available in the row: a short list keeps
    // the card compact (the bound is never reached), while a long list stays within the
    // row and scrolls internally.
    private void SyncExpandedListBound()
    {
        var rowHeight = _catalogPageGrid.RowDefinitions[4].ActualHeight;
        if (rowHeight <= 0)
        {
            return;
        }

        // The card occupies the row directly; its fixed chrome is the 40px header plus
        // the 12px bottom content padding. PclCard subtracts the 40px top inset from
        // ContentMargin when ShowChevron is true, so the top inset is already 0 here.
        const double chromeHeight = 40d + 12d;
        var bound = Math.Max(120d, rowHeight - chromeHeight);
        if (Math.Abs(_sectionExpandedScroll.MaxHeight - bound) > .5)
        {
            _sectionExpandedScroll.MaxHeight = bound;
        }
    }

    private void ScheduleVisualStateSync()
    {
        RefreshExpansionModes();
        var version = ++_visualStateVersion;
        Dispatcher.UIThread.Post(
            async () => await SyncVisualStateAsync(version),
            DispatcherPriority.Background);
    }

    private void RefreshExpansionModes()
    {
        var sections = _observedLauncher?.DownloadCatalogSections;
        if (sections is null)
        {
            return;
        }

        // A page with one category has no list of siblings to organize, so the
        // category card expands inline and the page itself scrolls. Unloaded groups
        // also load inline in their card first so their entry count is known before
        // choosing between inline expansion and the full-page host. Once loaded, only
        // small groups (< 5 entries) stay inline.
        var singleCategory = sections.Count == 1;
        foreach (var section in sections)
        {
            section.ExpandInPlace = singleCategory
                || !section.HasLoadedItems
                || section.TotalItemCount < InPlaceExpansionItemLimit;
        }
    }

    private async Task SyncVisualStateAsync(int version)
    {
        if (version != _visualStateVersion)
        {
            return;
        }

        // One coherent flow manages the loading card, the section list, and the
        // full-page expanded section, exactly like the Minecraft version catalog.
        // The section list (not the whole content stack) is the drill-in swap target,
        // so the intro card and search-empty text stay put while a group expands.
        var showLoading = _observedLauncher?.ShowDownloadCatalogLoadingCard == true;
        var showContent = _observedLauncher?.ShowDownloadCatalogContent == true;
        var expandedSection = showContent ? ResolveExpandedSection() : null;
        UpdateCatalogExtrasVisibility(showContent, expandedSection);

        if (VisualRoot is null)
        {
            _loadingCard.IsVisible = showLoading;
            _contentHost.IsVisible = showContent && expandedSection is null;
            _sectionListHost.IsVisible = showContent && expandedSection is null;
            _sectionExpandedHost.IsVisible = showContent && expandedSection is not null;
            UpdateCatalogExtrasVisibility(showContent, expandedSection);
            if (expandedSection is not null)
            {
                ApplyExpandedSection(expandedSection);
            }

            SyncFillMode();
            return;
        }

        if (showLoading)
        {
            // Loading owns the whole page: hide the overview card, section list, and
            // expanded host, then reveal the loading card, which sits in the * content row.
            await HideAnimatedAsync(_sectionExpandedHost, version);
            await HideAnimatedAsync(_contentHost, version);
            await HideAnimatedAsync(_sectionListHost, version);
            if (!IsAnimationCurrent(version))
            {
                return;
            }

            SyncFillMode();
            await ShowAnimatedAsync(_loadingCard, version);
            return;
        }

        await HideAnimatedAsync(_loadingCard, version);
        if (!IsAnimationCurrent(version))
        {
            return;
        }

        if (showContent)
        {
            if (expandedSection is not null)
            {
                // Drill-in: hide the category list first, then the description card,
                // so the description collapse does not shift the still-visible list
                // and cause a flash. Then show only the full-page expanded host.
                ApplyExpandedSection(expandedSection);
                SyncFillMode();
                await HideAnimatedAsync(_sectionListHost, version);
                if (!IsAnimationCurrent(version))
                {
                    return;
                }

                await HideAnimatedAsync(_contentHost, version);
                if (!IsAnimationCurrent(version))
                {
                    return;
                }

                SyncExpandedListBound();
                await ShowAnimatedAsync(_sectionExpandedHost, version);
            }
            else
            {
                // Collapsed: hide the expanded host, drop the page out of fill mode,
                // and restore the overview card and section list.
                await HideAnimatedAsync(_sectionExpandedHost, version);
                if (!IsAnimationCurrent(version))
                {
                    return;
                }

                UpdateCatalogExtrasVisibility(showContent, expandedSection);
                SyncFillMode();
                await ShowAnimatedAsync(_contentHost, version);
                if (!IsAnimationCurrent(version))
                {
                    return;
                }

                var showSectionList = ShowAnimatedAsync(_sectionListHost, version);
                RestoreDiveInPosition(version);
                await showSectionList;
            }
        }
        else
        {
            await HideAnimatedAsync(_sectionExpandedHost, version);
            await HideAnimatedAsync(_contentHost, version);
            await HideAnimatedAsync(_sectionListHost, version);
            if (!IsAnimationCurrent(version))
            {
                return;
            }

            SyncFillMode();
        }
    }

    private void UpdateCatalogExtrasVisibility(bool showContent, DownloadCatalogSectionViewModel? expandedSection)
    {
        // Keep extension extras out of the * fill row while loading or drilled in, and
        // until the expanded host has finished its exit animation.
        var visible = showContent && expandedSection is null && !_sectionExpandedHost.IsVisible;
        if (_catalogExtrasHost.IsVisible != visible)
        {
            _catalogExtrasHost.IsVisible = visible;
        }
    }

    private DownloadCatalogSectionViewModel? ResolveExpandedSection()
    {
        var sections = _observedLauncher?.DownloadCatalogSections;
        if (sections is null)
        {
            return null;
        }

        // Only collapsible loader version lists (Forge, OptiFine, NeoForge, ...) drill in.
        // The non-collapsible intro card, search-filtered groups (including an unloaded
        // group whose title does not match the current query), and single-category or
        // small groups that expand in place are never drill-in targets.
        return sections.FirstOrDefault(IsDrillInSection);
    }

    private static bool IsDrillInSection(DownloadCatalogSectionViewModel section)
    {
        return section.CanCollapse
               && section.IsSearchMatch
               && section.IsExpanded
               && !section.ExpandInPlace;
    }

    private void ApplyExpandedSection(DownloadCatalogSectionViewModel section)
    {
        if (ReferenceEquals(_expandedSection, section))
        {
            return;
        }

        DetachExpandedSectionLoading();
        _expandedSection = section;
        _sectionExpandedContent.DataContext = section;
        _sectionExpandedHost.Header = section.Title;
        _sectionExpandedHost.ShowChevron = section.CanCollapse;
        _sectionExpandedHost.HeaderCommand = section.HeaderCommand;
        // The expanded host's list is populated directly from the section view model,
        // mirroring the Minecraft catalog's expanded host.
        _sectionExpandedList.ItemsSource = section.Items;
        // The loading indicator inside the card's content presenter does not pick up the
        // section's IsLoading XAML binding reliably, so drive it directly from the view
        // model to guarantee it appears while the section fetches and disappears when done.
        section.PropertyChanged += OnExpandedSectionLoadingChanged;
        _sectionExpandedLoading.Text = section.LoadingText;
        _sectionExpandedLoading.IsVisible = section.IsLoading;
    }

    private void DetachExpandedSectionLoading()
    {
        if (_expandedSection is not null)
        {
            _expandedSection.PropertyChanged -= OnExpandedSectionLoadingChanged;
        }

        _sectionExpandedLoading.IsVisible = false;
        _sectionExpandedContent.DataContext = null;
        _sectionExpandedList.ItemsSource = null;
    }

    private void OnExpandedSectionLoadingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DownloadCatalogSectionViewModel.IsLoading))
        {
            _sectionExpandedLoading.IsVisible = _expandedSection?.IsLoading == true;
        }
    }

    private Task ShowAnimatedAsync(Control control, int version)
    {
        return Motion.ShowAsync(control, () => IsAnimationCurrent(version));
    }

    private Task HideAnimatedAsync(Control control, int version)
    {
        return Motion.HideAsync(control, () => IsAnimationCurrent(version));
    }

    private bool IsAnimationCurrent(int version)
    {
        // Read the live counter after every await; a captured counter cannot
        // prevent an older transition from hiding a newer view.
        return version == _visualStateVersion;
    }

    private void ConfigureSurfaceMotion()
    {
        ConfigureAnimatedSurface(_contentHost, enterOffsetY: -8, exitOffsetY: -8, staggerChildren: true, delayMilliseconds: 32);
        ConfigureAnimatedSurface(_loadingCard, enterOffsetY: 10, exitOffsetY: 8);
    }

    private void ConfigureSectionMotion()
    {
        // The section list and the full-page expanded host swap inside the content
        // stack when a group drills in. Use non-stagger transitions on each so the
        // swap does not re-stagger the list's children on every toggle.
        ConfigureAnimatedSurface(_sectionListHost, enterOffsetY: 0, exitOffsetY: 0);
        ConfigureAnimatedSurface(_sectionExpandedHost, enterOffsetY: -10, exitOffsetY: -10, overshootTranslation: true);
        Motion.SetStaggerChildren(_sectionExpandedList, true);
        Motion.SetStaggerStep(_sectionExpandedList, 24);
    }

    private static void ConfigureAnimatedSurface(
        Control control,
        double enterOffsetY,
        double exitOffsetY,
        bool staggerChildren = false,
        int delayMilliseconds = 0,
        bool overshootTranslation = false)
    {
        Motion.SetInitialOpacity(control, 0);
        Motion.SetOffsetX(control, 0);
        Motion.SetOffsetY(control, enterOffsetY);
        Motion.SetExitOffsetX(control, 0);
        Motion.SetExitOffsetY(control, exitOffsetY);
        Motion.SetOvershootTranslation(control, overshootTranslation);
        Motion.SetStaggerChildren(control, staggerChildren);
        Motion.SetStaggerStep(control, 38);
        Motion.SetDelay(control, delayMilliseconds);
    }
}
