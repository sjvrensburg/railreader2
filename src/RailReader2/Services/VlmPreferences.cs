using System.Text.Json.Serialization;
using RailReader.Core;
using RailReader.Core.Services;

namespace RailReader2.Services;

/// <summary>
/// App-side vision-model options. Shell-managed sidecar (<c>ConfigDir/vlm_prefs.json</c>) like
/// <see cref="LinkPreferences"/>, since Core's <see cref="AppConfig"/> (which holds the endpoint) is a
/// NuGet type we don't extend.
/// </summary>
public sealed class VlmPreferences
{
    /// <summary>Straighten a block on a tilted or skewed page (a photographed one) before the vision
    /// model sees it, as the CLI's <c>export --rectify</c> does. Needs the page geometry only
    /// PP-DocLayoutV4 predicts; with any other layout model it has no effect.</summary>
    public bool StraightenBlocks { get; set; }

    public static string Path => System.IO.Path.Combine(AppConfig.ConfigDir, "vlm_prefs.json");

    public static VlmPreferences Load()
        => JsonSidecar.Load(Path, VlmPreferencesJsonContext.Default.VlmPreferences,
            static () => new VlmPreferences());

    public void Save()
        => JsonSidecar.Save(Path, this, VlmPreferencesJsonContext.Default.VlmPreferences);
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    WriteIndented = true)]
[JsonSerializable(typeof(VlmPreferences))]
internal partial class VlmPreferencesJsonContext : JsonSerializerContext;
