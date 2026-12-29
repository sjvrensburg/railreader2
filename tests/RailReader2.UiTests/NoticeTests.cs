using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using RailReader2.ViewModels;
using RailReader2.Views;

namespace RailReader2.UiTests;

public class NoticeTests
{
    private static List<string?> Cards(AppSession app) => app.Find<NoticesView>().GetVisualDescendants().OfType<Border>()
        .Where(b => b.Classes.Contains("notice")).Select(Avalonia.Automation.AutomationProperties.GetName).ToList();

    [Fact]
    public void A_file_that_cannot_be_opened_leaves_a_card_until_it_is_closed() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        UiThread.Wait(app.Vm.OpenDocument("/no/such/file.pdf"), "the open to fail");
        UiThread.Pump();
        Assert.Contains("file.pdf", Assert.Single(Cards(app)));

        Click(app, app.Find<NoticesView>().GetVisualDescendants().OfType<Button>().Last());
        Assert.Empty(Cards(app));
        Assert.Empty(app.Vm.Notices);
    });

    [Fact]
    public void Passing_cards_go_by_themselves_unless_pointed_at() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        var normal = MainWindowViewModel.InfoNoticeDuration;
        MainWindowViewModel.InfoNoticeDuration = TimeSpan.FromMilliseconds(300);
        try
        {
            app.Vm.ShowNotice("Failed", NoticeKind.Error);
            app.Vm.ShowNotice("Passing");
            UiThread.Pump(3);
            var card = app.Find<NoticesView>().GetVisualDescendants().OfType<Border>().Last(b => b.Classes.Contains("notice"));
            app.Window.MouseMove(Centre(app, card));
            Thread.Sleep(500);
            UiThread.Pump();
            Assert.Equal(2, Cards(app).Count);

            app.Window.MouseMove(new Point(app.Window.Width - 5, 200));
            UiThread.WaitFor(() => Cards(app).Count == 1, "the passing card to go");
            Assert.Equal("Error: Failed", Cards(app)[0]);
        }
        finally { MainWindowViewModel.InfoNoticeDuration = normal; }
    });

    [Fact]
    public void Repeats_do_not_pile_up_and_passing_cards_make_room_first() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        app.Vm.ShowNotice("Failed", NoticeKind.Error);
        for (int i = 0; i < 3; i++) app.Vm.ShowNotice("Same");
        Assert.Equal(2, app.Vm.Notices.Count);
        for (int i = 0; i < 10; i++) app.Vm.ShowNotice($"Number {i}");
        Assert.Equal(MainWindowViewModel.MaxNotices, app.Vm.Notices.Count);
        Assert.Equal("Failed", app.Vm.Notices[0].Message);
        Assert.Equal("Number 9", app.Vm.Notices[^1].Message);
    });

    [Fact]
    public void An_action_runs_once_closes_its_card_and_gives_the_keyboard_back() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        app.Open(app.WritePdf());
        int runs = 0;
        app.Vm.ShowNotice("Undo?", NoticeKind.Info, new MainWindowViewModel.ToastButton("Undo", () => runs++));
        UiThread.Pump();
        Click(app, app.Find<NoticesView>().GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("link")));
        Assert.Equal(1, runs);
        Assert.Empty(Cards(app));
        app.Press(PhysicalKey.PageDown);
        Assert.Equal(1, app.Tab.CurrentPage);
    });

    // The corner of the page must work as before when no card is there, and beside the cards when some are.
    [Fact]
    public void Cards_take_no_clicks_outside_themselves() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        app.Open(app.WritePdf());
        var host = app.Find<NoticesView>();
        var corner = host.TranslatePoint(new Point(4, host.Bounds.Height - 4), app.Window)!.Value;
        Assert.False(host.IsVisualAncestorOf((Visual)app.Window.InputHitTest(corner)!));
        app.Vm.ShowNotice("A card");
        UiThread.Pump();
        var beside = host.TranslatePoint(new Point(host.Bounds.Width * 0.7, host.Bounds.Height - 20), app.Window)!.Value;
        Assert.False(host.IsVisualAncestorOf((Visual)app.Window.InputHitTest(beside)!));
    });

    [Fact]
    public void Fullscreen_shows_toasts_as_a_card() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        app.Open(app.WritePdf());
        app.Vm.ShowStatusToast("Colour: Sepia");
        UiThread.Pump(3);
        Assert.Empty(Cards(app));
        app.Vm.IsFullScreen = true;
        UiThread.Pump(3);
        Assert.Equal("Colour: Sepia", Assert.Single(Cards(app)));
        app.Vm.IsFullScreen = false;
        UiThread.Pump(3);
        Assert.Empty(Cards(app));
    });

    private static Point Centre(AppSession app, Control c)
        => c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), app.Window)!.Value;

    private static void Click(AppSession app, Control c)
    {
        var at = Centre(app, c);
        app.Window.MouseMove(at);
        app.Window.MouseDown(at, MouseButton.Left);
        app.Window.MouseUp(at, MouseButton.Left);
        UiThread.Pump();
    }
}
