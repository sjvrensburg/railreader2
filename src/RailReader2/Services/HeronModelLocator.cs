using RailReader.Core.Services;

namespace RailReader2.Services;

/// <summary>
/// Finds the Docling Heron ONNX file on disk. The Heron model is the default
/// layout detector (~66 MB INT8, Apache-2.0) — users download it separately.
/// See <c>docs/heron-layout-model.md</c> for the recommended install locations.
/// </summary>
public static class HeronModelLocator
{
    public const string FileName = "docling-layout-heron-int8.onnx";

    /// <summary>
    /// Legacy filename used before v3.14. Probed as a fallback so existing
    /// users who downloaded the FP32 model aren't silently downgraded.
    /// </summary>
    private const string LegacyFileName = "docling-layout-heron.onnx";

    public static string? FindModelPath()
        => FindInt8Path() ?? FindLegacyFp32Path();

    /// <summary>The INT8 model — Heron's real CPU model.</summary>
    public static string? FindInt8Path() => LayoutModelLocator.FindModelPath(FileName);

    /// <summary>
    /// The legacy filename, which is also the FP32 model's: what <c>download-model.sh heron-gpu</c>
    /// and the Download GPU model button install. Runs on CPU too (slower), so it still counts as
    /// "a Heron model is on disk", but it must be loaded with the FP32 descriptor, and it doesn't
    /// stand in for the INT8 file when deciding what to download.
    /// </summary>
    public static string? FindLegacyFp32Path() => LayoutModelLocator.FindModelPath(LegacyFileName);
}
