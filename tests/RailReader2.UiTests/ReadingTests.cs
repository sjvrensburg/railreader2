using Avalonia.Input;
using RailReader2.Views;

namespace RailReader2.UiTests;

public class ReadingTests
{
    [Fact]
    public void Page_keys_turn_pages_and_stop_at_the_ends() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        app.Open(app.WritePdf(pages: 3));
        Assert.Equal(3, app.Tab.PageCount);
        Assert.Equal(0, app.Tab.CurrentPage);

        app.Press(PhysicalKey.PageDown);
        Assert.Equal(1, app.Tab.CurrentPage);
        app.Press(PhysicalKey.PageDown);
        app.Press(PhysicalKey.PageDown);
        Assert.Equal(2, app.Tab.CurrentPage);

        app.Press(PhysicalKey.PageUp);
        Assert.Equal(1, app.Tab.CurrentPage);
        app.Press(PhysicalKey.Home, RawInputModifiers.Control);
        Assert.Equal(0, app.Tab.CurrentPage);
        app.Press(PhysicalKey.PageUp);
        Assert.Equal(0, app.Tab.CurrentPage);
    });

    [Fact]
    public void Zooming_in_starts_rail_mode_and_resetting_the_zoom_leaves_it() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        app.Open(app.WritePdf());
        UiThread.WaitFor(() => app.Tab.AnalysisCache.ContainsKey(0), "the page to be analysed");
        Assert.False(app.Tab.Rail.Active);

        for (int i = 0; i < 30 && app.Tab.Camera.Zoom <= app.Tab.Rail.ZoomThreshold; i++)
            app.Press(PhysicalKey.Equal);
        UiThread.WaitFor(() => app.Tab.Rail.Active, "rail mode to start");

        var before = (app.Tab.Rail.CurrentBlock, app.Tab.Rail.CurrentLine);
        app.Press(PhysicalKey.ArrowDown);
        UiThread.WaitFor(() => (app.Tab.Rail.CurrentBlock, app.Tab.Rail.CurrentLine) != before, "the rail to move down a line");
        Assert.Equal(0, app.Tab.CurrentPage);

        app.Press(PhysicalKey.Digit0);
        UiThread.WaitFor(() => !app.Tab.Rail.Active, "rail mode to end");
    });
}
