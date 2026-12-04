using RailReader.Core.Models;
using RailReader.Core;
using RailReader.Core.Services;
using RailReader.Export;

namespace RailReader.Cli.Commands;

public static class ExportCommand
{
    public static int Execute(string[] args, IPdfServiceFactory factory, ILogger logger)
    {
        if (Program.HasHelpFlag(args))
        {
            PrintHelp();
            return 0;
        }

        var pdfPath = Program.GetRequiredPdf(args);
        var outputPath = Program.GetOption(args, "output");
        var password = Program.GetOption(args, "password");
        var pageRange = Program.GetOption(args, "pages");
        var figureDir = Program.GetOption(args, "figure-dir");
        var concurrencyStr = Program.GetOption(args, "concurrency");
        var endpointOverride = Program.GetOption(args, "endpoint");
        var modelOverride = Program.GetOption(args, "model");
        var apiKeyOverride = Program.GetOption(args, "api-key");
        var providerStr = Program.GetOption(args, "provider");
        var promptStyleStr = Program.GetOption(args, "prompt-style");
        var layoutStr = Program.GetOption(args, "layout");
        var noVlm = Program.HasFlag(args, "no-vlm");
        var noAnnotations = Program.HasFlag(args, "no-annotations");
        var noPageBreaks = Program.HasFlag(args, "no-page-breaks");
        var noStructured = Program.HasFlag(args, "no-structured-output");
        var rectify = Program.HasFlag(args, "rectify");

        int concurrency = Shared.ParsePositiveInt(concurrencyStr, 2);

        var (promptStyle, promptErr) = Shared.ParsePromptStyle(promptStyleStr);
        if (promptErr != null) return Program.Fail(promptErr);

        // Null = Core picks the first model on disk: PP-DocLayoutV4 → V3 → Heron → PP-DocLayout-S.
        LayoutModelArchitecture? layoutArchitecture = null;
        if (layoutStr != null)
        {
            layoutArchitecture = layoutStr.ToLowerInvariant() switch
            {
                "heron" => LayoutModelArchitecture.Heron,
                "v4" or "ppdoclayoutv4" => LayoutModelArchitecture.PPDocLayoutV4,
                "ppdoclayout" or "ppdoclayoutv3" => LayoutModelArchitecture.PPDocLayoutV3,
                "pps" or "ppdoclayout-s" => LayoutModelArchitecture.PPDocLayoutS,
                _ => null,
            };
            if (layoutArchitecture is null)
                return Program.Fail($"Invalid --layout: {layoutStr} (expected: heron, v4, ppdoclayout, pps)");
        }

        var (provider, providerErr) = Shared.ParseVlmProvider(providerStr);
        if (providerErr != null) return Program.Fail(providerErr);

        VlmEndpointConfig? vlmEndpoint = null;
        if (!noVlm)
            vlmEndpoint = Shared.BuildVlmEndpoint(endpointOverride, modelOverride, apiKeyOverride, provider);

        if (rectify && layoutArchitecture is { } rectifyArch && rectifyArch != LayoutModelArchitecture.PPDocLayoutV4)
            Console.Error.WriteLine("Warning: --rectify needs the V4 layout model (--layout v4); it has no effect with the chosen model.");

        if (rectify && noVlm)
            Console.Error.WriteLine("Warning: --rectify only straightens the crops sent to the VLM; it has no effect with --no-vlm.");

        var options = new MarkdownExportOptions
        {
            RectifyPages = rectify,
            EnableVlm = !noVlm,
            IncludeAnnotations = !noAnnotations,
            IncludeFigureImages = figureDir != null,
            InsertPageBreaks = !noPageBreaks,
            LayoutArchitecture = layoutArchitecture,
            FigureOutputDir = figureDir,
            PageRange = pageRange,
            VlmConcurrency = concurrency,
            VlmEndpoint = vlmEndpoint,
            VlmPromptStyle = promptStyle,
            VlmStructuredOutput = !noStructured,
        };

        var service = new MarkdownExportService(factory, logger);
        var progress = new ConsoleExportProgress();

        TextWriter output;
        StreamWriter? fileWriter = null;
        if (outputPath != null)
        {
            var dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            fileWriter = new StreamWriter(outputPath, append: false, encoding: new System.Text.UTF8Encoding(false));
            output = fileWriter;
        }
        else
        {
            output = Console.Out;
        }

        try
        {
            service.ExportAsync(pdfPath, output, options, password: password,
                    progress: progress, ct: CancellationToken.None)
                .GetAwaiter().GetResult();
        }
        finally
        {
            fileWriter?.Dispose();
        }

        if (outputPath != null)
            Console.Error.WriteLine($"Markdown exported to {Path.GetFullPath(outputPath)}");

        // Core 0.97.0 (RailReaderCore#234): the final progress report carries the export's VLM totals.
        // Like render/vlm, a run with failed items exits 1; the Markdown is still written (failed
        // blocks fall back to their text layer), and Core has already logged each failure.
        if (progress.Last is { HasVlmFailures: true } last)
        {
            Console.Error.WriteLine(
                $"VLM: {last.VlmBlocksFailed} of {last.VlmBlocksAttempted} block(s) failed" +
                (last.VlmBlocksSkipped > 0 ? $", {last.VlmBlocksSkipped} skipped" : "") +
                " — those blocks fell back to their text layer.");
            return 1;
        }
        return 0;
    }

    private sealed class ConsoleExportProgress : IProgress<ExportProgress>
    {
        /// <summary>The latest report; the final one carries the export's VLM totals.</summary>
        public ExportProgress? Last { get; private set; }

        public void Report(ExportProgress value)
        {
            Last = value;
            Console.Error.WriteLine($"  [{value.CurrentPage}/{value.TotalPages}] {value.Status}");
        }
    }

    static void PrintHelp()
    {
        Console.WriteLine("railreader2-cli export — Export PDF to structured Markdown");
        Console.WriteLine();
        Console.WriteLine("Usage: railreader2-cli export <pdf> [options]");
        Console.WriteLine();
        Console.WriteLine("Output:");
        Console.WriteLine("  --output <path>             Markdown output file (default: stdout)");
        Console.WriteLine("  --password <pwd>            Password for an encrypted PDF");
        Console.WriteLine("  --pages <range>             Page range (e.g. 1,3,5-10)");
        Console.WriteLine("  --no-page-breaks            Omit page break markers (---)");
        Console.WriteLine();
        Console.WriteLine("Content:");
        Console.WriteLine("  --no-vlm                    Disable VLM transcription");
        Console.WriteLine("  --no-annotations            Exclude annotations");
        Console.WriteLine("  --figure-dir <dir>          Save figure PNGs (referenced in markdown)");
        Console.WriteLine("  --layout <model>            heron | v4 | ppdoclayout | pps (default: the first installed");
        Console.WriteLine("                              of v4, ppdoclayout, heron, pps; a missing one falls back)");
        Console.WriteLine("  --rectify                   Straighten each block's crop before the VLM sees it (V4 layout");
        Console.WriteLine("                              model only — no effect if V4 is not installed; off by default)");
        Console.WriteLine();
        Console.WriteLine("VLM config (override AppConfig):");
        Console.WriteLine("  --provider <p>              openai (OpenAI-compatible, default) | anthropic (Claude)");
        Console.WriteLine("  --endpoint <url>            Endpoint URL (optional for anthropic)");
        Console.WriteLine("  --model <name>              Model identifier");
        Console.WriteLine("  --api-key <key>             API key (else AppConfig, else $OPENAI_API_KEY / $ANTHROPIC_API_KEY)");
        Console.WriteLine("  --concurrency <n>           Parallel VLM requests (default: 2)");
        Console.WriteLine("  --prompt-style <style>      instruction (default) | ocr");
        Console.WriteLine("  --no-structured-output      Disable JSON schema response format");
        Console.WriteLine();
        Console.WriteLine("Exit status: 0 exported; 1 exported, but some VLM calls failed (those blocks use");
        Console.WriteLine("their text layer; see the warnings), or the export itself failed.");
        Console.WriteLine();
        Console.WriteLine("Graceful degradation:");
        Console.WriteLine("  With ONNX + VLM:     Full fidelity (headings, LaTeX, tables, figures)");
        Console.WriteLine("  With ONNX only:      Headings + text + [equation]/[figure]/code tables");
        Console.WriteLine("  Without ONNX:        Plain text per page with outline heading markers");
    }
}
