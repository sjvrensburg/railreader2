using System.Text.Json;
using System.Text.Json.Serialization;
using RailReader.Core;
using RailReader.Core.Models;
using RailReader.Core.Services;
using RailReader2.Services;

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

    /// <summary>The model to load for <paramref name="choice"/> on this CPU and its descriptor, or null if not
    /// on disk (<see cref="LayoutCpuModels"/>, shared with the app).</summary>
    internal static (string Path, LayoutModelDescriptor Descriptor)? Locate(Builtin choice)
        => LayoutCpuModels.Locate(choice switch
        {
            Builtin.Heron => LayoutModelArchitecture.Heron,
            Builtin.PpDocLayoutS => LayoutModelArchitecture.PPDocLayoutS,
            Builtin.PpDocLayoutV4 => LayoutModelArchitecture.PPDocLayoutV4,
            _ => LayoutModelArchitecture.PPDocLayoutV3,
        });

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
