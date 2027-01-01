using RailReader.Core.Models;
using RailReader.Core.Services;
using RailReader.Renderer.Skia;
using RailReader2.ViewModels;
using SkiaSharp;
using Xunit;

namespace RailReader.Export.Tests;

/// <summary>The crop the in-app vision model gets (#325): with a page geometry worth correcting, a block
/// on a tilted page comes out level; otherwise the crop is the plain one.</summary>
public sealed class VlmStraightenTests : IDisposable
{
    private const double PageSize = 600; // square, so the geometry's own frame is the page
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"rr-straighten-{Guid.NewGuid():N}.pdf");

    public void Dispose() => File.Delete(_path);

    /// <summary>A page holding one 300 × 40 bar, turned clockwise about the page centre.</summary>
    private (IPdfService Pdf, LayoutBlock Block) TurnedBar(float degrees, int uprightTurns = 0)
    {
        using (TestPdf.Exclusive())
        using (var document = SKDocument.CreatePdf(_path))
        using (var paint = new SKPaint { Color = SKColors.Black })
        {
            var canvas = document.BeginPage((float)PageSize, (float)PageSize);
            canvas.RotateDegrees(degrees, 300, 300);
            canvas.DrawRect(150, 280, 300, 40, paint);
            document.EndPage();
            document.Close();
        }
        var box = SKMatrix.CreateRotationDegrees(degrees, 300, 300).MapRect(new SKRect(150, 280, 450, 320));
        PdfiumResolver.Initialize();
        return (new SkiaPdfServiceFactory().CreatePdfService(_path, null),
            new LayoutBlock { BBox = new BBox(box.Left, box.Top, box.Width, box.Height), UprightTurns = uprightTurns });
    }

    private static byte[] Crop((IPdfService Pdf, LayoutBlock Block) page, PageGeometry? geometry)
    {
        var png = MainWindowViewModel.RenderBlockForVlm(page.Pdf, 0, page.Block, PageSize, PageSize, 0, geometry);
        Assert.NotNull(png);
        return png;
    }

    /// <summary>The slope of the bar's top edge in degrees, measured between a third and two thirds of the
    /// way across the crop.</summary>
    private static double Slope(byte[] png)
    {
        using var image = SKBitmap.Decode(png);
        int left = image.Width / 3, right = image.Width * 2 / 3;
        int Top(int x) => Enumerable.Range(0, image.Height).First(y => image.GetPixel(x, y).Red < 128);
        return Math.Atan2(Top(right) - Top(left), right - left) * 180 / Math.PI;
    }

    // Roll is the rotation that makes the page upright, so the opposite of how it is turned.
    private static PageGeometry Roll(float degrees) => new(degrees, 0.999f, 0, 0, 0);

    [Fact]
    public void WithoutGeometry_TheCropKeepsItsTilt()
        => Assert.InRange(Slope(Crop(TurnedBar(6), null)), 5, 7);

    [Fact]
    public void ATiltedBlock_ComesOutLevel()
        => Assert.InRange(Slope(Crop(TurnedBar(6), Roll(-6))), -0.5, 0.5);

    [Fact]
    public void ATiltBelowTheGate_LeavesThePlainCrop()
    {
        var page = TurnedBar(1);
        Assert.Equal(Crop(page, null), Crop(page, Roll(-1)));
    }

    [Fact]
    public void ASidewaysAndTiltedPage_IsTurnedOnce()
    {
        // The correction includes the page's quarter turn; applying the block's as well would leave it sideways.
        var png = Crop(TurnedBar(-84, uprightTurns: 1), Roll(84));
        using var image = SKBitmap.Decode(png);
        Assert.True(image.Width > image.Height * 2, $"The bar is still sideways: {image.Width} × {image.Height}.");
        Assert.InRange(Slope(png), -0.5, 0.5);
    }

    [Fact]
    public void ASidewaysPage_IsTurnedExactlyAsBefore()
    {
        var page = TurnedBar(-90, uprightTurns: 1);
        Assert.Equal(Crop(page, null), Crop(page, Roll(90)));
    }
}
