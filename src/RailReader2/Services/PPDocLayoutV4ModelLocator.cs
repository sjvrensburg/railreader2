using RailReader.Core.Services;

namespace RailReader2.Services;

/// <summary>
/// Finds a PP-DocLayoutV4 model on disk for the CPU path: the backbone-INT8 file first (the CPU
/// model), then the FP32 file (the GPU model), so a user who downloaded only the GPU model still
/// gets V4 on CPU. Neither ships with installers — see <c>docs/pp-doclayoutv4.md</c>.
/// </summary>
public static class PPDocLayoutV4ModelLocator
{
    public static string FileName => LayoutModelRegistry.PPDocLayoutV4Int8.FileName;

    /// <summary>The model file found and the descriptor it belongs to, or null if neither is on disk.</summary>
    public static (string Path, LayoutModelDescriptor Descriptor)? Find()
    {
        foreach (var desc in new[] { LayoutModelRegistry.PPDocLayoutV4Int8, LayoutModelRegistry.PPDocLayoutV4 })
        {
            if (LayoutModelLocator.FindModelPath(desc) is { } path)
                return (path, desc);
        }
        return null;
    }
}
