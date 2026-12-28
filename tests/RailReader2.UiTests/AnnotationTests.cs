using Avalonia;
using Avalonia.Input;
using RailReader.Core.Models;

namespace RailReader2.UiTests;

public class AnnotationTests
{
    [Fact]
    public void A_drawn_rectangle_can_be_undone_redone_and_is_there_after_reopening() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        var path = app.WritePdf();
        app.Open(path);
        int Count() => app.Tab.Annotations.Pages.TryGetValue(0, out var list) ? list.Count : 0;

        app.Press(PhysicalKey.E, RawInputModifiers.Control);
        app.Press(PhysicalKey.Digit3); // Rectangle
        app.DragOnPage(new Point(150, 200), new Point(350, 300));
        Assert.Equal(1, Count());

        app.Press(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(0, Count());
        app.Press(PhysicalKey.Y, RawInputModifiers.Control);
        Assert.Equal(1, Count());

        app.Press(PhysicalKey.W, RawInputModifiers.Control);
        Assert.Empty(app.Vm.Tabs);
        app.Open(path);

        var rect = Assert.IsType<RectAnnotation>(Assert.Single(app.Tab.Annotations.Pages[0]));
        Assert.Equal(150, rect.X, 2.0);
        Assert.Equal(200, rect.Y, 2.0);
        Assert.Equal(200, rect.W, 2.0);
        Assert.Equal(100, rect.H, 2.0);
    });
}
