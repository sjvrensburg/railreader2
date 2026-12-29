using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using RailReader2.ViewModels;

namespace RailReader2.UiTests;

public class FreePanTests
{
    private static void StartRail(AppSession app)
    {
        UiThread.WaitFor(() => app.Tab.AnalysisCache.ContainsKey(0), "the page to be analysed");
        for (int i = 0; i < 30 && app.Tab.Camera.Zoom <= app.Tab.Rail.ZoomThreshold; i++)
            app.Press(PhysicalKey.Equal);
        UiThread.WaitFor(() => app.Tab.Rail.Active, "rail mode to start");
        Settle(app.Tab);
    }

    private static void Settle(TabViewModel tab)
    {
        var last = Camera(tab);
        int still = 0;
        UiThread.WaitFor(() =>
        {
            var now = Camera(tab);
            still = now == last ? still + 1 : 0;
            last = now;
            return still > 60;
        }, "the camera to settle");
    }

    private static (double X, double Y, double Zoom) Camera(TabViewModel tab)
        => (tab.Camera.OffsetX, tab.Camera.OffsetY, tab.Camera.Zoom);

    private static void HoldCtrl(AppSession app)
    {
        app.Window.KeyPressQwerty(PhysicalKey.ControlLeft, RawInputModifiers.Control);
        UiThread.Pump(1);
        Thread.Sleep(1100);
        UiThread.Pump();
    }

    private static void ReleaseCtrl(AppSession app)
    {
        app.Window.KeyReleaseQwerty(PhysicalKey.ControlLeft, RawInputModifiers.None);
        UiThread.Pump();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Free_pan_survives_a_visit_to_another_tab(bool keyboard) => UiThread.Run(() =>
    {
        using var app = new AppSession();
        app.Open(app.WritePdf());
        UiThread.Wait(app.Vm.DuplicateTab(), "the tab to be duplicated");
        app.Vm.SelectTab(0);
        UiThread.Pump();
        StartRail(app);
        var first = app.Tab;
        var reading = Camera(first);

        var banner = app.Find<Border>("FreePanBanner");
        var says = app.Find<TextBlock>("FreePanText");
        Assert.False(banner.IsVisible);
        HoldCtrl(app);
        Assert.True(banner.IsVisible, "nothing says Ctrl was held long enough");
        Assert.Contains("release Ctrl", says.Text);
        Assert.False(first.Rail.Paused);
        ReleaseCtrl(app);
        Assert.True(first.Rail.Paused);
        Assert.Contains("tap Ctrl", says.Text);
        app.Vm.HandlePan(-150, -260);
        UiThread.Pump();
        app.Vm.HandleZoomKey(false);
        Settle(first);
        var panned = Camera(first);
        Assert.NotEqual(reading, panned);

        void Switch(int index)
        {
            if (keyboard)
            {
                app.Window.KeyPressQwerty(PhysicalKey.ControlLeft, RawInputModifiers.Control);
                app.Window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.Control);
                app.Window.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.Control);
                app.Window.KeyReleaseQwerty(PhysicalKey.ControlLeft, RawInputModifiers.None);
            }
            else app.Vm.SelectTab(index);
            UiThread.Pump();
            Assert.Equal(index, app.Vm.ActiveTabIndex);
        }

        Switch(1);
        Assert.False(app.Vm.RailPaused);
        Assert.False(banner.IsVisible);
        Settle(app.Tab);
        Switch(0);
        Settle(first);
        Assert.True(first.Rail.Paused, "free pan ended by itself");
        Assert.Equal(panned, Camera(first));
        Assert.True(banner.IsVisible);

        app.Press(PhysicalKey.ControlLeft, RawInputModifiers.None);
        Settle(first);
        Assert.False(first.Rail.Paused);
        var back = Camera(first);
        Assert.Equal(reading.X, back.X, 1.0);
        Assert.Equal(reading.Y, back.Y, 1.0);
        Assert.Equal(reading.Zoom, back.Zoom, 0.001);
        Assert.False(banner.IsVisible);
    });

    [Fact]
    public void A_shortcut_neither_arms_nor_ends_free_pan() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        app.Open(app.WritePdf());
        StartRail(app);
        var banner = app.Find<Border>("FreePanBanner");

        app.Window.KeyPressQwerty(PhysicalKey.ControlLeft, RawInputModifiers.Control);
        app.Window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        app.Window.KeyReleaseQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Thread.Sleep(1100);
        UiThread.Pump();
        Assert.False(banner.IsVisible);
        ReleaseCtrl(app);
        Assert.False(app.Vm.RailPaused);

        HoldCtrl(app);
        ReleaseCtrl(app);
        Assert.True(app.Vm.RailPaused);
        app.Window.KeyPressQwerty(PhysicalKey.ControlLeft, RawInputModifiers.Control);
        app.Press(PhysicalKey.Z, RawInputModifiers.Control);
        ReleaseCtrl(app);
        Assert.True(app.Vm.RailPaused, "a shortcut ended free pan");
        app.Press(PhysicalKey.ControlLeft);
        Assert.False(app.Vm.RailPaused);
    });

    // A Ctrl-drag's pan ends with the key, wherever the release goes: leaving the tab puts the rail back, and
    // it must have arrived when the tab is shown again (a hidden tab isn't animated).
    [Fact]
    public void Leaving_a_tab_during_a_ctrl_drag_returns_it_to_the_line() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        app.Open(app.WritePdf());
        UiThread.Wait(app.Vm.DuplicateTab(), "the tab to be duplicated");
        app.Vm.SelectTab(0);
        UiThread.Pump();
        StartRail(app);
        var first = app.Tab;
        var reading = Camera(first);

        app.Vm.HandlePan(-150, -260, ctrlHeld: true);
        UiThread.Pump();
        Assert.True(first.Rail.Paused);
        app.Vm.SelectTab(1);
        UiThread.Pump(100);
        app.Vm.SelectTab(0);
        Settle(first);
        Assert.False(first.Rail.Paused);
        var back = Camera(first);
        Assert.Equal(reading.X, back.X, 1.0);
        Assert.Equal(reading.Y, back.Y, 1.0);
    });
}
