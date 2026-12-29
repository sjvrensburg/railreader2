using Avalonia.Controls;
using Avalonia.Interactivity;
using RailReader.Core;
using RailReader.Core.Models;
using RailReader2.ViewModels;

namespace RailReader2.Views;

/// <summary>
/// Bookmarks pane — named bookmarks for the active document plus a "Back to previous
/// location" jump. Refreshes from the ViewModel's <see cref="MainWindowViewModel.BookmarksChanged"/>
/// signal and on document switch.
/// </summary>
public partial class BookmarksView : PaneRefreshView
{
    private MainWindowViewModel? _vm;
    private TabViewModel? _watchedTab;

    public BookmarksView()
    {
        InitializeComponent();
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        Attach(DataContext as MainWindowViewModel);
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        Detach();
        base.OnUnloaded(e);
    }

    private void Attach(MainWindowViewModel? vm)
    {
        Detach();
        _vm = vm;
        if (_vm is null) return;

        _vm.PropertyChanged += OnVmPropertyChanged;
        _vm.BookmarksChanged += RefreshIfVisible;
        _watchedTab = _vm.ActiveTab;
        RefreshIfVisible();
    }

    private void Detach()
    {
        if (_vm is null) return;
        _vm.PropertyChanged -= OnVmPropertyChanged;
        _vm.BookmarksChanged -= RefreshIfVisible;
        _vm = null;
        _watchedTab = null;
    }

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(MainWindowViewModel.CanGoBack))
        {
            UpdateBackButton();
            return;
        }
        if (args.PropertyName != nameof(MainWindowViewModel.ActiveTab)) return;
        // ActiveTab is raised synthetically on every navigation; only rebuild the list on a real
        // tab switch (bookmarks otherwise change via BookmarksChanged). The cheap back-button
        // state still tracks every navigation.
        if (_vm?.ActiveTab != _watchedTab)
        {
            _watchedTab = _vm?.ActiveTab;
            RefreshIfVisible();
        }
        else
        {
            UpdateBackButton();
        }
    }

    protected override void Refresh() => UpdateBookmarkSource();

    private void UpdateBookmarkSource()
    {
        var bookmarks = _vm?.ActiveTab?.Annotations.Bookmarks;
        BookmarkList.ItemsSource = bookmarks is not null ? new List<BookmarkEntry>(bookmarks) : null;
        UpdateBackButton();
    }

    private void UpdateBackButton()
    {
        BackButton.IsVisible = _vm?.Controller.CanGoBack == true;
    }

    private void OnBackClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is not { } vm) return;
        vm.NavigateBack();
        UpdateBackButton();
        vm.RequestViewportFocus();
    }

    private void OnBookmarkClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is not { } vm) return;
        if (sender is not Button { DataContext: BookmarkEntry bm }) return;

        var bookmarks = vm.ActiveTab?.Annotations.Bookmarks;
        if (bookmarks is null) return;

        int index = bookmarks.IndexOf(bm);
        if (index < 0) return;

        vm.NavigateToBookmark(index);
        UpdateBackButton();
        vm.RequestViewportFocus();
    }

    private async void OnAddBookmarkClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (_vm is not { } vm || vm.ActiveTab is not { } tab) return;

            if (TopLevel.GetTopLevel(this) is not Window window) return;

            var dialog = new BookmarkNameDialog(tab.CurrentPage + 1) { FontSize = vm.CurrentFontSize };
            var name = await dialog.ShowDialog<string?>(window);
            if (name is not null)
            {
                bool added = vm.Controller.AddBookmark(name);
                UpdateBookmarkSource();
                vm.ShowStatusToast(added ? $"Bookmark: {name}" : $"Updated bookmark: {name}");
            }
        }
        catch (Exception ex)
        {
            RailReaderLogging.Logger.Error("[Bookmarks] Add bookmark failed", ex);
            _vm?.ShowNotice("Couldn't add the bookmark — see the log.", NoticeKind.Error);
        }
    }

    private async void OnDeleteBookmarkClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        try
        {
            if (_vm is not { } vm) return;
            if (ResolveBookmarkIndex(sender) is not (var bm, _)) return;
            if (TopLevel.GetTopLevel(this) is not Window window) return;

            // Bookmarks have no undo stack, so confirm before the permanent delete.
            var confirm = new ConfirmDialog("Delete bookmark?",
                $"Delete the bookmark “{bm.Name}”? This cannot be undone.", "Delete")
                { FontSize = vm.CurrentFontSize };
            if (await confirm.ShowDialog<bool>(window) != true) return;

            // Re-resolve after the await: the list can change while the dialog is open (a tear-off
            // window still takes the B key), and a stale index would delete a different bookmark.
            int index = vm.ActiveTab?.Annotations.Bookmarks.IndexOf(bm) ?? -1;
            if (index < 0) return;
            vm.Controller.RemoveBookmark(index);
            UpdateBookmarkSource();
            vm.ShowStatusToast($"Bookmark deleted: {bm.Name}");
        }
        catch (Exception ex)
        {
            RailReaderLogging.Logger.Error("[Bookmarks] Delete bookmark failed", ex);
            _vm?.ShowNotice("Couldn't delete the bookmark — see the log.", NoticeKind.Error);
        }
    }

    private async void OnRenameBookmarkClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        try
        {
            if (_vm is not { } vm) return;
            if (ResolveBookmarkIndex(sender) is not (var bm, var index)) return;
            if (TopLevel.GetTopLevel(this) is not Window window) return;

            var dialog = new BookmarkNameDialog(bm.Page + 1) { FontSize = vm.CurrentFontSize };
            dialog.SetName(bm.Name);
            var newName = await dialog.ShowDialog<string?>(window);
            if (newName is not null)
            {
                vm.Controller.RenameBookmark(index, newName);
                UpdateBookmarkSource();
            }
        }
        catch (Exception ex)
        {
            RailReaderLogging.Logger.Error("[Bookmarks] Rename bookmark failed", ex);
        }
    }

    private (BookmarkEntry Entry, int Index)? ResolveBookmarkIndex(object? sender)
    {
        // The Rename/Delete buttons live inside the row DataTemplate, so they inherit the row's
        // BookmarkEntry DataContext directly — no visual-tree walk needed.
        if (sender is not Button { DataContext: BookmarkEntry bm }) return null;
        var bookmarks = _vm?.ActiveTab?.Annotations.Bookmarks;
        if (bookmarks is null) return null;

        int index = bookmarks.IndexOf(bm);
        return index >= 0 ? (bm, index) : null;
    }
}
