using System.Text.Json;
using System.Text.Json.Serialization;
using RailReader.Core;
using RailReader.Core.Models;
using RailReader.Core.Services;

namespace RailReader2.Services;

/// <summary>
/// One of the analyzer implementations shipped with the app. The custom-model
/// path is selected separately via <see cref="CustomLayoutModelConfig.Enabled"/>
/// and takes precedence when active. Serialised as a string in
/// <c>custom_layout_model.json</c> so the user-facing docs can reference
/// readable names (<c>"PpDocLayoutV3"</c> / <c>"PpDocLayoutS"</c> / <c>"Heron"</c> /
/// <c>"PpDocLayoutV4"</c>). The CLI reads the same file through its own mirror enum
/// (<c>RailReader.Cli.Commands.LayoutModelChoice.Builtin</c>): add every member there too, or
/// the CLI silently treats the choice as Heron.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<BuiltinAnalyzer>))]
public enum BuiltinAnalyzer
{
    /// <summary>PP-DocLayoutV3 (FP32, ~125 MB, model-supplied reading order). Legacy: superseded by
    /// <see cref="PpDocLayoutV4"/>, kept selectable while V4 gains field use. Not bundled — release
    /// packages ship only Heron INT8 — so it must be downloaded.</summary>
    PpDocLayoutV3 = 0,
    /// <summary>Docling Heron INT8 (RT-DETRv2). Default model — see docs/heron-layout-model.md.</summary>
    Heron = 1,
    /// <summary>PP-DocLayout-S (PicoDet/GFL, ~4.7 MB). Lightweight detector intended for low-resource targets. Must be downloaded separately — see docs/pp-doclayout-s.md.</summary>
    PpDocLayoutS = 2,
    /// <summary>PP-DocLayoutV4 (INT8 ~62 MB on CPU; FP32 ~136 MB for GPU). Model-supplied reading
    /// order and rotated block outlines; the recommended choice for model reading order. Must be
    /// downloaded — see docs/pp-doclayoutv4.md.</summary>
    PpDocLayoutV4 = 3,
}

/// <summary>
/// User-supplied layout-detection model. Lives alongside <c>config.json</c>
/// in railreader2's config dir as <c>custom_layout_model.json</c>. Kept
/// separate from the upstream <see cref="AppConfig"/> so the Core package
/// stays general-purpose.
///
/// When <see cref="Enabled"/> is true and both files resolve, startup loads
/// the user's ONNX with the role mapping defined in
/// <see cref="MappingPath"/>. Otherwise the analyzer named in
/// <see cref="BuiltinAnalyzer"/> is loaded (defaulting to Heron).
/// </summary>
public sealed class CustomLayoutModelConfig
{
    public bool Enabled { get; set; }
    public string? ModelPath { get; set; }
    public string? MappingPath { get; set; }
    /// <summary>Which shipped analyzer to use when the custom model is disabled or unavailable.</summary>
    public BuiltinAnalyzer BuiltinAnalyzer { get; set; } = BuiltinAnalyzer.Heron;
    /// <summary>
    /// GPU acceleration preference for the built-in analyzer (Docling Heron / PP-DocLayoutV3 /
    /// PP-DocLayoutV4 only — PP-DocLayout-S and the custom-model path have no GPU/FP16 variant and always run
    /// on CPU). Experimental; routed through <c>RailReader.Core.Analysis.WebGpu</c>'s native
    /// WebGPU execution provider. Takes effect on next launch — the execution provider is fixed
    /// at analyzer construction, so switching it needs a restart, same convention as the
    /// layout-model picker and the OCR language pack.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter<AcceleratorPreference>))]
    public AcceleratorPreference Accelerator { get; set; } = AcceleratorPreference.Cpu;

    /// <summary>
    /// Set once the reader has answered the "PP-DocLayoutV4 replaces V3" startup prompt (shown to a
    /// reader who chose PP-DocLayoutV3 and runs it on the GPU), so it is never repeated. Not set
    /// merely by showing it: a prompt replaced by another toast before the reader saw it comes back
    /// next launch. (V3 on the CPU has its own per-session advisory, issue #232, which also offers V4.)
    /// </summary>
    public bool V4MigrationOffered { get; set; }

    /// <summary>Set when the reader answered "not now" to the improved-V4-INT8 download offer
    /// (<see cref="SupersededModelCheck"/>), so it is not repeated.</summary>
    public bool V4Int8UpdateDeclined { get; set; }

    public static string Path => System.IO.Path.Combine(AppConfig.ConfigDir, "custom_layout_model.json");

    public static CustomLayoutModelConfig Load()
        => JsonSidecar.Load(Path, CustomLayoutModelJsonContext.Default.CustomLayoutModelConfig,
            static () => new CustomLayoutModelConfig());

    public void Save()
        => JsonSidecar.Save(Path, this, CustomLayoutModelJsonContext.Default.CustomLayoutModelConfig);
}

/// <summary>
/// On-disk format for the user-supplied class mapping JSON. One entry per
/// model class; <c>role</c> must parse as a <see cref="BlockRole"/> name
/// (case-sensitive — matches the enum's PascalCase).
///
/// Example:
/// <code>
/// {
///   "name": "DocLayout-YOLO custom",
///   "input_size": 1024,
///   "provides_reading_order": false,
///   "classes": [
///     { "id": 0, "name": "title",      "role": "Title" },
///     { "id": 1, "name": "plain_text", "role": "Text" },
///     { "id": 2, "name": "figure",     "role": "Figure" }
///   ]
/// }
/// </code>
/// </summary>
public sealed class LayoutModelMappingFile
{
    public string? Name { get; set; }
    public int InputSize { get; set; } = 800;
    public bool ProvidesReadingOrder { get; set; }
    public List<LayoutClassMappingEntry> Classes { get; set; } = [];
}

public sealed class LayoutClassMappingEntry
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Role { get; set; } = "";
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    WriteIndented = true)]
[JsonSerializable(typeof(CustomLayoutModelConfig))]
[JsonSerializable(typeof(LayoutModelMappingFile))]
[JsonSerializable(typeof(LayoutClassMappingEntry))]
internal partial class CustomLayoutModelJsonContext : JsonSerializerContext;
