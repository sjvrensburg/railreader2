using System.Runtime.Intrinsics.X86;
using RailReader.Core.Models;
using RailReader.Core.Services;

namespace RailReader2.Services;

/// <summary>
/// Which layout-model files may run on this computer's CPU, shared by the app and the CLI so they
/// can't disagree. Docling Heron's INT8 file is wrong on an x86-64 CPU without VNNI (Intel before Ice
/// Lake, AMD before Zen 4): it reports no equations, captions, algorithms or titles, with no error
/// (RailReaderCore#243). There Heron means its FP32 file, and a reader without that file gets
/// PP-DocLayoutV4 INT8, which release packages bundle and which holds up on such CPUs.
/// </summary>
public static class LayoutCpuModels
{
    /// <summary>Set to 1 to behave as on a CPU without VNNI (testing).</summary>
    public const string SimulateVariable = "RR_ASSUME_NO_VNNI";

    /// <summary>Whether Heron INT8 can be trusted here. Core has the same check
    /// (<c>LayoutModelRegistry.CpuSupportsInt8Safely</c>), but on Windows and macOS it can't see AVX-512
    /// VNNI (Zen 4, Ice Lake) and would drop INT8 on CPUs that run it correctly; CPUID shows both kinds.</summary>
    public static bool HeronInt8IsSafe { get; } =
        Environment.GetEnvironmentVariable(SimulateVariable) != "1" && Detect();

    private static bool Detect()
    {
        if (!X86Base.IsSupported) return true; // ARM has its own 8-bit dot product
        if (X86Base.CpuId(0, 0).Eax < 7) return false;
        var leaf7 = X86Base.CpuId(7, 0);
        int leaf7Sub1Eax = leaf7.Eax >= 1 ? X86Base.CpuId(7, 1).Eax : 0;
        return HasVnni(leaf7.Ecx, leaf7Sub1Eax, Avx2.IsSupported, Avx512F.IsSupported);
    }

    /// <summary>CPUID leaf 7: AVX-512 VNNI is subleaf 0 ECX bit 11, AVX-VNNI subleaf 1 EAX bit 4. Each counts
    /// only when the runtime (so the OS) supports the register width it needs.</summary>
    internal static bool HasVnni(int leaf7Ecx, int leaf7Sub1Eax, bool avx2, bool avx512)
        => (avx512 && (leaf7Ecx & (1 << 11)) != 0) || (avx2 && (leaf7Sub1Eax & (1 << 4)) != 0);

    /// <summary>The files that can serve <paramref name="architecture"/> on the CPU, best first. The first is
    /// the one to download. Heron INT8 is left out where it is unsafe.</summary>
    public static IReadOnlyList<LayoutModelDescriptor> FilesFor(LayoutModelArchitecture architecture, bool heronInt8IsSafe)
        => architecture switch
        {
            LayoutModelArchitecture.Heron => heronInt8IsSafe
                ? [LayoutModelRegistry.HeronInt8, LayoutModelRegistry.Heron]
                : [LayoutModelRegistry.Heron],
            LayoutModelArchitecture.PPDocLayoutV4 => [LayoutModelRegistry.PPDocLayoutV4Int8, LayoutModelRegistry.PPDocLayoutV4],
            LayoutModelArchitecture.PPDocLayoutS => [LayoutModelRegistry.PPDocLayoutS],
            _ => [LayoutModelRegistry.PPDocLayoutV3],
        };

    /// <summary>The first of <see cref="FilesFor"/> on disk, or null.</summary>
    public static (string Path, LayoutModelDescriptor Descriptor)? Locate(LayoutModelArchitecture architecture)
        => Locate(architecture, HeronInt8IsSafe, LayoutModelLocator.FindModelPath);

    internal static (string Path, LayoutModelDescriptor Descriptor)? Locate(LayoutModelArchitecture architecture,
        bool heronInt8IsSafe, Func<LayoutModelDescriptor, string?> find)
    {
        foreach (var desc in FilesFor(architecture, heronInt8IsSafe))
            if (find(desc) is { } path) return (path, desc);
        return null;
    }

    /// <summary>Heron INT8 where it is unsafe but is the only model on disk: headings and text are still
    /// found, which beats having no model. Null where INT8 is safe (<see cref="Locate(LayoutModelArchitecture)"/>
    /// already offers it) or missing.</summary>
    public static (string Path, LayoutModelDescriptor Descriptor)? LocateLastResort()
        => LocateLastResort(HeronInt8IsSafe, LayoutModelLocator.FindModelPath);

    internal static (string Path, LayoutModelDescriptor Descriptor)? LocateLastResort(bool heronInt8IsSafe,
        Func<LayoutModelDescriptor, string?> find)
        => !heronInt8IsSafe && find(LayoutModelRegistry.HeronInt8) is { } path ? (path, LayoutModelRegistry.HeronInt8) : null;
}
