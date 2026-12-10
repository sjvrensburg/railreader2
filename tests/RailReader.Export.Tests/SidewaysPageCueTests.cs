using RailReader.Core.Models;
using RailReader2.ViewModels;
using Xunit;

namespace RailReader.Export.Tests;

/// <summary>The page-level sideways cue (#324): when PP-DocLayoutV4's page geometry and the page's
/// blocks agree that the page is turned, <see cref="MainWindowViewModel.SidewaysPageTurns"/> names the
/// clockwise quarter turns that read it upright.</summary>
public class SidewaysPageCueTests
{
    private static PageAnalysis Page(PageGeometry? geometry, params int[] blockTurns) => new()
    {
        PageWidth = 612,
        PageHeight = 792,
        Geometry = geometry,
        Blocks = blockTurns.Select(t => new LayoutBlock { UprightTurns = t }).ToList(),
    };

    // Roll is the rectifying rotation: -90° → three clockwise quarter turns, +90° → one.
    private static PageGeometry Turned(float roll, float confidence = 0.999f) => new(roll, confidence, 0, 0, 0);

    [Fact]
    public void NoGeometry_NoCue() => Assert.Null(MainWindowViewModel.SidewaysPageTurns(Page(null, 1, 1, 1)));

    [Fact]
    public void UprightPage_NoCue() => Assert.Null(MainWindowViewModel.SidewaysPageTurns(Page(Turned(-0.2f), 0, 0, 1)));

    [Theory]
    [InlineData(-90.3f, 3)]
    [InlineData(89.7f, 1)]
    [InlineData(179.5f, 2)]
    public void TurnedPage_BlocksAgree_Cues(float roll, int turns)
        => Assert.Equal(turns, MainWindowViewModel.SidewaysPageTurns(Page(Turned(roll), turns, turns, turns, 0)));

    [Fact]
    public void LowConfidence_NoCue()
        => Assert.Null(MainWindowViewModel.SidewaysPageTurns(Page(Turned(89.7f, confidence: 0.5f), 1, 1, 1)));

    [Fact]
    public void TextLayerVetoed_NoCue()
        // Core skips seeding when the page's glyphs read another way, so the blocks stay upright.
        => Assert.Null(MainWindowViewModel.SidewaysPageTurns(Page(Turned(89.7f), 0, 0, 0, 1)));

    [Fact]
    public void BlankPage_NoCue() => Assert.Null(MainWindowViewModel.SidewaysPageTurns(Page(Turned(89.7f))));

    [Fact]
    public void BrokenPrediction_NoCue()
        => Assert.Null(MainWindowViewModel.SidewaysPageTurns(Page(new PageGeometry(float.NaN, 0.999f, 0, 0, 0), 1, 1)));
}
