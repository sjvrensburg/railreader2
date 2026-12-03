using RailReader.Core.Analysis.WebGpu;
using System.Net.Http;
using System.Security.Cryptography;
using RailReader.Core;
using RailReader.Core.Services;

namespace RailReader2.Services;

/// <summary>
/// Downloads a built-in layout-detection model to a writable, search-path
/// location so the app can use it without a manual file copy. Crucially this
/// targets <see cref="AppConfig.ConfigDir"/><c>/models/</c> — the one model
/// search path that is writable inside a self-contained AppImage (the bundle's
/// own <c>$APPDIR/models</c> and <c>BaseDirectory/models</c> are read-only).
///
/// Downloads atomically (to a <c>.tmp</c> then rename), verifies the published
/// <see cref="LayoutModelDescriptor.Sha256"/> when present (else a size sanity
/// check), and reports progress for a determinate UI bar.
/// </summary>
public static class LayoutModelDownloader
{
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>Maps a built-in analyzer choice to its (CPU) model descriptor.</summary>
    public static LayoutModelDescriptor? DescriptorFor(BuiltinAnalyzer choice) => choice switch
    {
        BuiltinAnalyzer.PpDocLayoutV3 => LayoutModelRegistry.PPDocLayoutV3,
        BuiltinAnalyzer.Heron => LayoutModelRegistry.HeronInt8,
        BuiltinAnalyzer.PpDocLayoutS => LayoutModelRegistry.PPDocLayoutS,
        BuiltinAnalyzer.PpDocLayoutV4 => LayoutModelRegistry.PPDocLayoutV4Int8,
        _ => null,
    };

    /// <summary>Maps a built-in analyzer choice to the model descriptor
    /// <see cref="LayoutModelRegistry.Resolve"/> actually hands the WebGPU execution
    /// provider, or null if that architecture has no GPU variant (currently
    /// PP-DocLayout-S). Since RailReaderCore 0.60.2 this is the plain FP32 model for
    /// both architectures (issue #109 — the FP16 GPU exports had a correctness bug),
    /// not the <c>*Fp16</c> descriptors, which are kept in the registry for direct/manual
    /// use only. For PP-DocLayoutV3 this is the same file <see cref="DescriptorFor"/>
    /// already downloads for CPU — the GPU checkbox needs no separate download there. PP-DocLayoutV4
    /// is like Heron: INT8 for CPU, a separate FP32 file for the GPU (there is no V4 FP16 export).</summary>
    public static LayoutModelDescriptor? GpuDescriptorFor(BuiltinAnalyzer choice) => choice switch
    {
        BuiltinAnalyzer.PpDocLayoutV3 => LayoutModelRegistry.PPDocLayoutV3,
        BuiltinAnalyzer.Heron => LayoutModelRegistry.Heron,
        BuiltinAnalyzer.PpDocLayoutV4 => LayoutModelRegistry.PPDocLayoutV4,
        _ => null,
    };

    /// <summary>The separate GPU file to fetch alongside <paramref name="choice"/>'s CPU model, or
    /// null — when the architecture has no GPU model, when its GPU model is the CPU file itself
    /// (PP-DocLayoutV3), or when this machine has no WebGPU device (no point downloading 136–164 MB
    /// that can never run). Probes the device on first call (cached after).</summary>
    public static LayoutModelDescriptor? GpuCompanionFor(BuiltinAnalyzer choice)
        => GpuDescriptorFor(choice) is { } gpu && gpu.FileName != DescriptorFor(choice)?.FileName
           && WebGpuAccelerator.IsAvailable
            ? gpu
            : null;

    /// <summary>Writable install target on the model search path.</summary>
    public static string TargetPath(LayoutModelDescriptor desc)
        => Path.Combine(AppConfig.ConfigDir, "models", desc.FileName);

    public readonly record struct DownloadResult(bool Ok, string? Path, string? Error);

    // Read-stall watchdog: a half-open connection or a server that sends headers then stalls
    // mid-body would otherwise hang indefinitely (HttpClient.Timeout is infinite, by design, to
    // allow the full ~66 MB download on a slow link). Reset on every successful read, so this only
    // fires when no bytes arrive for this long, not when the whole download is merely slow.
    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(30);

    private static readonly HashSet<string> s_inFlight = [];

    /// <summary>Whether <paramref name="desc"/>'s file is being downloaded right now, from anywhere in
    /// the app (Settings' two Download buttons, a task card). Each file is fetched by one download at
    /// a time: they all write <c>&lt;file&gt;.tmp</c> exclusively.</summary>
    public static bool IsDownloading(LayoutModelDescriptor desc)
    {
        lock (s_inFlight) return s_inFlight.Contains(desc.FileName);
    }

    /// <summary>Raised (on the thread that started or finished the download) when a file starts or
    /// stops downloading, so views can enable or disable their buttons.</summary>
    public static event Action? DownloadsChanged;

    /// <summary>Downloads <paramref name="desc"/>, or fails at once with "Already downloading." when
    /// another download of the same file is running.</summary>
    public static async Task<DownloadResult> DownloadAsync(
        LayoutModelDescriptor desc, IProgress<double>? progress, CancellationToken ct)
    {
        lock (s_inFlight)
        {
            if (!s_inFlight.Add(desc.FileName)) return new(false, null, AlreadyDownloading);
        }
        try
        {
            DownloadsChanged?.Invoke(); // inside the try: a throwing subscriber must not strand the file in s_inFlight
            return await DownloadCoreAsync(desc, progress, ct);
        }
        finally
        {
            lock (s_inFlight) s_inFlight.Remove(desc.FileName);
            DownloadsChanged?.Invoke();
        }
    }

    public const string AlreadyDownloading = "Already downloading.";

    private static async Task<DownloadResult> DownloadCoreAsync(
        LayoutModelDescriptor desc, IProgress<double>? progress, CancellationToken ct)
    {
        var dir = Path.Combine(AppConfig.ConfigDir, "models");
        var finalPath = Path.Combine(dir, desc.FileName);
        var tmpPath = finalPath + ".tmp";
        using var stallCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            Directory.CreateDirectory(dir);

            stallCts.CancelAfter(StallTimeout);
            using var resp = await Http.GetAsync(
                desc.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, stallCts.Token);
            resp.EnsureSuccessStatusCode();
            long? total = resp.Content.Headers.ContentLength;
            // Headers can legitimately eat a chunk of the stall window on a slow connection; reset
            // it here so the first body read gets the full StallTimeout, not whatever remained.
            stallCts.CancelAfter(StallTimeout);

            await using (var src = await resp.Content.ReadAsStreamAsync(stallCts.Token))
            await using (var dst = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[81920];
                long read = 0;
                double lastReported = -1;
                int n;
                while ((n = await src.ReadAsync(buffer, stallCts.Token)) > 0)
                {
                    stallCts.CancelAfter(StallTimeout); // data arrived — reset the stall window
                    await dst.WriteAsync(buffer.AsMemory(0, n), stallCts.Token);
                    read += n;
                    // Throttle to ~1% steps — a 66 MB download in 80 KB chunks is ~830 reads, and
                    // reporting every one of them floods the UI dispatcher with Post calls that mostly
                    // coalesce onto the same frame anyway.
                    if (total is > 0)
                    {
                        double pct = (double)read / total.Value;
                        if (pct - lastReported >= 0.01 || read == total.Value)
                        {
                            lastReported = pct;
                            progress?.Report(pct);
                        }
                    }
                }
            }

            if (!string.IsNullOrEmpty(desc.Sha256))
            {
                var actual = await ComputeSha256Async(tmpPath, ct);
                if (!string.Equals(actual, desc.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    TryDelete(tmpPath);
                    return new(false, null,
                        $"Checksum mismatch (expected {Truncate(desc.Sha256, 12)}…, got {Truncate(actual, 12)}…). Not installed.");
                }
            }
            else
            {
                var len = new FileInfo(tmpPath).Length;
                if (len < 1_000_000)
                {
                    TryDelete(tmpPath);
                    return new(false, null, $"Downloaded file is implausibly small ({len:N0} bytes). Not installed.");
                }
            }

            File.Move(tmpPath, finalPath, overwrite: true);
            return new(true, finalPath, null);
        }
        catch (OperationCanceledException)
        {
            TryDelete(tmpPath);
            // The user's own token vs. the stall watchdog both surface as OperationCanceledException on
            // stallCts.Token — ct.IsCancellationRequested distinguishes "user clicked Cancel" from "no
            // data arrived for StallTimeout".
            return new(false, null, ct.IsCancellationRequested
                ? "Cancelled."
                : $"Download stalled (no data received for {StallTimeout.TotalSeconds:N0}s).");
        }
        catch (Exception ex)
        {
            TryDelete(tmpPath);
            return new(false, null, ex.Message);
        }
    }

    private static async Task<string> ComputeSha256Async(string path, CancellationToken ct)
    {
        await using var fs = File.OpenRead(path);
        using var sha = SHA256.Create();
        var hash = await sha.ComputeHashAsync(fs, ct);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    // desc.Sha256 is data-driven (a published hash string); Length could theoretically be short/garbage,
    // unlike `actual` which is always a 64-char SHA256 hex string. Avoid the mismatch-message formatting
    // itself throwing (which would report a confusing "Index and count..." error instead of the real one).
    private static string Truncate(string s, int length) => s.Length <= length ? s : s[..length];

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* best effort */ }
    }
}
