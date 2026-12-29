using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using RailReader.Core;
using RailReader.Core.Models;
using RailReader2.Views;
using SkiaSharp;

namespace RailReader2.UiTests;

public class DropImageTests
{
    private static byte[] Png(int w = 200, int h = 100)
    {
        using var bitmap = new SKBitmap(w, h);
        bitmap.Erase(SKColors.Red);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static List<Annotation> OnPage(AppSession app, int page = 0)
        => app.Tab.Annotations.Pages.TryGetValue(page, out var list) ? list : [];

    private static DataTransfer Files(AppSession app, params string[] paths)
    {
        var data = new DataTransfer();
        foreach (var path in paths)
        {
            var file = app.Window.StorageProvider.TryGetFileFromPathAsync(path);
            UiThread.WaitFor(() => file.IsCompleted, "the dragged file");
            data.Add(DataTransferItem.CreateFile(file.Result!));
        }
        return data;
    }

    private static Point InWindow(ViewportPanel panel, Viewport vp, double pageX, double pageY)
        => panel.TranslatePoint(new Point(pageX * vp.Camera.Zoom + vp.Camera.OffsetX, pageY * vp.Camera.Zoom + vp.Camera.OffsetY),
            TopLevel.GetTopLevel(panel)!)!.Value;

    private static void Drag(TopLevel window, Point at, IDataTransfer data, RawDragEventType type)
    {
        window.DragDrop(at, type, data, DragDropEffects.Copy);
        UiThread.Pump();
    }

    private static void Drop(TopLevel window, Point at, IDataTransfer data)
    {
        Drag(window, at, data, RawDragEventType.DragEnter);
        Drag(window, at, data, RawDragEventType.Drop);
    }

    private static string Write(AppSession app, string name, byte[] bytes)
    {
        var path = Path.Combine(Path.GetDirectoryName(app.WritePdf(1))!, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static Point Centre(Annotation a) => a is ImageAnnotation i ? new(i.X + i.W / 2, i.Y + i.H / 2) : default;

    [Fact]
    public void Dropped_files_land_under_the_pointer_and_undo_one_by_one() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        app.Open(app.WritePdf());
        var panel = app.Find<ViewportPanel>("Viewport");
        var at = InWindow(panel, app.Tab.Viewport, 300, 250);
        var hint = app.Find<Border>("DropHint");
        var one = Files(app, Write(app, "photo.png", Png()));

        Drag(app.Window, at, one, RawDragEventType.DragEnter);
        Assert.True(hint.IsVisible);
        Assert.Equal("Drop to place photo.png here", app.Find<TextBlock>("DropHintText").Text);
        Assert.Contains("place", hint.Classes);
        Drag(app.Window, at, one, RawDragEventType.DragLeave);
        Assert.False(hint.IsVisible);

        Drop(app.Window, at, one);
        UiThread.WaitFor(() => OnPage(app).Count == 1, "the dropped image");
        Assert.False(hint.IsVisible);
        Assert.Equal(300, Centre(OnPage(app)[0]).X, 1.0);
        Assert.Equal(250, Centre(OnPage(app)[0]).Y, 1.0);
        Assert.Same(OnPage(app)[0], app.Vm.SelectedAnnotation);

        Drop(app.Window, at, Files(app, Write(app, "a.png", Png(40, 40)), Write(app, "b.PNG", Png(40, 40))));
        UiThread.WaitFor(() => OnPage(app).Count == 3, "both images");
        Assert.True(Centre(OnPage(app)[2]).X > Centre(OnPage(app)[1]).X + 5);
        app.Press(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(2, OnPage(app).Count);
    });

    [Fact]
    public void A_dragged_bitmap_is_placed_too() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        app.Open(app.WritePdf());
        using var stream = new MemoryStream(Png());
        var data = new DataTransfer();
        var item = new DataTransferItem();
        item.SetBitmap(new Bitmap(stream));
        data.Add(item);
        Drop(app.Window, InWindow(app.Find<ViewportPanel>("Viewport"), app.Tab.Viewport, 300, 250), data);
        UiThread.WaitFor(() => OnPage(app).Count == 1, "the dropped image");
        Assert.Equal(200, Assert.IsType<ImageAnnotation>(OnPage(app)[0]).PixelWidth);
    });

    [Fact]
    public void In_a_continuous_view_the_page_under_the_pointer_gets_it() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        app.Vm.AppConfig.ContinuousScroll = true;
        app.Vm.OnConfigChanged();
        app.Open(app.WritePdf());
        var panel = app.Find<ViewportPanel>("Viewport");
        var vp = app.Tab.Viewport;
        // Scroll until the next page shows at the bottom of the view, with the first still the current one.
        var low = new Point(vp.Width / 2, vp.Height - 60);
        for (int i = 0; i < 60 && vp.ResolvePoint(low.X, low.Y).Item1 == 0; i++)
        {
            app.Vm.Controller.HandlePan(0, -40);
            UiThread.Pump();
        }
        var (page, x, y) = vp.ResolvePoint(low.X, low.Y);
        Assert.Equal((0, 1), (vp.CurrentPage, page));

        Drop(app.Window, panel.TranslatePoint(low, app.Window)!.Value, Files(app, Write(app, "photo.png", Png(20, 20))));
        UiThread.WaitFor(() => OnPage(app, 1).Count == 1, "the image on the second page");
        Assert.Empty(OnPage(app));
        Assert.Equal(1, vp.CurrentPage);
        Assert.Equal(x, Centre(OnPage(app, 1)[0]).X, 1.0);
        Assert.Equal(Math.Max(y, 0), Centre(OnPage(app, 1)[0]).Y, 11.0); // clamped to the page near its top edge
    });

    [Fact]
    public void A_drop_goes_to_the_pane_or_window_under_the_pointer() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        app.Open(app.WritePdf());
        app.Press(PhysicalKey.Backslash, RawInputModifiers.Control);
        var second = app.Vm.Controller.FocusedViewport!;
        app.Press(PhysicalKey.PageDown);
        Assert.Equal(1, second.CurrentPage);
        var views = app.Window.GetVisualDescendants().OfType<DocumentView>().ToList();
        var first = views.Single(v => ReferenceEquals(v.SurfaceViewport, app.Tab.Viewport));
        var image = Files(app, Write(app, "photo.png", Png()));

        // The second pane is focused; the drop is on the first, which shows page 1.
        Drop(app.Window, InWindow(first.FindIn<ViewportPanel>("Viewport"), app.Tab.Viewport, 300, 300), image);
        UiThread.WaitFor(() => OnPage(app).Count == 1, "the image on the first pane's page");
        Assert.Same(app.Tab.Viewport, app.Vm.Controller.FocusedViewport);
        Assert.Empty(OnPage(app, 1));

        app.Vm.FocusSurface(views.Single(v => !ReferenceEquals(v, first)), second);
        app.Vm.RequestMoveSurfaceToWindow();
        UiThread.Pump();
        var torn = app.Vm.FocusedSurface as DocumentView;
        Assert.NotNull(torn);
        var window = Assert.IsType<DocumentWindow>(TopLevel.GetTopLevel(torn));
        Drop(window, InWindow(torn.FindIn<ViewportPanel>("Viewport"), second, 300, 300), image);
        UiThread.WaitFor(() => OnPage(app, 1).Count == 1, "the image in the tear-off window");
        window.Close();
    });

    [Fact]
    public void What_cannot_be_placed_says_why() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        var image = Files(app, Write(app, "photo.png", Png()));
        var middle = new Point(550, 400);
        Drag(app.Window, middle, image, RawDragEventType.DragEnter);
        Assert.False(app.Find<Border>("DropHint").IsVisible); // no document yet
        Drag(app.Window, middle, image, RawDragEventType.Drop);
        Assert.Contains(app.Vm.Notices, n => n.Message.Contains("on a page"));

        app.Open(app.WritePdf());
        var at = InWindow(app.Find<ViewportPanel>("Viewport"), app.Tab.Viewport, 300, 250);
        Drop(app.Window, at, Files(app, Write(app, "broken.png", [1, 2, 3])));
        UiThread.WaitFor(() => app.Vm.Notices.Any(n => n.Message.Contains("broken.png")), "the notice");
        Assert.Empty(OnPage(app));

        // A PDF in the same drop wins: it is opened, and nothing is put on the page.
        Drop(app.Window, at, Files(app, Write(app, "photo.png", Png()), app.WritePdf()));
        UiThread.WaitFor(() => app.Vm.Tabs.Count == 2, "the dropped PDF");
        Assert.All(app.Vm.Tabs, t => Assert.Empty(t.Annotations.Pages.Values.SelectMany(l => l)));
    });
}
