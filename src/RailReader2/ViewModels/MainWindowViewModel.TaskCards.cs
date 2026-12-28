using CommunityToolkit.Mvvm.ComponentModel;
using RailReader.Core;
using RailReader.Core.Analysis.WebGpu;
using RailReader.Core.Models;
using RailReader.Core.Services;
using RailReader2.Services;
using RailReader2.Services.Updates;

namespace RailReader2.ViewModels;

/// <summary>
/// Task cards (<see cref="TaskCard"/>): what a toast's action opens. Each holds just the choice the
/// toast was about, downloads with a progress bar, and offers Restart now when the change needs one —
/// instead of sending the reader into a long page of Settings.
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>The card shown over the main window, or null.</summary>
    [ObservableProperty] private TaskCard? _activeTaskCard;

    /// <summary>Shows <paramref name="card"/>, unless another card is busy downloading (that one stays).</summary>
    internal void ShowTaskCard(TaskCard card)
    {
        if (ActiveTaskCard is { IsBusy: true })
        {
            ShowStatusToast("Finish or cancel the current download first.");
            return;
        }
        ActiveTaskCard = card;
    }

    /// <summary>Closes the card; a running download is cancelled.</summary>
    public void CloseTaskCard()
    {
        if (ActiveTaskCard is { } card) card.Cts?.Cancel();
        ActiveTaskCard = null;
    }

    public async void RunTaskCardPrimary()
    {
        if (ActiveTaskCard is not { Primary: { } primary, IsBusy: false, Done: false } card) return;
        using var cts = new CancellationTokenSource();
        card.Cts = cts;
        card.IsBusy = true;
        card.Report();
        try
        {
            await primary(card, cts.Token);
            card.Done = true;
        }
        catch (OperationCanceledException)
        {
            card.Report("Cancelled.");
        }
        catch (TaskCardFailure ex)
        {
            card.Report(ex.Message);
        }
        catch (Exception ex)
        {
            _logger.Error("[TaskCard] Action failed", ex);
            card.Report($"Something went wrong: {ex.Message}");
        }
        finally
        {
            card.IsBusy = false;
            card.Cts = null;
            card.RaiseChanged();
        }
        if (card.Done && card.CloseWhenDone && ReferenceEquals(ActiveTaskCard, card)) ActiveTaskCard = null;
    }

    /// <summary>A primary action's expected failure: its message is shown on the card.</summary>
    private sealed class TaskCardFailure(string message) : Exception(message);

    // --- Restart ---

    /// <summary>
    /// Restarts RailReader2 with every open document reopened (each at its saved position, the
    /// active one in front). Queued with <see cref="UpdateRelaunch"/> and started by <c>Program.Main</c>
    /// after this instance has shut down normally, so everything is saved first.
    /// </summary>
    public void RestartApp()
    {
        if (ActiveTaskCard is { IsBusy: true })
        {
            ShowStatusToast("Finish or cancel the current download first.");
            return;
        }
        var active = ActiveTab?.FilePath;
        var documents = Tabs.Select(t => t.FilePath)
            .Where(p => p is { Length: > 0 } && File.Exists(p))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(p => p == active) // the active document last, so it ends up in front
            .ToList();
        // An installer queued to run on exit (Inno's "install when I close") would be replaced by a
        // plain relaunch and never run: run it with its own relaunch instead (the installer restarts
        // the app; documents aren't passed through it). A replaced AppImage queues nothing —
        // relaunching $APPIMAGE below already starts the new version.
        if (_updateQueuedForExit is PreparedUpdate.DownloadedInstaller update
            && UpdateInstaller.ExitCommand(update, relaunch: true, []) is { } installAndRelaunch)
        {
            _logger.Info("[Restart] Installing the queued update, then restarting.");
            UpdateRelaunch.SetPending(installAndRelaunch);
            _window?.Close();
            return;
        }
        if (AppRestart.Command(documents) is not { } command)
        {
            ShowStatusToast("RailReader2 can't restart itself here — please close and start it again.");
            return;
        }
        _logger.Info($"[Restart] Restarting with {documents.Count} document(s).");
        UpdateRelaunch.SetPending(command);
        _window?.Close();
    }

    /// <summary>
    /// What a restart would change: the settings that only apply at startup, compared with what this
    /// session is running (the frozen <c>Active*</c> state) — the layout model or its accelerator,
    /// the OCR language pack or accelerator, and (Linux) the display GPU. Empty when nothing is
    /// pending. Settings shows its Restart now bar from this.
    /// </summary>
    internal List<string> RestartPendingReasons()
    {
        var reasons = new List<string>();
        CustomLayoutModelLoader.Resolution layout;
        try
        {
            layout = CustomLayoutModelLoader.ResolveModel(AppConfig, CustomLayoutModelLoader.Quiet);
        }
        catch (Exception ex)
        {
            _logger.Warn($"[Settings] Layout model resolution failed: {ex.Message}");
            layout = default;
        }
        // After a failed worker start nothing a resolve gives matches the active name: no comparison.
        if (ActiveLayoutModelName != WorkerInitFailedName)
        {
            var layoutName = layout.DisplayName ?? NoLayoutModelName;
            if (layoutName != ActiveLayoutModelName || layout.IsGpu != (ActiveLayoutAccelerator == AcceleratorPreference.Gpu))
                reasons.Add("layout model");
        }

        var ocr = OcrPreferences.Load();
        var (_, ocrName, _) = ResolveOcrModelSet(ocr.ModelSetId, CustomLayoutModelLoader.Quiet);
        bool ocrGpu = ocr.Accelerator == AcceleratorPreference.Gpu && !layout.IsGpu && WebGpuAccelerator.IsAvailable;
        if (ocrName != ActiveOcrModelName || ocrGpu != (ActiveOcrAccelerator == AcceleratorPreference.Gpu))
            reasons.Add("OCR");

        if (OperatingSystem.IsLinux()
            && DisplayGpuPreferences.Load().PreferDiscreteGpu != DisplayGpu.StartedPreferringDiscreteGpu)
            reasons.Add("display GPU");
        return reasons;
    }

    /// <summary>A toast button that restarts the app.</summary>
    internal ToastButton RestartToastButton => new("restart now", RestartApp);

    // --- Layout model: switch to / download ---

    /// <summary>
    /// The files <paramref name="target"/> still needs with the saved accelerator setting: its CPU
    /// model, and with GPU acceleration on (and a device) its separate GPU model. With the GPU model
    /// on disk and GPU on, the CPU model isn't needed to start (the GPU file runs on either).
    /// </summary>
    internal static List<LayoutModelDescriptor> LayoutFilesNeeded(BuiltinAnalyzer target, CustomLayoutModelConfig config)
    {
        var files = new List<LayoutModelDescriptor>();
        var gpu = config.Accelerator == AcceleratorPreference.Gpu ? LayoutModelDownloader.GpuCompanionFor(target) : null;
        bool gpuPresent = gpu is not null && LayoutModelLocator.FindModelPath(gpu) is not null;
        if (!CustomLayoutModelLoader.IsCpuModelInstalled(target) && !gpuPresent
            && LayoutModelDownloader.DescriptorFor(target) is { } cpu)
            files.Add(cpu);
        if (gpu is not null && !gpuPresent) files.Add(gpu);
        return files;
    }

    private static string LayoutModelBlurb(BuiltinAnalyzer model) => model switch
    {
        BuiltinAnalyzer.PpDocLayoutV4 => "PP-DocLayoutV4 orders text better than V3 and is faster on both the CPU and the GPU.",
        BuiltinAnalyzer.Heron when !LayoutCpuModels.HeronInt8IsSafe =>
            "This computer's processor needs Docling Heron's full-size model, which is slower than PP-DocLayoutV4.",
        BuiltinAnalyzer.Heron => "Docling Heron is the fastest model on the CPU; it orders blocks by where they sit on the page.",
        BuiltinAnalyzer.PpDocLayoutS => "PP-DocLayout-S is very small and fast, but less accurate.",
        _ => "PP-DocLayoutV3 is the older model; PP-DocLayoutV4 supersedes it.",
    };

    /// <summary>Switch the layout model to <paramref name="target"/> (or, when it is already the
    /// choice, download what it is missing), with the download's progress and Restart now.</summary>
    internal void ShowLayoutModelCard(BuiltinAnalyzer target)
    {
        var config = CustomLayoutModelConfig.Load();
        bool switching = config.Enabled || config.BuiltinAnalyzer != target;
        var name = CustomLayoutModelLoader.DisplayNameOf(target);
        var files = LayoutFilesNeeded(target, config);
        int mb = files.Sum(f => f.ApproxSizeMb);

        var body = LayoutModelBlurb(target);
        if (config.Enabled) body += " Switching turns off your custom model.";
        string Label(LayoutModelDescriptor f) => LayoutFileLabel(target, f);
        if (files.Count > 0)
            body += $" It needs {string.Join(" and ", files.Select(f => $"{Label(f)} (~{f.ApproxSizeMb} MB)"))}, downloaded now.";

        bool alreadyRunning = !switching && files.Count == 0
                              && ActiveLayoutArchitecture == CustomLayoutModelLoader.ArchitectureOf(target);
        var card = new TaskCard
        {
            Title = switching ? $"Switch to {name}" : $"Download {name}",
            Body = body,
            PrimaryLabel = _ => files.Count > 0
                ? (switching ? $"Switch and download (~{mb} MB)" : $"Download (~{mb} MB)")
                : switching ? "Switch" : null,
            Primary = async (card, ct) =>
            {
                // Download first: a cancelled or failed download leaves the setting as it was, not
                // pointing at a model that isn't on disk.
                await DownloadLayoutFiles(card, files, Label, ct);
                var cfg = CustomLayoutModelConfig.Load();
                cfg.BuiltinAnalyzer = target;
                cfg.Enabled = false;
                if (LayoutModelDownloader.GpuDescriptorFor(target) is null) cfg.Accelerator = AcceleratorPreference.Cpu;
                if (target == BuiltinAnalyzer.PpDocLayoutV4) cfg.V4MigrationOffered = true; // the V4 offer is answered
                cfg.Save();
                card.Report($"{name} is ready. It is used after a restart.", offerRestart: true);
            },
        };
        if (!switching && files.Count == 0)
            card.Report(alreadyRunning ? $"{name} is installed and in use." : $"{name} is installed. It is used after a restart.",
                offerRestart: !alreadyRunning);
        ShowTaskCard(card);
    }

    /// <summary>Offers the improved V4 INT8 model to a reader who chose V4 and still has the first
    /// build, whose quantized geometry head reads page tilt as ~0 (Core 0.101.0). Runs after the
    /// startup advisory found nothing to say, so it never replaces another toast; the hash is
    /// computed off the UI thread (cached by size + mtime).</summary>
    private async Task OfferSupersededModelUpdateAsync()
    {
        try
        {
            var cfg = CustomLayoutModelConfig.Load();
            if (cfg.Enabled || cfg.BuiltinAnalyzer != BuiltinAnalyzer.PpDocLayoutV4 || cfg.V4Int8UpdateDeclined) return;
            // On the GPU the INT8 CPU file isn't what runs, so the update would change nothing.
            if (ActiveLayoutAccelerator == AcceleratorPreference.Gpu) return;
            var desc = LayoutModelDownloader.DescriptorFor(BuiltinAnalyzer.PpDocLayoutV4);
            // The copy the app loads may be a bundled one, which comes before the downloaded file.
            if (desc is null || LayoutModelLocator.FindModelPath(desc) != Path.GetFullPath(LayoutModelDownloader.TargetPath(desc))) return;
            if (!await Task.Run(() => SupersededModelCheck.IsInstalledSupersededAsync(desc))) return;

            // The hash can finish after a document opened and raised its own toast (e.g. the OCR action);
            // never replace that — the offer simply comes back next launch.
            if (StatusToast is not null || ActiveTaskCard is not null) return;

            _logger.Info("[Advisory] The installed PP-DocLayoutV4 INT8 model is a superseded build — offering the update.");
            ShowStatusToast(
                "An improved PP-DocLayoutV4 INT8 model is available (adds page-tilt detection; detections unchanged) —",
                [
                    new ToastButton($"download (~{desc.ApproxSizeMb} MB)", () => ShowModelUpdateCard(desc)),
                    new ToastButton("not now", () =>
                    {
                        var c = CustomLayoutModelConfig.Load();
                        c.V4Int8UpdateDeclined = true;
                        c.Save();
                    }),
                ],
                ModelChoiceToastDurationMs);
        }
        catch (Exception ex)
        {
            _logger.Warn($"[Advisory] Model update check failed: {ex.Message}");
        }
    }

    private void ShowModelUpdateCard(LayoutModelDescriptor desc)
    {
        var name = CustomLayoutModelLoader.DisplayNameOf(BuiltinAnalyzer.PpDocLayoutV4);
        var card = new TaskCard
        {
            Title = $"Update {name}",
            Body = $"The {name} INT8 model you have misses page tilt: sideways pages still work, but slightly tilted scans are not straightened. "
                   + $"The improved model (~{desc.ApproxSizeMb} MB) detects the same blocks and replaces the old file once it has downloaded and been checked.",
            PrimaryLabel = _ => $"Download (~{desc.ApproxSizeMb} MB)",
            Primary = async (card, ct) =>
            {
                await DownloadLayoutFiles(card, [desc], _ => $"the improved {name} model", ct);
                card.Report($"The improved {name} model is installed. It is used after a restart.", offerRestart: true);
            },
        };
        ShowTaskCard(card);
    }

    /// <summary>Downloads <paramref name="files"/> one after another on <paramref name="card"/>'s
    /// progress bar (weighted by size). Throws <see cref="TaskCardFailure"/> on a failed download.</summary>
    private static async Task DownloadLayoutFiles(TaskCard card, IReadOnlyList<LayoutModelDescriptor> files,
        Func<LayoutModelDescriptor, string> label, CancellationToken ct)
    {
        double total = files.Sum(f => (double)Math.Max(1, f.ApproxSizeMb)), done = 0;
        for (int i = 0; i < files.Count; i++)
        {
            var file = files[i];
            double before = done, weight = Math.Max(1, file.ApproxSizeMb);
            var status = files.Count == 1
                ? $"Downloading {label(file)} (~{file.ApproxSizeMb} MB)…"
                : $"Downloading {label(file)} (~{file.ApproxSizeMb} MB, {i + 1} of {files.Count})…";
            card.Report(status, before / total);
            var progress = new Progress<double>(p => card.Report(status, (before + p * weight) / total));
            var result = await LayoutModelDownloader.DownloadAsync(file, progress, ct);
            ct.ThrowIfCancellationRequested();
            if (!result.Ok)
                throw new TaskCardFailure(result.Error == LayoutModelDownloader.AlreadyDownloading
                    ? $"{Capitalise(label(file))} is already downloading in Settings — try again when it has finished."
                    : $"Couldn't download {label(file)}: {result.Error}");
            done += weight;
        }
    }

    /// <summary>"the PP-DocLayoutV4 model" / "its GPU model" — readers don't need the file names.</summary>
    private static string LayoutFileLabel(BuiltinAnalyzer target, LayoutModelDescriptor file)
        => file.FileName == LayoutModelDownloader.DescriptorFor(target)?.FileName
            ? $"the {CustomLayoutModelLoader.DisplayNameOf(target)} model"
            : $"its GPU model";

    private static string Capitalise(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    // --- GPU: layout or OCR ---

    /// <summary>Choose what the GPU runs: layout analysis, OCR, or neither (the two are exclusive —
    /// see <see cref="OcrPreferences.Accelerator"/>). Downloads the layout model's GPU file when needed.</summary>
    internal void ShowGpuCard()
    {
        var layout = CustomLayoutModelConfig.Load();
        var ocr = OcrPreferences.Load();
        const string title = "Choose what uses the GPU";
        if (!WebGpuAccelerator.IsAvailable)
        {
            var none = new TaskCard
            {
                Title = title,
                Body = "No compatible GPU was found on this computer, so layout analysis and OCR both run on the CPU.",
            };
            ShowTaskCard(none);
            return;
        }

        var modelName = layout.Enabled ? "your custom model" : CustomLayoutModelLoader.DisplayNameOf(layout.BuiltinAnalyzer);
        bool layoutCanUseGpu = !layout.Enabled && LayoutModelDownloader.GpuDescriptorFor(layout.BuiltinAnalyzer) is not null;
        var gpuFile = layoutCanUseGpu ? LayoutModelDownloader.GpuCompanionFor(layout.BuiltinAnalyzer) : null;
        var gpuFileMissing = gpuFile is not null && LayoutModelLocator.FindModelPath(gpuFile) is null ? gpuFile : null;

        var choices = new List<TaskCardChoice>
        {
            new("Layout analysis — faster page navigation",
                !layoutCanUseGpu ? $"Not available: {modelName} has no GPU version."
                : gpuFileMissing is not null ? $"Every page is analysed faster. Downloads {modelName}'s GPU model (~{gpuFileMissing.ApproxSizeMb} MB)."
                : "Every page is analysed faster.",
                layoutCanUseGpu),
            new("OCR on scanned pages",
                "Worth it with the Medium language pack; the bundled pack and Tiny run no faster on the GPU."),
            new("Neither — CPU only"),
        };
        int current = layout.Accelerator == AcceleratorPreference.Gpu && layoutCanUseGpu ? 0
            : ocr.Accelerator == AcceleratorPreference.Gpu ? 1 : 2;

        var card = new TaskCard
        {
            Title = title,
            Body = $"RailReader2 runs either layout analysis or OCR on the GPU ({WebGpuAccelerator.DeviceDescription}), not both.",
            Choices = choices,
            SelectedChoice = current,
            PrimaryLabel = c => c.SelectedChoice == 0 && gpuFileMissing is not null
                ? $"Apply and download (~{gpuFileMissing.ApproxSizeMb} MB)"
                : "Apply",
            Primary = async (card, ct) =>
            {
                bool layoutGpu = card.SelectedChoice == 0, ocrGpu = card.SelectedChoice == 1;
                // Download first, so a cancelled download changes nothing.
                if (layoutGpu && gpuFileMissing is not null)
                    await DownloadLayoutFiles(card, [gpuFileMissing], _ => $"{modelName}'s GPU model", ct);
                var cfg = CustomLayoutModelConfig.Load();
                cfg.Accelerator = layoutGpu ? AcceleratorPreference.Gpu : AcceleratorPreference.Cpu;
                cfg.Save();
                var prefs = OcrPreferences.Load();
                prefs.Accelerator = ocrGpu ? AcceleratorPreference.Gpu : AcceleratorPreference.Cpu;
                prefs.Save();
                bool changed = layoutGpu != (ActiveLayoutAccelerator == AcceleratorPreference.Gpu)
                               || ocrGpu != (ActiveOcrAccelerator == AcceleratorPreference.Gpu);
                card.Report(changed ? "Saved. It takes effect after a restart." : "Saved — that is what is running now.",
                    offerRestart: changed);
            },
        };
        ShowTaskCard(card);
    }

    // --- Links ---

    internal void ShowLinkCard()
    {
        var card = new TaskCard
        {
            Title = "Clicking a link",
            Body = "What a click on a link in a document does.",
            Choices =
            [
                new("Follows it"),
                new("Follows it only with Ctrl"),
                new("Shows a preview", "Ctrl+click follows it."),
                new("Does nothing"),
            ],
            SelectedChoice = (int)LinkPrefs.LinkClick,
            PrimaryLabel = _ => "Apply",
            CloseWhenDone = true,
            Primary = (card, _) =>
            {
                LinkPrefs.LinkClick = (LinkClickAction)card.SelectedChoice;
                OnLinkPrefsChanged();
                return Task.CompletedTask;
            },
        };
        ShowTaskCard(card);
    }

    // --- Author name ---

    internal void ShowAuthorNameCard()
    {
        var card = new TaskCard
        {
            Title = "Sign your notes",
            Body = "Your name is saved with each note and comment you write, also in PDFs you share.",
            InputLabel = "Your name",
            InputPlaceholder = SuggestedAuthorName ?? "Your name",
            InputText = AnnotationAuthorName ?? SuggestedAuthorName,
            PrimaryLabel = c => string.IsNullOrWhiteSpace(c.InputText) ? null : "Save",
            CloseWhenDone = true,
            Primary = (card, _) =>
            {
                AnnotationAuthorName = card.InputText;
                ShowStatusToast($"Your notes are signed “{AnnotationAuthorName}”.");
                return Task.CompletedTask;
            },
        };
        ShowTaskCard(card);
    }
}
