using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using RailReader2.ViewModels;

namespace RailReader2.Views;

/// <summary>
/// Side panel as an accordion. The six self-contained pane views (Outline, Bookmarks, Index,
/// Search, Comments, Portals) are stacked as Expander sections. At most one is open at a time: opening a
/// section collapses the others and that section's grid row is starred so it fills the panel
/// (collapsed rows are header-height). The open section can also be collapsed, leaving none
/// open. The open section is synced with the ViewModel's <see cref="MainWindowViewModel.ActivePane"/>
/// so the View menu and keyboard pane shortcuts drive the same state.
/// </summary>
public partial class OutlinePanel : UserControl
{
    // The SidePane enum order matches the accordion's grid-row order, so a section's row is just
    // (int)Pane — no need to track it separately.
    private readonly (Expander Expander, SidePane Pane)[] _sections;
    private MainWindowViewModel? _vm;

    // Least height of the open section's content at the base font size; grows with the UI font scale.
    private const double MinOpenContentHeight = 140;
    private const double BaseFontSize = 14;

    // Guards the ActivePane <-> Expander.IsExpanded sync against re-entrancy.
    private bool _syncing;

    public OutlinePanel()
    {
        InitializeComponent();

        _sections =
        [
            (OutlineExpander, SidePane.Outline),
            (BookmarksExpander, SidePane.Bookmarks),
            (IndexExpander, SidePane.Index),
            (SearchExpander, SidePane.Search),
            (CommentsExpander, SidePane.Comments),
            (PortalsExpander, SidePane.Portals),
        ];
        foreach (var section in _sections)
            section.Expander.PropertyChanged += OnExpanderPropertyChanged;

        DataContextChanged += OnDataContextChanged;
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm = null;
        }
        base.OnUnloaded(e);
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_vm is not null)
            _vm.PropertyChanged -= OnVmPropertyChanged;

        _vm = DataContext as MainWindowViewModel;

        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmPropertyChanged;
            ExpandOnly(_vm.ActivePane);
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.ActivePane) && _vm is not null && !_syncing)
            ExpandOnly(_vm.ActivePane);
    }

    private void OnExpanderPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (_syncing) return;
        if (e.Property != Expander.IsExpandedProperty || sender is not Expander expander) return;

        var section = Array.Find(_sections, s => s.Expander == expander);
        if (section.Expander is null) return;

        _syncing = true;
        try
        {
            if (expander.IsExpanded)
            {
                // Opening a section: collapse the others (single-open) and make it active.
                foreach (var other in _sections)
                    if (other.Expander != expander)
                        other.Expander.IsExpanded = false;
                if (_vm is not null) _vm.ActivePane = section.Pane;
            }
            else if (_vm is not null && _vm.ActivePane == section.Pane)
            {
                // Collapsing the open section: no section is open now, so clear ActivePane.
                // Keeping it stale would make a later request for this same pane (menu / shortcut
                // / Ctrl+F) a no-op set that never re-expands it.
                _vm.ActivePane = null;
            }
            UpdateRowHeights();
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>Expand exactly the given pane's section (collapsing the rest), or collapse all
    /// when <paramref name="pane"/> is null. Used when an external ActivePane change (menu /
    /// shortcut / search) requests a section.</summary>
    private void ExpandOnly(SidePane? pane)
    {
        _syncing = true;
        try
        {
            foreach (var (expander, p) in _sections)
                expander.IsExpanded = p == pane;
            UpdateRowHeights();
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>The open section's row fills the panel (starred); collapsed rows are header-height.</summary>
    private void UpdateRowHeights()
    {
        foreach (var (expander, pane) in _sections)
            Accordion.RowDefinitions[(int)pane].Height =
                expander.IsExpanded ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;

        // The least height depends on which section is open, and a section opened low in a scrolled
        // panel would otherwise appear below the fold.
        InvalidateMeasure();
        BringOpenSectionIntoView();
    }

    /// <summary>Sizes the accordion to the panel, or taller (so it scrolls) when the headers would leave
    /// the open section too little room (#346). The open section never needs more than one panel height,
    /// so its header and content can always be seen together.</summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        if (!double.IsInfinity(availableSize.Height))
        {
            double headers = 0, tallestHeader = 0;
            bool anyOpen = false;
            foreach (var (expander, _) in _sections)
            {
                if (expander.IsExpanded) { anyOpen = true; continue; }
                expander.Measure(availableSize.WithHeight(double.PositiveInfinity));
                headers += expander.DesiredSize.Height;
                tallestHeader = Math.Max(tallestHeader, expander.DesiredSize.Height);
            }
            double open = anyOpen
                ? Math.Min(tallestHeader + MinOpenContentHeight * FontSize / BaseFontSize, availableSize.Height)
                : 0;
            Accordion.Height = Math.Max(availableSize.Height, headers + open);
        }
        return base.MeasureOverride(availableSize);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FontSizeProperty) InvalidateMeasure();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (e.HeightChanged) BringOpenSectionIntoView();
    }

    // Posted so it runs after the layout pass that gives the section its new height.
    private void BringOpenSectionIntoView()
        => Dispatcher.UIThread.Post(() =>
        {
            foreach (var (expander, _) in _sections)
                if (expander.IsExpanded) expander.BringIntoView();
        }, DispatcherPriority.Loaded);
}
