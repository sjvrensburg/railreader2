using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using RailReader.Core;
using RailReader.Core.Analysis;
using RailReader.Core.Models;
using RailReader.Core.Services;
using RailReader2.Services;
using RailReader.Core.Vlm.Anthropic;
using RailReader.Core.Vlm.OpenAI;

namespace RailReader.Cli.Commands;

internal static class Shared
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        TypeInfoResolver = CliJsonContext.Default,
    };

    /// <summary>
    /// Parses an integer CLI option, clamps it to [<paramref name="min"/>, <paramref name="max"/>],
    /// and prints a warning if the value was clamped. Returns <paramref name="default"/> when the
    /// option is absent or unparseable.
    /// </summary>
    internal static int ParseClampedInt(string? raw, int min, int max, int @default, string optionName)
    {
        if (raw == null || !int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
            return @default;
        var clamped = Math.Clamp(v, min, max);
        if (v != clamped)
            Console.Error.WriteLine($"Warning: {optionName} clamped to {clamped} (valid range: {min}-{max})");
        return clamped;
    }

    /// <summary>
    /// Parses a float CLI option, clamps it to [<paramref name="min"/>, <paramref name="max"/>],
    /// and prints a warning if the value was clamped. Returns <paramref name="default"/> when the
    /// option is absent or unparseable.
    /// </summary>
    internal static float ParseClampedFloat(string? raw, float min, float max, float @default, string optionName)
    {
        if (raw == null || !float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
            return @default;
        var clamped = Math.Clamp(v, min, max);
        if (v != clamped)
            Console.Error.WriteLine($"Warning: {optionName} clamped to {clamped:F1} (valid range: {min}-{max})");
        return clamped;
    }

    /// <summary>
    /// Parses a positive-integer CLI option (concurrency, count). Returns <paramref name="default"/>
    /// when absent or unparseable; floors to <paramref name="min"/> otherwise.
    /// </summary>
    internal static int ParsePositiveInt(string? raw, int @default, int min = 1)
    {
        if (raw == null || !int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
            return @default;
        return Math.Max(min, v);
    }

    /// <summary>
    /// Parses the <c>--prompt-style</c> option. Returns a (style, error) tuple; the error is
    /// populated when the value can't be parsed so the caller can <c>return Program.Fail(err)</c>.
    /// </summary>
    internal static (VlmService.PromptStyle Style, string? Error) ParsePromptStyle(string? raw)
    {
        var style = VlmService.PromptStyle.Instruction;
        if (raw != null && !Enum.TryParse<VlmService.PromptStyle>(raw, ignoreCase: true, out style))
            return (style, $"Invalid --prompt-style: {raw} (expected: instruction, ocr)");
        return (style, null);
    }

    /// <summary>
    /// Writes a JSON-serialised <paramref name="output"/> to <paramref name="outputPath"/>
    /// (creating the directory if needed), or to stdout when the path is null. Prints
    /// "<paramref name="label"/> written to ..." on stderr when writing to a file.
    /// </summary>
    internal static void WriteJsonOutput<T>(T output, string? outputPath, JsonTypeInfo<T> typeInfo, string label)
    {
        var json = JsonSerializer.Serialize(output, typeInfo);

        if (outputPath != null)
        {
            var dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(outputPath, json);
            Console.Error.WriteLine($"{label} written to {Path.GetFullPath(outputPath)}");
        }
        else
        {
            Console.WriteLine(json);
        }
    }

    /// <summary>
    /// Resolves a VLM endpoint configuration from CLI overrides and the persisted AppConfig.
    /// Precedence: explicit override > AppConfig > the provider's environment variable. For the
    /// OpenAI-compatible provider that is $OPENAI_API_KEY; for Anthropic a blank key is left blank,
    /// so the Anthropic SDK resolves credentials itself ($ANTHROPIC_API_KEY, …).
    /// </summary>
    internal static VlmEndpointConfig BuildVlmEndpoint(
        string? endpointOverride = null, string? modelOverride = null, string? apiKeyOverride = null,
        VlmProvider? providerOverride = null)
    {
        var appConfig = AppConfig.Load();
        var provider = providerOverride ?? appConfig.VlmProvider;
        // AppConfig's endpoint/model/key belong to AppConfig's provider: with --provider naming another
        // one, don't hand that provider's key (or endpoint/model) to a different service.
        bool sameProvider = provider == appConfig.VlmProvider;
        var configKey = sameProvider && !string.IsNullOrWhiteSpace(appConfig.VlmApiKey) ? appConfig.VlmApiKey : null;
        var apiKey = apiKeyOverride
            ?? configKey
            ?? (provider == VlmProvider.OpenAICompatible ? Environment.GetEnvironmentVariable("OPENAI_API_KEY") : null);
        return new VlmEndpointConfig(
            endpointOverride ?? (sameProvider ? appConfig.VlmEndpoint : null),
            modelOverride ?? (sameProvider ? appConfig.VlmModel : null),
            apiKey) { Provider = provider };
    }

    /// <summary>Parses <c>--provider</c>: null when absent, else the provider or an error.</summary>
    internal static (VlmProvider? Provider, string? Error) ParseVlmProvider(string? value) =>
        value?.Trim().ToLowerInvariant() switch
        {
            null => (null, null),
            "openai" or "openai-compatible" or "openaicompatible" => (VlmProvider.OpenAICompatible, null),
            "anthropic" or "claude" => (VlmProvider.Anthropic, null),
            _ => (null, $"Unknown --provider '{value}'. Use openai or anthropic."),
        };

    /// <summary>The <see cref="IVlmService"/> that speaks <paramref name="provider"/>'s protocol.</summary>
    internal static IVlmService CreateVlmClient(VlmProvider provider) => provider switch
    {
        VlmProvider.Anthropic => new AnthropicVlmClient(),
        _ => new OpenAIVlmClient(),
    };

    internal static OutlineEntryOutput SerializeOutlineEntry(OutlineEntry entry) => new()
    {
        Title = entry.Title,
        Page = entry.Page,
        Children = entry.Children.Select(SerializeOutlineEntry).ToList()
    };

    /// <summary>
    /// Resolves the PDF path from args (first non-flag argument), verifies it exists,
    /// and opens the PDF via the factory. Throws if missing. Used as the first step
    /// in every command.
    /// </summary>
    internal static (string PdfPath, IPdfService Pdf) OpenPdf(string[] args, IPdfServiceFactory factory)
    {
        var pdfPath = Program.GetRequiredPdf(args);
        var pdf = factory.CreatePdfService(pdfPath);
        return (pdfPath, pdf);
    }

    /// <summary>
    /// Creates the layout analyzer chosen by the user's config (Heron by default; PP-DocLayoutV4,
    /// PP-DocLayout-S or PP-DocLayoutV3 if selected). If the chosen model is not on disk, falls back
    /// with a warning to the closest one that is (<see cref="LayoutModelChoice.FallbackOrder"/>).
    /// Returns null and prints a warning if no model is found at all.
    /// </summary>
    internal static ILayoutAnalyzer? CreateAnalyzer(bool requested, LayoutModelChoice.Builtin? choiceOverride = null)
    {
        if (!requested) return null;

        var choice = choiceOverride ?? LayoutModelChoice.LoadChoice();
        foreach (var candidate in LayoutModelChoice.FallbackOrder(choice))
        {
            if (LayoutModelChoice.Locate(candidate) is not { } found) continue;
            if (candidate != choice && choice == LayoutModelChoice.Builtin.Heron && LayoutCpuModels.LocateLastResort() is not null)
            {
                Console.Error.WriteLine($"Note: this processor can't run Heron INT8 correctly (no VNNI) — using {LayoutModelChoice.DisplayName(candidate)}.");
            }
            else if (candidate != choice)
            {
                Console.Error.WriteLine($"Warning: {LayoutModelChoice.DisplayName(choice)} model not found — falling back to {LayoutModelChoice.DisplayName(candidate)}.");
                Console.Error.WriteLine("  Download it in the app (Settings ▸ Layout Model) or with ./scripts/download-model.sh.");
            }
            return LayoutAnalyzerFactory.Create(found.Descriptor, found.Path);
        }

        if (LayoutCpuModels.LocateLastResort() is { } unsafeInt8)
        {
            Console.Error.WriteLine("Warning: this processor can't run Heron INT8 correctly (no VNNI): equations, captions and titles will be missed.");
            Console.Error.WriteLine("  Download PP-DocLayoutV4 with: ./scripts/download-model.sh v4");
            return LayoutAnalyzerFactory.Create(unsafeInt8.Descriptor, unsafeInt8.Path);
        }

        Console.Error.WriteLine("Warning: no layout model found. Skipping layout analysis.");
        Console.Error.WriteLine("  Download one with: ./scripts/download-model.sh");
        return null;
    }
}

public class OutlineEntryOutput
{
    public string Title { get; set; } = "";
    public int? Page { get; set; }
    public List<OutlineEntryOutput> Children { get; set; } = [];
}

public class BBoxOutput
{
    public float X { get; set; }
    public float Y { get; set; }
    public float W { get; set; }
    public float H { get; set; }

    public BBoxOutput() { }
    public BBoxOutput(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }
}
