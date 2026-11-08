using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using PCL.Frontend.Avalonia.Desktop.Controls;
using PCL.UI.Icons;

namespace PCL.Frontend.Avalonia.ViewModels;
internal sealed class DownloadInstallMinecraftSectionViewModel : ViewModelBase
{
    private Func<IReadOnlyList<DownloadInstallMinecraftChoiceViewModel>>? _choicesFactory;
    private bool _isExpanded;

    public DownloadInstallMinecraftSectionViewModel(
        string title,
        IReadOnlyList<DownloadInstallMinecraftChoiceViewModel> choices,
        bool isExpanded,
        bool canCollapse,
        ActionCommand toggleCommand)
        : this(title, () => choices, isExpanded, canCollapse, toggleCommand)
    {
    }

    public DownloadInstallMinecraftSectionViewModel(
        string title,
        Func<IReadOnlyList<DownloadInstallMinecraftChoiceViewModel>> choicesFactory,
        bool isExpanded,
        bool canCollapse,
        ActionCommand toggleCommand)
    {
        Title = title;
        CanCollapse = canCollapse;
        ToggleCommand = toggleCommand;
        _isExpanded = isExpanded;
        if (isExpanded)
        {
            Choices = choicesFactory();
        }
        else
        {
            _choicesFactory = choicesFactory;
        }
    }

    public string Title { get; }

    public IReadOnlyList<DownloadInstallMinecraftChoiceViewModel> Choices { get; private set; } = [];

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (value && _choicesFactory is { } factory)
            {
                // Materialize once, not from the Choices getter: bindings also read it for collapsed cards.
                Choices = factory();
                _choicesFactory = null;
                RaisePropertyChanged(nameof(Choices));
            }

            if (SetProperty(ref _isExpanded, value))
            {
                RaisePropertyChanged(nameof(ChevronAngle));
            }
        }
    }

    public bool CanCollapse { get; }

    public double ChevronAngle => IsExpanded ? 180 : 0;

    public ActionCommand ToggleCommand { get; }

    public ActionCommand? HeaderCommand => CanCollapse ? ToggleCommand : null;
}

internal sealed class DownloadInstallMinecraftChoiceViewModel(
    string title,
    string summary,
    Bitmap? icon,
    ActionCommand selectCommand)
{
    public string Title { get; } = title;

    public string Summary { get; } = summary;

    public Bitmap? Icon { get; } = icon;

    public ActionCommand SelectCommand { get; } = selectCommand;
}

internal sealed class DownloadInstallChoiceItemViewModel(
    string title,
    string summary,
    Bitmap? icon,
    bool isSelected,
    ActionCommand selectCommand)
{
    public string Title { get; } = title;

    public string Summary { get; } = summary;

    public Bitmap? Icon { get; } = icon;

    public bool IsSelected { get; } = isSelected;

    public IBrush BackgroundBrush { get; } = isSelected
        ? PclTheme.GetBrush("ColorBrushEntrySelectedBackground", "#EAF2FE")
        : PclTheme.GetBrush("ColorBrushGray8", "#F7F9FC");

    public IBrush BorderBrush { get; } = isSelected
        ? PclTheme.GetBrush("ColorBrush6", "#BFD9FF")
        : PclTheme.GetBrush("ColorBrushGray7", "#E1E7EF");

    public IBrush ForegroundBrush { get; } = isSelected
        ? PclTheme.GetBrush("ColorBrush3", "#1370F3")
        : PclTheme.GetBrush("ColorBrush1", "#343D4A");

    public IBrush SummaryBrush { get; } = isSelected
        ? PclTheme.GetBrush("ColorBrushEntrySecondarySelected", "#4B78C2")
        : PclTheme.GetBrush("ColorBrushEntrySecondaryIdle", "#7D8897");

    public ActionCommand SelectCommand { get; } = selectCommand;
}

internal sealed class DownloadInstallOptionCardViewModel(
    string title,
    string selectionText,
    Bitmap? icon,
    bool showIcon,
    bool useMutedSelectionStyle,
    bool canExpand,
    bool isExpanded,
    bool isLoading,
    string loadingText,
    bool showEmptyState,
    string emptyStateText,
    string choiceSearchWatermark,
    Func<string, string> filteredEmptyStateTextFactory,
    IReadOnlyList<DownloadInstallChoiceItemViewModel> choices,
    bool canClear,
    string clearSelectionToolTip,
    ActionCommand toggleCommand,
    ActionCommand clearCommand) : ViewModelBase
{
    private string _selectionText = selectionText;
    private Bitmap? _icon = icon;
    private bool _showIcon = showIcon;
    private bool _useMutedSelectionStyle = useMutedSelectionStyle;
    private bool _canExpand = canExpand;
    private bool _isExpanded = isExpanded;
    private bool _isLoading = isLoading;
    private string _loadingText = loadingText;
    private bool _showEmptyState = showEmptyState;
    private string _emptyStateText = emptyStateText;
    private string _choiceSearchWatermark = choiceSearchWatermark;
    private Func<string, string> _filteredEmptyStateTextFactory = filteredEmptyStateTextFactory;
    private IReadOnlyList<DownloadInstallChoiceItemViewModel> _choices = choices;
    private bool _canClear = canClear;
    private string _clearSelectionToolTip = clearSelectionToolTip;
    private string _choiceSearchQuery = string.Empty;

    public string Title { get; } = title;

    public string SelectionText
    {
        get => _selectionText;
        set => SetProperty(ref _selectionText, value);
    }

    public Bitmap? Icon
    {
        get => _icon;
        set => SetProperty(ref _icon, value);
    }

    public bool ShowIcon
    {
        get => _showIcon;
        set => SetProperty(ref _showIcon, value);
    }

    public bool UseMutedSelectionStyle
    {
        get => _useMutedSelectionStyle;
        set
        {
            if (SetProperty(ref _useMutedSelectionStyle, value))
            {
                RaisePropertyChanged(nameof(SelectionForegroundBrush));
            }
        }
    }

    public IBrush SelectionForegroundBrush => UseMutedSelectionStyle
        ? PclTheme.GetBrush("ColorBrushGray3", "#8C99A8")
        : PclTheme.GetBrush("ColorBrush1", "#343D4A");

    public bool CanExpand
    {
        get => _canExpand;
        set
        {
            if (SetProperty(ref _canExpand, value))
            {
                RaisePropertyChanged(nameof(CardContentMargin));
                RaisePropertyChanged(nameof(ShowChoiceSearchBox));
                RaisePropertyChanged(nameof(ShowFilteredEmptyState));
            }
        }
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (SetProperty(ref _isExpanded, value))
            {
                RaisePropertyChanged(nameof(ChevronAngle));
                RaisePropertyChanged(nameof(ShowFilteredEmptyState));
            }
        }
    }

    public double ChevronAngle => IsExpanded ? 180 : 0;

    public Thickness CardContentMargin => CanExpand
        ? new Thickness(20, 40, 18, 15)
        : default;

    public bool IsLoading
    {
        get => _isLoading;
        set
        {
            if (SetProperty(ref _isLoading, value))
            {
                RaisePropertyChanged(nameof(ShowFilteredEmptyState));
            }
        }
    }

    public string LoadingText
    {
        get => _loadingText;
        set => SetProperty(ref _loadingText, value);
    }

    public bool ShowEmptyState
    {
        get => _showEmptyState;
        set => SetProperty(ref _showEmptyState, value);
    }

    public string EmptyStateText
    {
        get => _emptyStateText;
        set => SetProperty(ref _emptyStateText, value);
    }

    public string ChoiceSearchWatermark
    {
        get => _choiceSearchWatermark;
        set => SetProperty(ref _choiceSearchWatermark, value);
    }

    public IReadOnlyList<DownloadInstallChoiceItemViewModel> Choices
    {
        get => _choices;
        set
        {
            if (SetProperty(ref _choices, value))
            {
                RaisePropertyChanged(nameof(VisibleChoices));
                RaisePropertyChanged(nameof(ShowChoiceSearchBox));
                RaisePropertyChanged(nameof(ShowFilteredEmptyState));
            }
        }
    }

    public bool CanClear
    {
        get => _canClear;
        set => SetProperty(ref _canClear, value);
    }

    public string ClearSelectionToolTip
    {
        get => _clearSelectionToolTip;
        set => SetProperty(ref _clearSelectionToolTip, value);
    }

    public string ChoiceSearchQuery
    {
        get => _choiceSearchQuery;
        set
        {
            if (SetProperty(ref _choiceSearchQuery, value))
            {
                RaisePropertyChanged(nameof(VisibleChoices));
                RaisePropertyChanged(nameof(ShowChoiceSearchBox));
                RaisePropertyChanged(nameof(ShowFilteredEmptyState));
                RaisePropertyChanged(nameof(FilteredEmptyStateText));
            }
        }
    }

    public IReadOnlyList<DownloadInstallChoiceItemViewModel> VisibleChoices => GetVisibleChoices();

    public bool ShowChoiceSearchBox => CanExpand
        && (Choices.Count >= 8 || !string.IsNullOrWhiteSpace(ChoiceSearchQuery));

    public bool ShowFilteredEmptyState => CanExpand
        && IsExpanded
        && !IsLoading
        && Choices.Count > 0
        && VisibleChoices.Count == 0;

    public string FilteredEmptyStateText => _filteredEmptyStateTextFactory(ChoiceSearchQuery.Trim());

    public ActionCommand ToggleCommand { get; } = toggleCommand;

    public ActionCommand ClearCommand { get; } = clearCommand;

    public void UpdateFrom(DownloadInstallOptionCardViewModel other)
    {
        SelectionText = other.SelectionText;
        Icon = other.Icon;
        ShowIcon = other.ShowIcon;
        UseMutedSelectionStyle = other.UseMutedSelectionStyle;
        CanExpand = other.CanExpand;
        IsExpanded = other.IsExpanded;
        IsLoading = other.IsLoading;
        LoadingText = other.LoadingText;
        ShowEmptyState = other.ShowEmptyState;
        EmptyStateText = other.EmptyStateText;
        ChoiceSearchWatermark = other.ChoiceSearchWatermark;
        _filteredEmptyStateTextFactory = other._filteredEmptyStateTextFactory;
        RaisePropertyChanged(nameof(FilteredEmptyStateText));
        Choices = other.Choices;
        CanClear = other.CanClear;
        ClearSelectionToolTip = other.ClearSelectionToolTip;
    }

    private IReadOnlyList<DownloadInstallChoiceItemViewModel> GetVisibleChoices()
    {
        var query = ChoiceSearchQuery.Trim();
        if (string.IsNullOrWhiteSpace(query))
        {
            return Choices;
        }

        return Choices
            .Where(choice => choice.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || choice.Summary.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }
}

internal sealed class DownloadInstallOptionViewModel(
    string title,
    string selection,
    Bitmap? icon,
    string detailText,
    string selectText,
    bool canSelect,
    ActionCommand selectCommand,
    bool canClear,
    ActionCommand clearCommand)
{
    public string Title { get; } = title;

    public string Selection { get; } = selection;

    public Bitmap? Icon { get; } = icon;

    public string DetailText { get; } = detailText;

    public string SelectText { get; } = selectText;

    public bool CanSelect { get; } = canSelect;

    public ActionCommand SelectCommand { get; } = selectCommand;

    public bool CanClear { get; } = canClear;

    public ActionCommand ClearCommand { get; } = clearCommand;
}
