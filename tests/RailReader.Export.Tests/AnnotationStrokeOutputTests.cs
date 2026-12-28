using RailReader.Cli.Commands;
using RailReader.Core.Models;
using Xunit;

namespace RailReader.Export.Tests;

/// <summary>The annotations JSON must say where one pen stroke ends and the next begins.</summary>
public class AnnotationStrokeOutputTests
{
    private static FreehandAnnotation Ink(List<int>? strokeLengths) => new()
    {
        Points = [new(0, 0), new(1, 1), new(10, 10), new(11, 11), new(12, 12)],
        StrokeLengths = strokeLengths,
    };

    [Fact]
    public void SeveralStrokes_ReportTheirLengths()
    {
        var output = AnnotationsCommand.SerializeAnnotation(Ink([2, 3]));

        Assert.Equal(5, output.Points!.Count);
        Assert.Equal([2, 3], output.StrokeLengths!);
    }

    [Fact]
    public void OneStroke_LeavesTheFieldOut()
        => Assert.Null(AnnotationsCommand.SerializeAnnotation(Ink(null)).StrokeLengths);
}
