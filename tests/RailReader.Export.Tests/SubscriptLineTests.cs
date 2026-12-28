using RailReader.Core.Models;
using RailReader.Core.Services;
using RailReader.Renderer.Skia;
using SkiaSharp;
using Xunit;

namespace RailReader.Export.Tests;

/// <summary>The rail must not stop on a subscript as if it were a line (RailReaderCore#259). Runs the real
/// PDFium text extraction, because the fault came from how PDFium describes spaces.</summary>
public class SubscriptLineTests
{
    [Fact]
    public void ASubscriptStaysOnItsLine()
        => Assert.Equal(2, DetectLines(lineGap: 16).Count);

    // A tall letter just under the subscript's comma once pulled the comma into its own line, which then
    // started too high and overlapped the line above (RailReaderCore#264; tight line spacing: #266).
    [Theory]
    [InlineData(13)]
    [InlineData(12)]
    [InlineData(11.5f)]
    public void ASubscriptAboveATallLetterStaysOnItsLine(float lineGap)
    {
        var lines = DetectLines(lineGap, tallLetterUnderComma: true);

        Assert.Equal(2, lines.Count);
        float firstBottom = lines[0].Y + lines[0].Height / 2, secondTop = lines[1].Y - lines[1].Height / 2;
        Assert.True(secondTop >= firstBottom, $"Line 2 starts at {secondTop}, above the end of line 1 at {firstBottom}.");
    }

    /// <summary>The lines found in two lines of low letters, the first with the subscript "1,n" in it.</summary>
    private static List<LineInfo> DetectLines(float lineGap, bool tallLetterUnderComma = false)
    {
        string path = Path.Combine(Path.GetTempPath(), $"rr-subscript-{Guid.NewGuid():N}.pdf");
        try
        {
            WritePdf(path, lineGap, tallLetterUnderComma);
            PdfiumResolver.Initialize();
            var chars = new SkiaPdfServiceFactory().CreatePdfTextService().ExtractPageText(File.ReadAllBytes(path), 0).CharBoxes;
            Assert.NotEmpty(chars);
            return LineDetector.DetectLines(
                new LayoutBlock { BBox = new BBox(35, 80, 520, 60), Role = BlockRole.Text }, chars, [], 0, 0, 1, 1);
        }
        finally { File.Delete(path); }
    }

    private static void WritePdf(string path, float lineGap, bool tallLetterUnderComma)
    {
        using var gate = TestPdf.Exclusive();
        using var document = SKDocument.CreatePdf(path);
        using var font = new SKFont(SKTypeface.Default, 10);
        using var small = new SKFont(SKTypeface.Default, 6);
        using var paint = new SKPaint { Color = SKColors.Black };
        var canvas = document.BeginPage(612, 792);
        const string before = "none none none none none none", after = " none none none none none none";
        float x = 40, y = 100;
        canvas.DrawText(before, x, y, font, paint);
        x += font.MeasureText(before);
        canvas.DrawText("1,n", x, y + 3, small, paint);
        canvas.DrawText(after, x + small.MeasureText("1,n"), y, font, paint);
        canvas.DrawText(before, 40, y + lineGap, font, paint);
        if (tallLetterUnderComma)
            canvas.DrawText("l", x + small.MeasureText("1") + (small.MeasureText(",") - font.MeasureText("l")) / 2, y + lineGap, font, paint);
        document.EndPage();
        document.Close();
    }
}
