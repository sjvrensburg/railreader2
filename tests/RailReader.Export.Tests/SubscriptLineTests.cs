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
    {
        string path = Path.Combine(Path.GetTempPath(), $"rr-subscript-{Guid.NewGuid():N}.pdf");
        try
        {
            WritePdf(path);
            PdfiumResolver.Initialize();
            var chars = new SkiaPdfServiceFactory().CreatePdfTextService().ExtractPageText(File.ReadAllBytes(path), 0).CharBoxes;
            Assert.NotEmpty(chars);

            var lines = LineDetector.DetectLines(
                new LayoutBlock { BBox = new BBox(35, 80, 520, 60), Role = BlockRole.Text }, chars, [], 0, 0, 1, 1);

            Assert.Equal(2, lines.Count);
        }
        finally { File.Delete(path); }
    }

    private static void WritePdf(string path)
    {
        using var gate = TestPdf.Exclusive();
        using var document = SKDocument.CreatePdf(path);
        using var font = new SKFont(SKTypeface.Default, 10);
        using var small = new SKFont(SKTypeface.Default, 6);
        using var paint = new SKPaint { Color = SKColors.Black };
        var canvas = document.BeginPage(612, 792);
        const string before = "none none none none none none", after = " none none none none none none";
        for (int line = 0; line < 2; line++)
        {
            float x = 40, y = 100 + line * 16;
            canvas.DrawText(before, x, y, font, paint);
            x += font.MeasureText(before);
            canvas.DrawText("1,n", x, y + 3, small, paint);
            canvas.DrawText(after, x + small.MeasureText("1,n"), y, font, paint);
        }
        document.EndPage();
        document.Close();
    }
}
