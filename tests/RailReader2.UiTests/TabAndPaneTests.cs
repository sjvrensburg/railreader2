using Avalonia.Input;
using Avalonia.VisualTree;
using RailReader2.Views;

namespace RailReader2.UiTests;

public class TabAndPaneTests
{
    [Fact]
    public void Two_tabs_of_one_file_share_the_document_but_not_the_page() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        var path = app.WritePdf();
        app.Open(path);
        app.Press(PhysicalKey.PageDown);
        UiThread.Wait(app.Vm.DuplicateTab(), "the tab to be duplicated");
        UiThread.Pump();

        Assert.Equal(2, app.Vm.Tabs.Count);
        var (first, second) = (app.Vm.Tabs[0], app.Vm.Tabs[1]);
        Assert.Same(first.State, second.State);
        Assert.Same(second, app.Vm.ActiveTab);

        app.Press(PhysicalKey.PageDown);
        Assert.Equal((1, 2), (first.CurrentPage, second.CurrentPage));

        // Closing one must leave the shared document usable by the other.
        app.Press(PhysicalKey.W, RawInputModifiers.Control);
        Assert.Same(first, Assert.Single(app.Vm.Tabs));
        app.Press(PhysicalKey.PageUp);
        Assert.Equal(0, first.CurrentPage);

        app.Press(PhysicalKey.W, RawInputModifiers.Control);
        Assert.Empty(app.Vm.Tabs);
        Assert.Null(app.Vm.ActiveTab);
    });

    [Fact]
    public void Tabs_of_different_files_are_separate_documents() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        app.Open(app.WritePdf(pages: 2));
        app.Open(app.WritePdf(pages: 4));
        Assert.NotSame(app.Vm.Tabs[0].State, app.Vm.Tabs[1].State);
        Assert.Equal(4, app.Tab.PageCount);

        app.Press(PhysicalKey.Tab, RawInputModifiers.Control);
        Assert.Equal(2, app.Tab.PageCount);
    });

    [Fact]
    public void A_split_pane_turns_its_own_pages_and_closes() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        app.Open(app.WritePdf());
        int Panes() => app.Window.GetVisualDescendants().OfType<DocumentView>().Count();
        Assert.Equal(1, Panes());

        app.Press(PhysicalKey.Backslash, RawInputModifiers.Control);
        Assert.Equal(2, Panes());
        Assert.Single(app.Vm.Tabs);
        var pane = app.Vm.Controller.FocusedViewport!;
        Assert.NotSame(app.Tab.Viewport, pane);
        Assert.Same(app.Tab.State, pane.Owner);

        app.Press(PhysicalKey.PageDown);
        Assert.Equal((0, 1), (app.Tab.CurrentPage, pane.CurrentPage));

        app.Press(PhysicalKey.Backslash, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Equal(1, Panes());
        Assert.Same(app.Tab.Viewport, app.Vm.Controller.FocusedViewport);
    });
}
