using RailReader.Core.Models;
using RailReader.Core.Services;
using RailReader2.Services;
using Xunit;

namespace RailReader.Export.Tests;

/// <summary>Heron INT8 is wrong on x86-64 without VNNI (RailReaderCore#243): it must never be picked there
/// while another model is on disk.</summary>
public class LayoutCpuModelsTests
{
    private const int Avx512VnniEcx = 1 << 11, AvxVnniEax = 1 << 4;

    [Theory]
    [InlineData(0, 0, true, false, false)]                       // Zen 3, Skylake: AVX2 only
    [InlineData(Avx512VnniEcx, 0, true, true, true)]             // Zen 4, Ice Lake: AVX-512 VNNI only
    [InlineData(0, AvxVnniEax, true, false, true)]               // Alder Lake: AVX-VNNI only
    [InlineData(Avx512VnniEcx, 0, true, false, false)]           // AVX-512 switched off by the OS
    [InlineData(0, AvxVnniEax, false, false, false)]
    [InlineData(~Avx512VnniEcx, ~AvxVnniEax, true, true, false)] // every other bit
    public void VnniFromCpuid(int ecx, int eax, bool avx2, bool avx512, bool expected)
        => Assert.Equal(expected, LayoutCpuModels.HasVnni(ecx, eax, avx2, avx512));

    private static Func<LayoutModelDescriptor, string?> OnDisk(params LayoutModelDescriptor[] files)
        => d => files.Any(f => f.FileName == d.FileName) ? "/m/" + d.FileName : null;

    [Fact]
    public void SafeCpuPrefersHeronInt8()
    {
        var find = OnDisk(LayoutModelRegistry.HeronInt8, LayoutModelRegistry.Heron);
        Assert.Equal(LayoutModelRegistry.HeronInt8, LayoutCpuModels.Locate(LayoutModelArchitecture.Heron, true, find)!.Value.Descriptor);
        Assert.Null(LayoutCpuModels.LocateLastResort(true, find));
    }

    [Fact]
    public void UnsafeCpuUsesHeronFp32AndNeverInt8()
    {
        var both = OnDisk(LayoutModelRegistry.HeronInt8, LayoutModelRegistry.Heron);
        Assert.Equal(LayoutModelRegistry.Heron, LayoutCpuModels.Locate(LayoutModelArchitecture.Heron, false, both)!.Value.Descriptor);
        Assert.Null(LayoutCpuModels.Locate(LayoutModelArchitecture.Heron, false, OnDisk(LayoutModelRegistry.HeronInt8)));
    }

    [Fact]
    public void UnsafeCpuKeepsInt8OnlyAsLastResort()
    {
        Assert.Equal(LayoutModelRegistry.HeronInt8,
            LayoutCpuModels.LocateLastResort(false, OnDisk(LayoutModelRegistry.HeronInt8))!.Value.Descriptor);
        Assert.Null(LayoutCpuModels.LocateLastResort(false, OnDisk()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void V4RunsItsInt8FileOnAnyCpu(bool safe)
        => Assert.Equal(LayoutModelRegistry.PPDocLayoutV4Int8, LayoutCpuModels.FilesFor(LayoutModelArchitecture.PPDocLayoutV4, safe)[0]);
}
