using System.Text.Json;
using RailReader.Core;
using RailReader.Core.Analysis;
using RailReader.Core.Analysis.WebGpu;
using RailReader.Core.Models;
using RailReader.Core.Services;

namespace RailReader2.Services;

/// <summary>
/// Resolves which layout-detection model the analysis worker should load at
/// startup, plus how to construct the analyzer for it.
///
/// Precedence:
/// <list type="number">
///   <item>User-supplied custom model (PP-style I/O contract) if
///         <see cref="CustomLayoutModelConfig.Enabled"/> and both files resolve.</item>
///   <item>The <see cref="BuiltinAnalyzer"/> named in the config (defaults to
///         Heron). If its .onnx file is not found at any locator probe path, falls
///         back with a warning to the closest model that is on disk
///         (<see cref="FallbackOrder"/>) rather than dropping into layout-less
///         mode.</item>
///   <item>Layout-less mode (analyzer not initialised) only when *no* model
///         file can be located.</item>
/// </list>
/// </summary>
public static class CustomLayoutModelLoader
{
    /// <param name="Architecture">Null for the custom-model path (no registry entry) and for "no
    /// model found" — otherwise the resolved built-in architecture, for callers that need more than
    /// the display string (e.g. the debug overlay / Models tab's suboptimal-combo advisory).</param>
    /// <param name="IsGpu">True only when GPU was requested, a device was found, and the GPU model
    /// file is on disk. A rare construction-time failure inside the deferred <c>Factory</c> can
    /// still fall back to CPU — logged and recorded in <see cref="GpuFellBackToCpu"/>, not here:
    /// this is a resolve-time signal, not a live one.</param>
    public readonly record struct Resolution(
        string? ModelPath,
        LayoutModelCapabilities? Capabilities,
        Func<ILayoutAnalyzer>? Factory,
        string? DisplayName,
        LayoutModelArchitecture? Architecture,
        bool IsGpu);

    /// <summary>
    /// A narrow, <em>in-memory-only</em> heuristic — true when <paramref name="custom"/>'s raw
    /// field shape doesn't outright preclude GPU (not the custom-model path, not PP-DocLayout-S)
    /// AND <see cref="CustomLayoutModelConfig.Accelerator"/> says GPU.
    ///
    /// <para>
    /// <b>This is not the GPU mutual-exclusion gate — do not use it to decide whether OCR may
    /// claim the GPU slot.</b> It doesn't know about <see cref="ResolveModel"/>'s fallback
    /// behavior: a custom model whose files are missing/invalid falls through to
    /// <see cref="ResolveBuiltin"/>, which can still land on GPU; PP-DocLayout-S with a missing
    /// file falls through to a GPU-eligible built-in (Heron, then V4, then V3 — see
    /// <see cref="FallbackOrder"/>), same story. A caller that needs the real answer —
    /// "would layout actually end up on GPU" — must call <see cref="ResolveModel"/> itself and
    /// read <see cref="Resolution.IsGpu"/>, the single source of truth every such decision now
    /// uses (the worker-init gate, and Settings' equivalent checks/status text). This heuristic
    /// exists only for callers that need to clear an about-to-become-stale <c>Accelerator</c>
    /// <em>before</em> saving a config change (so <see cref="ResolveModel"/>, which always reads
    /// the saved file, isn't safe to call yet) — see <c>SettingsWindow.ClearStaleGpuAcceleratorIfIncompatible</c>.
    /// Getting this heuristic wrong only leaves a harmless stale checkbox/flag, since it no longer
    /// feeds the actual gate — that's what makes it safe to keep this loose.
    /// </para>
    /// </summary>
    public static bool CanConfigShapeUseGpu(CustomLayoutModelConfig custom)
        => custom.Accelerator == AcceleratorPreference.Gpu
           && !custom.Enabled
           && custom.BuiltinAnalyzer is BuiltinAnalyzer.Heron or BuiltinAnalyzer.PpDocLayoutV3 or BuiltinAnalyzer.PpDocLayoutV4;

    /// <summary>A logger that drops everything, for callers that resolve only to predict what the
    /// next launch would load (Settings' status lines and GPU-slot checks, which re-resolve on every
    /// refresh) — the startup resolve already logged the same warnings once.</summary>
    public static readonly ILogger Quiet = new QuietLogger();

    private sealed class QuietLogger : ILogger
    {
        public void Debug(string message) { }
        public void Info(string message) { }
        public void Warn(string message) { }
        public void Error(string message, Exception? ex = null) { }
    }

    public static Resolution ResolveModel(AppConfig appConfig, ILogger logger)
    {
        var custom = CustomLayoutModelConfig.Load();

        if (custom.Enabled
            && !string.IsNullOrWhiteSpace(custom.ModelPath)
            && !string.IsNullOrWhiteSpace(custom.MappingPath))
        {
            if (!File.Exists(custom.ModelPath))
            {
                logger.Warn($"[ONNX] Custom model file not found: {custom.ModelPath} — falling back to default.");
            }
            else if (!File.Exists(custom.MappingPath))
            {
                logger.Warn($"[ONNX] Custom mapping file not found: {custom.MappingPath} — falling back to default.");
            }
            else
            {
                var (caps, error) = LoadCapabilities(custom.MappingPath);
                if (error != null)
                {
                    logger.Warn($"[ONNX] Custom mapping invalid ({error}) — falling back to default.");
                }
                else
                {
                    var customPath = custom.ModelPath!;
                    var customCaps = caps!;
                    var customName = $"Custom: {Path.GetFileName(customPath)}";
                    return new Resolution(customPath, customCaps,
                        () => new LayoutAnalyzer(customPath, customCaps),
                        customName, Architecture: null, IsGpu: false);
                }
            }
        }

        return ResolveBuiltin(custom.BuiltinAnalyzer, custom.Accelerator, logger);
    }

    /// <summary>
    /// Candidates for <paramref name="choice"/>, closest first: the chosen model, then the model that
    /// behaves most like it, ending with what release packages bundle (Heron INT8). A missing V4
    /// falls back to V3 before Heron because both supply model reading order and share a class
    /// table; a missing V3 likewise prefers V4.
    /// </summary>
    internal static BuiltinAnalyzer[] FallbackOrder(BuiltinAnalyzer choice) => choice switch
    {
        BuiltinAnalyzer.Heron => [BuiltinAnalyzer.Heron, BuiltinAnalyzer.PpDocLayoutV4, BuiltinAnalyzer.PpDocLayoutV3],
        BuiltinAnalyzer.PpDocLayoutS => [BuiltinAnalyzer.PpDocLayoutS, BuiltinAnalyzer.Heron, BuiltinAnalyzer.PpDocLayoutV4, BuiltinAnalyzer.PpDocLayoutV3],
        BuiltinAnalyzer.PpDocLayoutV4 => [BuiltinAnalyzer.PpDocLayoutV4, BuiltinAnalyzer.PpDocLayoutV3, BuiltinAnalyzer.Heron],
        _ => [BuiltinAnalyzer.PpDocLayoutV3, BuiltinAnalyzer.PpDocLayoutV4, BuiltinAnalyzer.Heron],
    };

    /// <summary>Architecture of a built-in choice.</summary>
    internal static LayoutModelArchitecture ArchitectureOf(BuiltinAnalyzer choice) => choice switch
    {
        BuiltinAnalyzer.Heron => LayoutModelArchitecture.Heron,
        BuiltinAnalyzer.PpDocLayoutS => LayoutModelArchitecture.PPDocLayoutS,
        BuiltinAnalyzer.PpDocLayoutV4 => LayoutModelArchitecture.PPDocLayoutV4,
        _ => LayoutModelArchitecture.PPDocLayoutV3,
    };

    /// <summary>The CPU model file for <paramref name="choice"/> and its descriptor, or null if not on disk.</summary>
    internal static (string Path, LayoutModelDescriptor Descriptor)? LocateCpuModel(BuiltinAnalyzer choice)
        => LayoutCpuModels.Locate(ArchitectureOf(choice));

    /// <summary>Whether <paramref name="choice"/>'s own CPU model file is on disk — for deciding what
    /// to download. Stricter than <see cref="LocateCpuModel"/>, which accepts Heron's and V4's FP32
    /// (GPU) files as (slower) stand-ins for their INT8 CPU models. On a CPU that can't run Heron INT8
    /// correctly, Heron's own CPU model is the FP32 file (<see cref="LayoutCpuModels"/>).</summary>
    internal static bool IsCpuModelInstalled(BuiltinAnalyzer choice)
        => LayoutModelDownloader.DescriptorFor(choice) is { } desc && LayoutModelLocator.FindModelPath(desc) is not null;

    private static Resolution ResolveBuiltin(BuiltinAnalyzer choice, AcceleratorPreference accelerator, ILogger logger)
    {
        bool gpuRequested = accelerator == AcceleratorPreference.Gpu;
        foreach (var candidate in FallbackOrder(choice))
        {
            // A candidate with nothing on disk is skipped silently; GPU/CPU warnings are logged only
            // for the candidate actually used, so one resolve logs one reason, not one per candidate.
            var architecture = ArchitectureOf(candidate);
            var cpu = LocateCpuModel(candidate);
            var gpuDesc = gpuRequested ? GpuDescriptorOf(architecture) : null;
            var gpuPath = gpuDesc is not null && WebGpuAccelerator.IsAvailable
                ? LayoutModelLocator.FindModelPath(gpuDesc)
                : null;

            if (gpuPath is not null)
            {
                WarnIfFallback(choice, candidate, logger);
                return GpuResolution(architecture, gpuDesc!, gpuPath, cpu, logger);
            }
            if (cpu is { } found)
            {
                WarnIfFallback(choice, candidate, logger);
                if (gpuDesc is not null)
                {
                    logger.Warn(WebGpuAccelerator.IsAvailable
                        ? $"[WebGPU] {gpuDesc.DisplayName} not found on disk ({gpuDesc.FileName}) — layout runs on CPU. Download it in Settings ▸ Performance."
                        : "[WebGPU] No compatible GPU device found — layout runs on CPU.");
                }
                var (path, desc) = found;
                return new Resolution(path,
                    LayoutAnalyzerFactory.CapabilitiesFor(desc.Architecture),
                    () => LayoutAnalyzerFactory.Create(desc, path),
                    desc.DisplayName, desc.Architecture, IsGpu: false);
            }
        }

        if (LayoutCpuModels.LocateLastResort() is { } unsafeInt8)
        {
            logger.Warn("[ONNX] This processor can't run Heron INT8 correctly (no VNNI): equations, captions and titles will be missed. "
                + "Download PP-DocLayoutV4 in Settings ▸ Layout Model.");
            var (path, desc) = unsafeInt8;
            return new Resolution(path, LayoutAnalyzerFactory.CapabilitiesFor(desc.Architecture),
                () => LayoutAnalyzerFactory.Create(desc, path), desc.DisplayName, desc.Architecture, IsGpu: false);
        }

        logger.Warn("[ONNX] No layout model found on disk — layout analysis is off. Download one in Settings ▸ Layout Model.");
        return new Resolution(null, null, null, null, Architecture: null, IsGpu: false);
    }

    private static void WarnIfFallback(BuiltinAnalyzer choice, BuiltinAnalyzer used, ILogger logger)
    {
        if (choice == used) return;
        if (HeronReplacedForCpu(choice))
            logger.Info($"[ONNX] This processor can't run Heron INT8 correctly (no VNNI) — using {DisplayNameOf(used)} instead.");
        else
            logger.Warn($"[ONNX] {DisplayNameOf(choice)} model not found — falling back to {DisplayNameOf(used)}. Download it in Settings ▸ Layout Model.");
    }

    /// <summary>Heron was chosen and its INT8 file is on disk, but this CPU can't run it correctly and the FP32
    /// file isn't there: another model takes over by design, not because something is missing.</summary>
    internal static bool HeronReplacedForCpu(BuiltinAnalyzer choice)
        => choice == BuiltinAnalyzer.Heron && LayoutCpuModels.LocateLastResort() is not null && LocateCpuModel(choice) is null;

    internal static string DisplayNameOf(BuiltinAnalyzer choice) => choice switch
    {
        BuiltinAnalyzer.Heron => "Docling Heron",
        BuiltinAnalyzer.PpDocLayoutS => "PP-DocLayout-S",
        BuiltinAnalyzer.PpDocLayoutV4 => "PP-DocLayoutV4",
        _ => "PP-DocLayoutV3",
    };

    /// <summary>
    /// The GPU model descriptor for <paramref name="architecture"/>, or null when it has no WebGPU
    /// path. Only Heron, PP-DocLayoutV3 and PP-DocLayoutV4 have one (PP-DocLayout-S and the
    /// custom-model path always run on CPU). V4's GPU model is its FP32 file, a separate download
    /// from the INT8 CPU model, as for Heron; since Core 0.60.2 V3's is the same FP32 file as its
    /// CPU model (so never compare descriptor Ids to decide whether GPU applies).
    /// </summary>
    internal static LayoutModelDescriptor? GpuDescriptorOf(LayoutModelArchitecture architecture)
        => architecture is LayoutModelArchitecture.Heron or LayoutModelArchitecture.PPDocLayoutV3
                or LayoutModelArchitecture.PPDocLayoutV4
            ? LayoutModelRegistry.Resolve(architecture, AcceleratorPreference.Gpu)
            : null;

    private static int _gpuFellBackToCpu;

    /// <summary>
    /// True once a layout analyzer resolved for the GPU (<see cref="Resolution.IsGpu"/>) had to be
    /// built on the CPU instead — the device could not be enabled or GPU construction threw. Set on
    /// the analysis worker's thread when its factory runs, so <see cref="Resolution.IsGpu"/> (a
    /// resolve-time answer) can't carry it; the debug badge and Settings ▸ Models read this to stop
    /// reporting "GPU" for a session that is really on the CPU.
    /// </summary>
    public static bool GpuFellBackToCpu => Volatile.Read(ref _gpuFellBackToCpu) != 0;

    /// <summary>
    /// A GPU resolution for <paramref name="architecture"/> whose GPU file (<paramref name="gpuPath"/>)
    /// is on disk and a WebGPU device is present.
    ///
    /// The returned <see cref="Resolution.Factory"/> is invoked lazily on the analysis worker's
    /// own thread (<c>AnalysisWorker.LayoutLoop</c>), not here — so the actual
    /// enable/construct/disable sequence around <see cref="WebGpuAccelerator.ConstructionLock"/>
    /// lives inside that deferred delegate, not at resolve time (Core's execution-provider hook
    /// is a static field consumed only at <c>InferenceSession</c> construction, which must not
    /// happen until the factory runs). Also retries CPU inline if GPU construction fails at that
    /// point, so a driver/runtime hiccup degrades gracefully instead of killing the whole worker
    /// (<see cref="AnalysisWorker.StartupError"/> is fatal for the session); that retry is logged
    /// and recorded in <see cref="GpuFellBackToCpu"/>.
    /// </summary>
    private static Resolution GpuResolution(LayoutModelArchitecture architecture, LayoutModelDescriptor gpuDesc,
        string gpuPath, (string Path, LayoutModelDescriptor Descriptor)? cpu, ILogger logger)
    {
        ILayoutAnalyzer Construct()
        {
            lock (WebGpuAccelerator.ConstructionLock)
            {
                if (WebGpuAccelerator.TryEnable(architecture))
                {
                    try
                    {
                        var analyzer = LayoutAnalyzerFactory.Create(gpuDesc, gpuPath);
                        Volatile.Write(ref _gpuFellBackToCpu, 0);
                        return analyzer;
                    }
                    catch (Exception ex)
                    {
                        logger.Warn($"[WebGPU] GPU analyzer construction failed, falling back to CPU: {ex.Message}");
                    }
                    finally
                    {
                        WebGpuAccelerator.Disable(architecture);
                    }
                }
                else
                {
                    logger.Warn($"[WebGPU] Could not enable the GPU for {gpuDesc.DisplayName} — layout runs on CPU.");
                }

                Volatile.Write(ref _gpuFellBackToCpu, 1);
                if (cpu is { } c)
                    return LayoutAnalyzerFactory.Create(c.Descriptor, c.Path);

                // No CPU file (e.g. only V4's FP32 GPU model was downloaded): the GPU file runs on CPU
                // too, more slowly — WebGPU is disabled again by now.
                logger.Warn($"[WebGPU] No CPU model for {gpuDesc.DisplayName} on disk — running {gpuDesc.FileName} on CPU, which is slower.");
                return LayoutAnalyzerFactory.Create(gpuDesc, gpuPath);
            }
        }

        return new Resolution(gpuPath, LayoutAnalyzerFactory.CapabilitiesFor(architecture), Construct, gpuDesc.DisplayName, architecture, IsGpu: true);
    }

    /// <summary>
    /// Parses a class-mapping JSON file into <see cref="LayoutModelCapabilities"/>.
    /// Returns either the capabilities or a human-readable error message.
    /// </summary>
    public static (LayoutModelCapabilities? Capabilities, string? Error) LoadCapabilities(string mappingPath)
    {
        LayoutModelMappingFile? file;
        try
        {
            var json = File.ReadAllText(mappingPath);
            file = JsonSerializer.Deserialize(json, CustomLayoutModelJsonContext.Default.LayoutModelMappingFile);
        }
        catch (JsonException ex)
        {
            return (null, $"JSON parse error: {ex.Message}");
        }
        catch (IOException ex)
        {
            return (null, $"I/O error: {ex.Message}");
        }

        if (file == null) return (null, "empty mapping file");
        if (file.Classes.Count == 0) return (null, "mapping has no classes");
        if (file.InputSize <= 0) return (null, $"invalid input_size {file.InputSize}");

        var descriptors = new List<LayoutClassDescriptor>(file.Classes.Count);
        foreach (var c in file.Classes)
        {
            if (!Enum.TryParse<BlockRole>(c.Role, ignoreCase: false, out var role))
                return (null, $"class id {c.Id} has unknown role '{c.Role}' (expected one of: {string.Join(", ", Enum.GetNames<BlockRole>())})");
            descriptors.Add(new LayoutClassDescriptor(c.Id, c.Name, role));
        }

        // Sort by Id and verify the table is contiguous from 0 — the analyzer
        // indexes into capabilities.Classes by raw model class id.
        descriptors.Sort((a, b) => a.Id.CompareTo(b.Id));
        for (int i = 0; i < descriptors.Count; i++)
        {
            if (descriptors[i].Id != i)
                return (null, $"class table must be contiguous 0..N-1 (got gap at index {i}, id={descriptors[i].Id})");
        }

        return (new LayoutModelCapabilities(file.InputSize, descriptors, file.ProvidesReadingOrder), null);
    }
}
