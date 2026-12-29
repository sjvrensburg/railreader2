using Avalonia;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using RailReader.Core.Models;
using SkiaSharp;

namespace RailReader2.UiTests;

public class PasteImageTests
{
    private static byte[] Png(SKColor colour, int w = 200, int h = 100)
    {
        using var bitmap = new SKBitmap(w, h);
        bitmap.Erase(colour);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static List<Annotation> OnPage(AppSession app, int page = 0)
        => app.Tab.Annotations.Pages.TryGetValue(page, out var list) ? list : [];

    private static void Paste(AppSession app, int expected)
    {
        app.Press(PhysicalKey.V, RawInputModifiers.Control);
        UiThread.WaitFor(() => OnPage(app).Count == expected, $"{expected} annotations after the paste");
    }

    [Fact]
    public void A_copied_picture_is_pasted_moved_undone_and_saved_in_the_PDF() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        var path = app.WritePdf();
        app.Open(path);
        using (var stream = new MemoryStream(Png(SKColors.Red)))
        using (var bitmap = new Bitmap(stream))
        {
            var set = app.Window.Clipboard!.SetBitmapAsync(bitmap); // the real clipboard route
            UiThread.WaitFor(() => set.IsCompleted, "the clipboard");

            app.Press(PhysicalKey.E, RawInputModifiers.Control);
            app.Press(PhysicalKey.Digit3); // a drawing tool, which the paste puts away
            Paste(app, 1);
        }
        var image = Assert.IsType<ImageAnnotation>(OnPage(app)[0]);
        Assert.Same(image, app.Vm.SelectedAnnotation);
        Assert.Equal(2.0, image.W / image.H, 0.01);
        Assert.Equal((200, 100), (image.PixelWidth, image.PixelHeight));

        float x = image.X, y = image.Y;
        var middle = new Point(image.X + image.W / 2, image.Y + image.H / 2);
        app.DragOnPage(middle, middle + new Point(40, 30));
        Assert.Equal(x + 40, image.X, 2.0);
        Assert.Equal(y + 30, image.Y, 2.0);

        app.Press(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(x, image.X, 0.01);
        app.Press(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Empty(OnPage(app));
        app.Press(PhysicalKey.Y, RawInputModifiers.Control);
        Assert.Single(OnPage(app));

        app.Press(PhysicalKey.W, RawInputModifiers.Control);
        app.Open(path);
        var saved = Assert.IsType<ImageAnnotation>(Assert.Single(OnPage(app)));
        Assert.Equal(x, saved.X, 0.1);
        Assert.NotEmpty(saved.Data);
    });

    [Fact]
    public void Whichever_was_copied_last_is_pasted() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        app.Open(app.WritePdf());
        byte[]? clipboard = Png(SKColors.Red);
        app.Vm.ReadClipboardImage = () => Task.FromResult<byte[]?>(clipboard);
        app.Vm.CopyImageToClipboard = png => { clipboard = png; return Task.CompletedTask; };

        app.Press(PhysicalKey.E, RawInputModifiers.Control);
        app.Press(PhysicalKey.Digit3);
        app.DragOnPage(new Point(150, 200), new Point(250, 260));
        app.Press(PhysicalKey.Escape);
        app.Vm.SelectAnnotation(OnPage(app)[0]);
        app.Press(PhysicalKey.C, RawInputModifiers.Control);
        Paste(app, 2);
        Assert.IsType<RectAnnotation>(OnPage(app)[1]); // the picture was there before the copy

        clipboard = Png(SKColors.Blue, 300, 300); // a new screenshot
        Paste(app, 3);
        Assert.Equal(300, Assert.IsType<ImageAnnotation>(OnPage(app)[2]).PixelWidth);

        // A copied picture is one annotation again, with its size kept, not a new picture.
        var image = (ImageAnnotation)OnPage(app)[2];
        (image.W, image.H) = (50, 50);
        app.Press(PhysicalKey.C, RawInputModifiers.Control);
        Assert.Same(image.Data, clipboard);
        Paste(app, 4);
        Assert.Equal(50, Assert.IsType<ImageAnnotation>(OnPage(app)[3]).W);
    });

    [Fact]
    public void Pasting_nothing_or_into_a_rotated_view_says_why() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        app.Open(app.WritePdf());
        byte[]? clipboard = null;
        app.Vm.ReadClipboardImage = () => Task.FromResult(clipboard);
        app.Press(PhysicalKey.V, RawInputModifiers.Control);
        UiThread.WaitFor(() => app.Vm.Notices.Any(n => n.Message.StartsWith("Nothing to paste")), "the notice");

        clipboard = [1, 2, 3]; // not a picture
        app.Vm.DismissAllNotices();
        app.Press(PhysicalKey.V, RawInputModifiers.Control);
        UiThread.WaitFor(() => app.Vm.Notices.Any(n => n.Message.StartsWith("Nothing to paste")), "the notice");

        clipboard = Png(SKColors.Red);
        app.Press(PhysicalKey.R, RawInputModifiers.Control);
        app.Press(PhysicalKey.V, RawInputModifiers.Control);
        UiThread.WaitFor(() => app.Vm.Notices.Any(n => n.Message.Contains("rotated")), "the notice");
        Assert.Empty(OnPage(app));
    });
}
