using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using RailReader.Core.Models;
using RailReader.Core.Services;
using RailReader2.ViewModels;

namespace RailReader2.Views;

public partial class MenuBarView : UserControl
{
    private MainWindowViewModel? _vm;

    public MenuBarView() => InitializeComponent();

    private MainWindowViewModel? Vm => _vm;

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        _vm = DataContext as MainWindowViewModel;
        UpdateRecentFiles();
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmPropertyChanged;
            _vm.RecentFilesChanged += UpdateRecentFiles;
        }
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.RecentFilesChanged -= UpdateRecentFiles;
        }
        base.OnUnloaded(e);
    }

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(MainWindowViewModel.ActiveTab))
            UpdateRecentFiles();
    }

    private void UpdateRecentFiles()
    {
        var menu = this.FindControl<MenuItem>("RecentFilesMenu");
        if (menu is null) return;

        menu.Items.Clear();
        var vm = Vm;
        var files = vm?.AppConfig.RecentFiles;
        if (files is null || files.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = "(No recent files)", IsEnabled = false });
            return;
        }
        // "Remove from Recent" (#303) lists every entry, missing files included, so a stale entry can go too.
        var remove = new MenuItem { Header = "_Remove from Recent" };
        foreach (var entry in files)
        {
            var filePath = entry.FilePath;
            if (string.IsNullOrEmpty(filePath)) continue;
            var label = RecentLabel(filePath);
            var removeItem = new MenuItem { Header = label };
            AutomationProperties.SetName(removeItem, $"Remove {label} from recent files");
            removeItem.Click += (_, _) => vm!.RemoveRecentFile(filePath);
            remove.Items.Add(removeItem);

            if (!System.IO.File.Exists(filePath)) continue;
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => vm!.FireAndForget(vm.OpenDocument(filePath), nameof(vm.OpenDocument));
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0)
            menu.Items.Add(new MenuItem { Header = "(No recent files)", IsEnabled = false });
        if (remove.Items.Count > 0)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(remove);
        }
    }

    // A literal underscore in a file name must not become an access key.
    private static string RecentLabel(string filePath)
        => $"{System.IO.Path.GetFileName(filePath)}  ({System.IO.Path.GetDirectoryName(filePath)})".Replace("_", "__");

    private void OnCloseTab(object? s, RoutedEventArgs e) => Vm?.CloseTab(Vm.ActiveTabIndex);

    private void OnQuit(object? s, RoutedEventArgs e)
    {
        // VisualRoot resolves to null when invoked from the menu popup, so close the main
        // window via the application lifetime instead (mirrors what Ctrl+Q does).
        if (Avalonia.Application.Current?.ApplicationLifetime
            is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop
            && desktop.MainWindow is { } window)
            window.Close();
    }

    private void OnZoomIn(object? s, RoutedEventArgs e) => Vm?.HandleZoomKey(true);
    private void OnZoomOut(object? s, RoutedEventArgs e) => Vm?.HandleZoomKey(false);
    private void OnResetZoom(object? s, RoutedEventArgs e) => Vm?.HandleResetZoom();

    private void OnToggleOutline(object? s, RoutedEventArgs e)
    { if (Vm is { } vm) vm.ShowOutline = !vm.ShowOutline; }

    // Side-panel pane navigation (View > Side Panel) — shows the panel and switches tab.
    private void OnShowOutlinePane(object? s, RoutedEventArgs e) => Vm?.ShowPane(SidePane.Outline);
    private void OnShowBookmarksPane(object? s, RoutedEventArgs e) => Vm?.ShowPane(SidePane.Bookmarks);
    private void OnShowIndexPane(object? s, RoutedEventArgs e) => Vm?.ShowPane(SidePane.Index);
    private void OnShowCommentsPane(object? s, RoutedEventArgs e) => Vm?.ShowPane(SidePane.Comments);
    private void OnShowPortalsPane(object? s, RoutedEventArgs e) => Vm?.ShowPane(SidePane.Portals);
    private void OnShowSearchPane(object? s, RoutedEventArgs e)
    { if (Vm is { } vm) { vm.ShowOutline = true; vm.OpenSearch(); } }
    private void OnHidePanel(object? s, RoutedEventArgs e)
    { if (Vm is { } vm) vm.ShowOutline = false; }

    // Split editor / tear-off panes (the VM raises these to MainWindow, which owns the pane views).
    private void OnSplitRight(object? s, RoutedEventArgs e) => Vm?.RequestSplitRight();
    private void OnMoveSurfaceToWindow(object? s, RoutedEventArgs e) => Vm?.RequestMoveSurfaceToWindow();
    private void OnCloseSurface(object? s, RoutedEventArgs e) => Vm?.RequestCloseSurface();
    private void OnCloseExtraSurfaces(object? s, RoutedEventArgs e) => Vm?.RequestCloseExtraSurfaces();

    private void OnToggleMinimap(object? s, RoutedEventArgs e)
    { if (Vm is { } vm) vm.ShowMinimap = !vm.ShowMinimap; }
    private void OnToggleFullscreen(object? s, RoutedEventArgs e)
    { if (Vm is { } vm) vm.IsFullScreen = !vm.IsFullScreen; }
    private void OnToggleDebug(object? s, RoutedEventArgs e)
    {
        if (Vm?.ActiveTab is { } tab)
        {
            tab.DebugOverlay = !tab.DebugOverlay;
            Vm.InvalidateCanvas();
        }
    }

    // View rotation (quarter-turns for sideways scans/tables — Core 0.47.0).
    private void OnRotateClockwise(object? s, RoutedEventArgs e) => Vm?.RotateViewClockwise();
    private void OnRotateCounterClockwise(object? s, RoutedEventArgs e) => Vm?.RotateViewCounterClockwise();
    private void OnResetRotation(object? s, RoutedEventArgs e) => Vm?.ResetViewRotation();

    private void OnEffectNone(object? s, RoutedEventArgs e) => Vm?.SetColourEffect(ColourEffect.None);
    private void OnEffectHighContrast(object? s, RoutedEventArgs e) => Vm?.SetColourEffect(ColourEffect.HighContrast);
    private void OnEffectHighVisibility(object? s, RoutedEventArgs e) => Vm?.SetColourEffect(ColourEffect.HighVisibility);
    private void OnEffectAmber(object? s, RoutedEventArgs e) => Vm?.SetColourEffect(ColourEffect.Amber);
    private void OnEffectInvert(object? s, RoutedEventArgs e) => Vm?.SetColourEffect(ColourEffect.Invert);

    private void OnGoToPage(object? s, RoutedEventArgs e)
    { if (Vm is { } vm) vm.ShowGoToPage = true; }

    private void OnNavigateBack(object? s, RoutedEventArgs e) => Vm?.NavigateBack();
    private void OnNavigateForward(object? s, RoutedEventArgs e) => Vm?.NavigateForward();
    private void OnPrevPage(object? s, RoutedEventArgs e) => Vm?.StepPage(-1);
    private void OnNextPage(object? s, RoutedEventArgs e) => Vm?.StepPage(+1);
    private void OnFirstPage(object? s, RoutedEventArgs e) => Vm?.GoToPage(0);
    private void OnLastPage(object? s, RoutedEventArgs e)
    { if (Vm?.ActiveTab is { } tab) Vm.GoToPage(tab.PageCount - 1); }

    // Semantic rail jumps (next / previous block of a role).
    private void OnNextHeading(object? s, RoutedEventArgs e) => Vm?.JumpToRole(BlockRole.Heading);
    private void OnNextFigure(object? s, RoutedEventArgs e) => Vm?.JumpToRole(BlockRole.Figure);
    private void OnNextTable(object? s, RoutedEventArgs e) => Vm?.JumpToRole(BlockRole.Table);
    private void OnNextEquation(object? s, RoutedEventArgs e) => Vm?.JumpToRole(BlockRole.DisplayMath);
    private void OnPrevHeading(object? s, RoutedEventArgs e) => Vm?.JumpToRole(BlockRole.Heading, forward: false);
    private void OnPrevFigure(object? s, RoutedEventArgs e) => Vm?.JumpToRole(BlockRole.Figure, forward: false);
    private void OnPrevTable(object? s, RoutedEventArgs e) => Vm?.JumpToRole(BlockRole.Table, forward: false);
    private void OnPrevEquation(object? s, RoutedEventArgs e) => Vm?.JumpToRole(BlockRole.DisplayMath, forward: false);

    private void OnShowSettings(object? s, RoutedEventArgs e)
    { if (Vm is { } vm) vm.ShowSettings = true; }
    private void OnShowShortcuts(object? s, RoutedEventArgs e)
    { if (Vm is { } vm) vm.ShowShortcuts = true; }
    private void OnShowAbout(object? s, RoutedEventArgs e)
    { if (Vm is { } vm) vm.ShowAbout = true; }
    private void OnCheckForUpdates(object? s, RoutedEventArgs e) => Vm?.CheckForUpdates();

    // Edit menu handlers
    private void OnShowFind(object? s, RoutedEventArgs e) => Vm?.OpenSearch();
    private void OnShowLibrary(object? s, RoutedEventArgs e) => Vm?.ShowLibrary();
    private void OnFindNext(object? s, RoutedEventArgs e) => Vm?.NextMatch();
    private void OnFindPrevious(object? s, RoutedEventArgs e) => Vm?.PreviousMatch();
    private void OnToggleAnnotationMode(object? s, RoutedEventArgs e) => Vm?.ToggleAnnotationMode();
    private void OnUndo(object? s, RoutedEventArgs e) => Vm?.UndoAnnotation();
    private void OnRedo(object? s, RoutedEventArgs e) => Vm?.RedoAnnotation();
    private void OnCut(object? s, RoutedEventArgs e) => Vm?.CutSelectedAnnotation();
    private void OnCopy(object? s, RoutedEventArgs e) => Vm?.CopySelection();
    private void OnPaste(object? s, RoutedEventArgs e) => Vm?.FireAndForget(Vm.PasteAsync(), nameof(Vm.PasteAsync));
    private void OnDeleteAnnotation(object? s, RoutedEventArgs e) => Vm?.DeleteSelectedAnnotation();
    private void OnReplyToComment(object? s, RoutedEventArgs e) => Vm?.ReplyToSelectedAnnotation();
    private void OnEditComment(object? s, RoutedEventArgs e) => Vm?.EditSelectedAnnotationComment();
    // Rebuilt on open so the checked entry follows the current selection; the submenu is the
    // same one the viewport's right-click offers.
    private void OnAnnotationColourMenuOpened(object? s, RoutedEventArgs e)
    {
        if (Vm is { } vm)
            ViewportPanel.FillAnnotationColourItems(AnnotationColourMenu, vm, vm.SelectedAnnotation);
    }
    private void OnMergeSelectedHighlight(object? s, RoutedEventArgs e) => Vm?.MergeSelectedTextMarkup();
    private void OnMergePageHighlights(object? s, RoutedEventArgs e) => Vm?.MergePageTextMarkup();
    private void OnCopyBlockAsLatex(object? s, RoutedEventArgs e)
    {
        if (Vm is { } vm) vm.FireAndForget(vm.CopyBlockAsLatex(), nameof(vm.CopyBlockAsLatex));
    }
    private void OnCopyBlockAsMarkdown(object? s, RoutedEventArgs e)
    {
        if (Vm is { } vm) vm.FireAndForget(vm.CopyCurrentBlock(VlmService.BlockAction.Markdown), nameof(vm.CopyCurrentBlock));
    }
    private void OnCopyBlockAsDescription(object? s, RoutedEventArgs e)
    {
        if (Vm is { } vm) vm.FireAndForget(vm.CopyCurrentBlock(VlmService.BlockAction.Description), nameof(vm.CopyCurrentBlock));
    }
    private void OnCopyBlockAsImage(object? s, RoutedEventArgs e)
    {
        if (Vm is { } vm) vm.FireAndForget(vm.CopyCurrentBlockAsImage(), nameof(vm.CopyCurrentBlockAsImage));
    }

    // Rail menu — rail-reading toggles + bookmark (mirror the R/P/J/F/H/B keyboard shortcuts so
    // they are discoverable and AT-SPI-actionable by name; the keys themselves are display-only here).
    private void OnStartRailHere(object? s, RoutedEventArgs e) => Vm?.StartRailHere();
    private void OnToggleReadingGuide(object? s, RoutedEventArgs e) => Vm?.ToggleReadingGuideMode();
    private void OnRotateToReadBlock(object? s, RoutedEventArgs e) => Vm?.RotateToReadBlock();
    private void OnToggleAutoScroll(object? s, RoutedEventArgs e) => Vm?.ToggleAutoScrollExclusive();
    private void OnToggleJumpMode(object? s, RoutedEventArgs e) => Vm?.ToggleJumpModeExclusive();
    private void OnToggleLineFocusDim(object? s, RoutedEventArgs e) => Vm?.ToggleLineFocusBlur();
    private void OnToggleLineHighlightMenu(object? s, RoutedEventArgs e) => Vm?.ToggleLineHighlight();
    private void OnAddBookmark(object? s, RoutedEventArgs e)
    { if (Vm is { } vm) vm.ShowBookmarkDialog = true; }
}
