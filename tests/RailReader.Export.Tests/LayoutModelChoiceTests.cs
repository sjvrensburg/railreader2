using System.Text.Json;
using RailReader.Cli.Commands;
using RailReader.Core.Models;
using RailReader2.Services;
using Xunit;

namespace RailReader.Export.Tests;

/// <summary>
/// The CLI reads the GUI's custom_layout_model.json through its own mirror enum. If the two drift,
/// the CLI fails to parse the file and silently uses Heron, so pin them together.
/// </summary>
public class LayoutModelChoiceTests
{
    [Fact]
    public void CliEnumMirrorsGuiEnum()
    {
        var gui = Enum.GetValues<BuiltinAnalyzer>().ToDictionary(v => v.ToString(), v => (int)v);
        var cli = Enum.GetValues<LayoutModelChoice.Builtin>().ToDictionary(v => v.ToString(), v => (int)v);
        Assert.Equal(gui.OrderBy(kv => kv.Key), cli.OrderBy(kv => kv.Key));
    }

    [Theory]
    [InlineData(BuiltinAnalyzer.PpDocLayoutV4)]
    [InlineData(BuiltinAnalyzer.PpDocLayoutV3)]
    [InlineData(BuiltinAnalyzer.PpDocLayoutS)]
    [InlineData(BuiltinAnalyzer.Heron)]
    public void CliReadsWhatGuiWrites(BuiltinAnalyzer choice)
    {
        var json = JsonSerializer.Serialize(new CustomLayoutModelConfig { BuiltinAnalyzer = choice },
            CustomLayoutModelJsonContext.Default.CustomLayoutModelConfig);
        var doc = JsonSerializer.Deserialize(json, LayoutModelChoice.LayoutModelChoiceJsonContext.Default.ChoiceDocument);
        Assert.Equal(choice.ToString(), doc!.BuiltinAnalyzer.ToString());
    }

    [Fact]
    public void MigrationFlagRoundTrips()
    {
        var json = JsonSerializer.Serialize(new CustomLayoutModelConfig { V4MigrationOffered = true },
            CustomLayoutModelJsonContext.Default.CustomLayoutModelConfig);
        Assert.Contains("\"v4_migration_offered\": true", json);
        var back = JsonSerializer.Deserialize(json, CustomLayoutModelJsonContext.Default.CustomLayoutModelConfig);
        Assert.True(back!.V4MigrationOffered);
        // A file written before this flag existed reads as "not offered yet".
        var old = JsonSerializer.Deserialize("{\"builtin_analyzer\": \"PpDocLayoutV3\"}",
            CustomLayoutModelJsonContext.Default.CustomLayoutModelConfig);
        Assert.False(old!.V4MigrationOffered);
    }

    [Theory]
    [InlineData(BuiltinAnalyzer.PpDocLayoutV4)]
    [InlineData(BuiltinAnalyzer.PpDocLayoutV3)]
    [InlineData(BuiltinAnalyzer.PpDocLayoutS)]
    [InlineData(BuiltinAnalyzer.Heron)]
    public void FallbackStartsWithChoiceEndsAtBundledHeronAndMatchesCli(BuiltinAnalyzer choice)
    {
        var gui = CustomLayoutModelLoader.FallbackOrder(choice);
        Assert.Equal(choice, gui[0]);
        Assert.Contains(BuiltinAnalyzer.Heron, gui);
        Assert.Equal(gui.Length, gui.Distinct().Count());

        var cli = LayoutModelChoice.FallbackOrder((LayoutModelChoice.Builtin)(int)choice);
        Assert.Equal(gui.Select(g => g.ToString()), cli.Select(c => c.ToString()));
    }

    [Fact]
    public void V4AndV3FallBackToEachOtherBeforeHeron()
    {
        Assert.Equal(BuiltinAnalyzer.PpDocLayoutV3, CustomLayoutModelLoader.FallbackOrder(BuiltinAnalyzer.PpDocLayoutV4)[1]);
        Assert.Equal(BuiltinAnalyzer.PpDocLayoutV4, CustomLayoutModelLoader.FallbackOrder(BuiltinAnalyzer.PpDocLayoutV3)[1]);
    }

    [Fact]
    public void V4DownloadsInt8ForCpuAndFp32ForGpu()
    {
        Assert.Equal("PP-DocLayoutV4-int8.onnx", LayoutModelDownloader.DescriptorFor(BuiltinAnalyzer.PpDocLayoutV4)!.FileName);
        Assert.Equal("PP-DocLayoutV4.onnx", LayoutModelDownloader.GpuDescriptorFor(BuiltinAnalyzer.PpDocLayoutV4)!.FileName);
    }

    [Theory]
    [InlineData(BuiltinAnalyzer.PpDocLayoutV4, true)]
    [InlineData(BuiltinAnalyzer.PpDocLayoutV3, true)]
    [InlineData(BuiltinAnalyzer.Heron, true)]
    [InlineData(BuiltinAnalyzer.PpDocLayoutS, false)]
    public void GpuEligibility(BuiltinAnalyzer choice, bool expected)
        => Assert.Equal(expected, CustomLayoutModelLoader.CanConfigShapeUseGpu(new CustomLayoutModelConfig { BuiltinAnalyzer = choice, Accelerator = AcceleratorPreference.Gpu }));
}
