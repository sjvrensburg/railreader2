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
        var noVlm = Program.HasFlag(args, "no-vlm");
        var noAnnotations = Program.HasFlag(args, "no-annotations");
        var noPageBreaks = Program.HasFlag(args, "no-page-breaks");
        var noStructured = Program.HasFlag(args, "no-structured-output");

        int concurrency = Shared.ParsePositiveInt(concurrencyStr, 2);

        var (promptStyle, promptErr) = Shared.ParsePromptStyle(promptStyleStr);
        if (promptErr != null) return Program.Fail(promptErr);

        var (provider, providerErr) = Shared.ParseVlmProvider(providerStr);
        if (providerErr != null) return Program.Fail(providerErr);

        VlmEndpointConfig? vlmEndpoint = null;
        if (!noVlm)
        {
            vlmEndpoint = Shared.BuildVlmEndpoint(endpointOverride, modelOverride, apiKeyOverride, provider);
            if (Shared.VlmUnavailableReason(vlmEndpoint) is { } unavailable)
                return Program.Fail(unavailable + " Or pass --no-vlm.");
        }

        var options = new MarkdownExportOptions
        {
            EnableVlm = !noVlm,
            IncludeAnnotations = !noAnnotations,
            IncludeFigureImages = figureDir != null,
            InsertPageBreaks = !noPageBreaks,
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

        // Unlike the sibling commands (render/structure/annotations/vlm), there's no failed-item count
        // to check here: MarkdownExportService.ExportAsync returns plain Task with no failure signal,
        // and a page whose VLM transcription fails still exports successfully — the error is written
        // into the Markdown as inline text (graceful degradation, by design). ExportAsync throwing is
        // already caught by Program.Main's top-level catch and mapped to exit 1, so 0 here correctly
        // means "the document was exported" for the current Core API.
        return 0;
    }

    private sealed class ConsoleExportProgress : IProgress<ExportProgress>
    {
        public void Report(ExportProgress value)
        {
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
        Console.WriteLine("Graceful degradation:");
        Console.WriteLine("  With ONNX + VLM:     Full fidelity (headings, LaTeX, tables, figures)");
        Console.WriteLine("  With ONNX only:      Headings + text + [equation]/[figure]/code tables");
        Console.WriteLine("  Without ONNX:        Plain text per page with outline heading markers");
    }
}
