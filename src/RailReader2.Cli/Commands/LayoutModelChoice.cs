using System.Text.Json;
using System.Text.Json.Serialization;
using RailReader.Core;
using RailReader.Core.Services;

namespace RailReader.Cli.Commands;

/// <summary>
/// CLI-side mirror of the GUI's analyzer-choice config. Reads (read-only) the
/// same <c>custom_layout_model.json</c> sidecar the GUI writes, so the CLI
/// transparently picks up whatever the user selected in Settings → Layout
/// model.
///
/// Kept minimal and self-contained so the CLI does not need to project-ref
/// the Avalonia shell.
/// </summary>
internal static partial class LayoutModelChoice
{
    /// <summary>Mirrors the GUI's <c>BuiltinAnalyzer</c> (same names and values): a value missing
    /// here makes <see cref="LoadChoice"/> fail to parse the file and silently fall back to Heron.</summary>
    internal enum Builtin { PpDocLayoutV3 = 0, Heron = 1, PpDocLayoutS = 2, PpDocLayoutV4 = 3 }

    internal const string HeronFileName = "docling-layout-heron-int8.onnx";
    private const string HeronLegacyFileName = "docling-layout-heron.onnx";

    /// <summary>Returns the user's analyzer choice, or Heron if no config / parse error.</summary>
    internal static Builtin LoadChoice()
    {
        try
        {
            var path = Path.Combine(AppConfig.ConfigDir, "custom_layout_model.json");
            if (!File.Exists(path)) return Builtin.Heron;
            var json = File.ReadAllText(path);
            var cfg = JsonSerializer.Deserialize(json, LayoutModelChoiceJsonContext.Default.ChoiceDocument);
            return cfg?.BuiltinAnalyzer ?? Builtin.Heron;
        }
        catch
        {
            return Builtin.Heron;
        }
    }

    /// <summary>Probe locations for the Heron model, in priority order.</summary>
    internal static string? FindHeronModelPath()
    {
        var path = LayoutModelLocator.FindModelPath(HeronFileName);
        if (path != null) return path;

        // Backward compat: probe for the old FP32 filename
        return LayoutModelLocator.FindModelPath(HeronLegacyFileName);
    }

    /// <summary>
    /// The model to load for <paramref name="choice"/> on CPU and its descriptor, or null if not on
    /// disk. PP-DocLayoutV4 probes its INT8 (CPU) file, then its FP32 (GPU) file.
    /// </summary>
    internal static (string Path, LayoutModelDescriptor Descriptor)? Locate(Builtin choice)
    {
        if (choice == Builtin.Heron)
        {
            // The INT8 file, else the legacy filename — which is the FP32 model, so it is loaded with
            // the FP32 descriptor (runs on CPU, more slowly).
            if (LayoutModelLocator.FindModelPath(HeronFileName) is { } int8) return (int8, LayoutModelRegistry.HeronInt8);
            return LayoutModelLocator.FindModelPath(HeronLegacyFileName) is { } fp32 ? (fp32, LayoutModelRegistry.Heron) : null;
        }
        LayoutModelDescriptor[] candidates = choice switch
        {
            Builtin.PpDocLayoutV4 => [LayoutModelRegistry.PPDocLayoutV4Int8, LayoutModelRegistry.PPDocLayoutV4],
            Builtin.PpDocLayoutS => [LayoutModelRegistry.PPDocLayoutS],
            _ => [LayoutModelRegistry.PPDocLayoutV3],
        };
        foreach (var desc in candidates)
        {
            if (LayoutModelLocator.FindModelPath(desc) is { } path)
                return (path, desc);
        }
        return null;
    }

    /// <summary>
    /// Candidates for <paramref name="choice"/>, closest first — the same order as the GUI's
    /// <c>CustomLayoutModelLoader.FallbackOrder</c>: V4 and V3 (both model reading order, one class
    /// table) prefer each other, and everything ends at Heron, the model release packages bundle.
    /// </summary>
    internal static Builtin[] FallbackOrder(Builtin choice) => choice switch
    {
        Builtin.Heron => [Builtin.Heron, Builtin.PpDocLayoutV4, Builtin.PpDocLayoutV3],
        Builtin.PpDocLayoutS => [Builtin.PpDocLayoutS, Builtin.Heron, Builtin.PpDocLayoutV4, Builtin.PpDocLayoutV3],
        Builtin.PpDocLayoutV4 => [Builtin.PpDocLayoutV4, Builtin.PpDocLayoutV3, Builtin.Heron],
        _ => [Builtin.PpDocLayoutV3, Builtin.PpDocLayoutV4, Builtin.Heron],
    };

    internal static string DisplayName(Builtin choice) => choice switch
    {
        Builtin.Heron => "Docling Heron",
        Builtin.PpDocLayoutS => "PP-DocLayout-S",
        Builtin.PpDocLayoutV4 => "PP-DocLayoutV4",
        _ => "PP-DocLayoutV3",
    };

    /// <summary>
    /// Subset of the GUI's <c>custom_layout_model.json</c>: only the field
    /// this side needs. Extra fields in the file are ignored.
    /// </summary>
    internal sealed class ChoiceDocument
    {
        [JsonConverter(typeof(JsonStringEnumConverter<Builtin>))]
        public Builtin BuiltinAnalyzer { get; set; } = Builtin.Heron;
    }

    [JsonSourceGenerationOptions(
        PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
    [JsonSerializable(typeof(ChoiceDocument))]
    internal partial class LayoutModelChoiceJsonContext : JsonSerializerContext;
}
