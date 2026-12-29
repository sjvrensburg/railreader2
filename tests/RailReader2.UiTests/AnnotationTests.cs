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

    // Spaces with no height once broke a line without descenders into one rectangle per word (RailReaderCore#259).
    [Fact]
    public void A_highlight_over_one_line_is_one_rectangle() => UiThread.Run(() =>
    {
        using var app = new AppSession();
        app.Open(app.WriteLinePdf("HIT THE MILL vix next line"));

        app.Press(PhysicalKey.E, RawInputModifiers.Control);
        app.Press(PhysicalKey.Digit1); // Highlight
        app.DragOnPage(new Point(74, 96), new Point(205, 96));

        var highlight = Assert.IsType<HighlightAnnotation>(Assert.Single(app.Tab.Annotations.Pages[0]));
        var rect = Assert.Single(highlight.Rects);
        Assert.True(rect.W > 100, $"The highlight is only {rect.W} wide.");
    });

    [Theory]
    [InlineData(null, 1)]        // the reader's own
    [InlineData("Reviewer", 2)]  // someone else's stays as it is
    public void Overlapping_highlights_of_one_colour_become_one(string? firstAuthor, int expected) => UiThread.Run(() =>
    {
        using var app = new AppSession();
        app.Open(app.WriteLinePdf("Some ordinary words to read along with here."));
        app.Press(PhysicalKey.E, RawInputModifiers.Control);
        app.Press(PhysicalKey.Digit1); // Highlight
        app.DragOnPage(new Point(74, 96), new Point(180, 96));
        var first = Assert.IsType<HighlightAnnotation>(Assert.Single(app.Tab.Annotations.Pages[0]));
        if (firstAuthor is not null)
        {
            first.Author = firstAuthor;
            first.Source = AnnotationSource.InPdf;
        }
        float width = first.Rects.Sum(r => r.W);

        app.DragOnPage(new Point(150, 96), new Point(260, 96));
        var highlights = app.Tab.Annotations.Pages[0];
        Assert.Equal(expected, highlights.Count);
        if (expected == 1)
            Assert.True(Assert.Single(Assert.IsType<HighlightAnnotation>(highlights[0]).Rects).W > width + 40);
        else
            Assert.Contains(first, highlights);
    });
}
